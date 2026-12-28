using System.Runtime.ExceptionServices;
using System.Text.Json;
using RuAgent.Broker.Runtime;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Core.Subagents;
using RuAgent.Harness.Persistence;
using RuAgent.Harness.Persistence.Subagents;
using RuAgent.Protocol.Subagents;

namespace RuBackend.Harness.Subagents;

/// <summary>Durable orchestration only. A live Broker callback permission is required for dispatch.</summary>
public sealed class SubagentControlDispatcher(IHarnessEventStore events, SqliteSubagentStore agents,
    SubagentRunFactory children, SubagentCancellationCoordinator cancellation, SubagentApplyService apply,
    SubagentTaskBoardService? tasks = null, SubagentPublicService? summaries = null)
{
    public Task<ToolProposalDecision> EvaluateApplyAsync(ToolProposal proposal, CancellationToken ct) => apply.EvaluateAsync(proposal, ct);
    public Task<ToolExecutionReceipt> ApplyAsync(ToolProposal proposal, PreparedToolExecution prepared, CancellationToken ct) =>
        apply.ApplyReceiptAsync(proposal, prepared, ct);

    /// <summary>Read-only metadata preflight; never grants execution authority.</summary>
    public async Task ValidateAsync(ToolProposal proposal, CancellationToken ct)
    {
        if (!SubagentContractValidator.IsControlTool(proposal.ToolId) || proposal.ToolVersion != "1.0.0"
            || !SubagentContractValidator.Validate(proposal.ToolId, proposal.Arguments).IsValid)
            throw new SubagentControlRejectedException("invalid_subagent_arguments");
        var caller = await events.GetRunAsync(proposal.RunId, ct).ConfigureAwait(false)
            ?? throw new SubagentControlRejectedException("subagent_root_inactive");
        // A child attempt run is identified by its own run id: the sender of a message is
        // inferred from the live caller, never from an argument. Everything else must be a
        // live root run (non-internal, running).
        var attempt = await agents.FindAttemptByRunAsync(caller.RunId, ct).ConfigureAwait(false);
        if (attempt is not null)
        {
            await ValidateChildAsync(proposal, caller, attempt, ct).ConfigureAwait(false);
            return;
        }
        if (caller.State != HarnessRunState.Running || await agents.IsInternalRunAsync(caller.RunId, ct).ConfigureAwait(false))
            throw new SubagentControlRejectedException("subagent_root_inactive");
        switch (proposal.ToolId)
        {
            case "agent_spawn":
                await ValidateSpawnNameAsync(proposal, caller, ct).ConfigureAwait(false);
                return;
            case "agent_list":
                return;
            case "agent_send":
                await ValidateSendTargetAsync(caller.RunId, await ResolveVisibleAsync(caller.RunId, TargetToken(proposal.Arguments), ct).ConfigureAwait(false), ct).ConfigureAwait(false);
                return;
            case "agent_wait":
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var token in WaitTokens(proposal.Arguments))
                {
                    var target = await ResolveVisibleAsync(caller.RunId, token, ct).ConfigureAwait(false);
                    if (!seen.Add(target.AgentId))
                        throw new SubagentControlRejectedException("invalid_subagent_arguments");
                }
                return;
            }
            case "agent_cancel":
                _ = await ResolveVisibleAsync(caller.RunId, TargetToken(proposal.Arguments), ct).ConfigureAwait(false);
                return;
            default:
                throw new SubagentControlRejectedException("invalid_subagent_control");
        }
    }

    private async Task ValidateSpawnNameAsync(ToolProposal proposal, AgentRun caller, CancellationToken ct)
    {
        var arguments = proposal.Arguments;
        if (!arguments.TryGetProperty("name", out var nameElement) || nameElement.ValueKind != JsonValueKind.String) return;
        var name = nameElement.GetString()!;
        if (!SubagentNames.IsValid(name)) throw new SubagentControlRejectedException("subagent_name_invalid");
        if (SubagentNames.IsReserved(name)) throw new SubagentControlRejectedException("subagent_name_reserved");
        if (await agents.IsNameAvailableAsync(caller.SessionId, name, ct).ConfigureAwait(false)) return;
        // A name already held by the child this very invocation created is a replay, not a
        // conflict: let CreateAsync verify the request hash and return the stored child.
        var holder = await agents.FindAgentIdByNameAsync(caller.SessionId, name, ct).ConfigureAwait(false);
        if (!string.Equals(holder, SubagentIdentity.AgentIdFor(caller.RunId.Value, proposal.ToolCallId.Value), StringComparison.Ordinal))
            throw new SubagentControlRejectedException("subagent_name_conflict");
    }

    private async Task ValidateSendTargetAsync(RunId callerRoot, SubagentRecord target, CancellationToken ct)
    {
        if (target.Canceled) throw new SubagentControlRejectedException("subagent_canceled");
        // A detached child of an earlier root keeps its creating root's family and policy;
        // the later root may message it, but only while that family is not cancelled.
        if (target.Detached && target.RootRunId != callerRoot
            && await agents.IsFamilyCanceledAsync(target.RootRunId, ct).ConfigureAwait(false))
            throw new SubagentControlRejectedException("subagent_canceled");
        // An ended child at its last attempt can never schedule another run, so refuse
        // before a message is stored. AppendMessageAsync checks again inside its write
        // transaction in case a running final attempt ends in between.
        if (await agents.IsAttemptLimitExhaustedAsync(target.RootRunId, target.AgentId, ct).ConfigureAwait(false))
            throw new SubagentControlRejectedException("subagent_attempt_limit");
    }

    private async Task ValidateChildAsync(ToolProposal proposal, AgentRun caller, SubagentAttempt attempt, CancellationToken ct)
    {
        var sender = attempt.Agent;
        if (caller.State != HarnessRunState.Running || sender.Canceled
            || await agents.IsFamilyCanceledAsync(sender.RootRunId, ct).ConfigureAwait(false))
            throw new SubagentControlRejectedException("subagent_root_inactive");
        // Children may only message the lead/a sibling or list the family; spawn, wait,
        // cancel and apply stay root-only (also denied by the Broker depth guard).
        if (proposal.ToolId is not ("agent_send" or "agent_list"))
            throw new SubagentControlRejectedException("subagent_depth_denied");
        if (proposal.ToolId == "agent_list") return;
        var token = TargetToken(proposal.Arguments);
        if (IsLeadToken(token, sender)) return;
        var target = await ResolveVisibleAsync(sender.RootRunId, token, ct).ConfigureAwait(false);
        if (target.AgentId == sender.AgentId)
            throw new SubagentControlRejectedException("subagent_self_send_denied");
        if (target.Canceled)
            throw new SubagentControlRejectedException("subagent_canceled");
        if (await agents.IsFamilyCanceledAsync(target.RootRunId, ct).ConfigureAwait(false))
            throw new SubagentControlRejectedException("subagent_canceled");
        if (await agents.IsAttemptLimitExhaustedAsync(target.RootRunId, target.AgentId, ct).ConfigureAwait(false))
            throw new SubagentControlRejectedException("subagent_attempt_limit");
    }

    private async Task<SubagentRecord> ResolveVisibleAsync(RunId root, string token, CancellationToken ct) =>
        await agents.FindVisibleAsync(root, token, ct).ConfigureAwait(false)
        ?? throw new SubagentControlRejectedException("subagent_not_found");

    private static string TargetToken(JsonElement arguments) => arguments.GetProperty("agent_id").GetString()!;

    private static string[] WaitTokens(JsonElement arguments) =>
        arguments.GetProperty("agent_ids").EnumerateArray().Select(value => value.GetString()!).ToArray();

    private static bool IsLeadToken(string token, SubagentRecord sender) =>
        SubagentNames.IsLeadTarget(token) || string.Equals(token, sender.RootRunId.Value, StringComparison.Ordinal);

    public async Task<ToolExecutionReceipt> DispatchAsync(AuthorizedSubagentControl intent,
        ToolProposal proposal, PreparedToolExecution prepared, CancellationToken ct)
    {
        intent.DemandActive();
        if (intent.RootRunId != proposal.RunId.Value || intent.InvocationId != proposal.ToolCallId.Value
            || intent.ToolId != proposal.ToolId || !JsonElement.DeepEquals(intent.Arguments, proposal.Arguments)
            || prepared.ToolCallId != proposal.ToolCallId || prepared.ModelOrder != proposal.ModelOrder)
            throw new SubagentControlRejectedException("subagent_control_binding_invalid");
        if (SubagentContractValidator.IsTeamTaskTool(proposal.ToolId))
        {
            var teamCaller = await events.GetRunAsync(proposal.RunId, ct).ConfigureAwait(false);
            if (teamCaller is null || teamCaller.SessionId.Value != intent.SessionId)
                throw new SubagentControlRejectedException("subagent_control_binding_invalid");
            var expectedTaskKind = proposal.ToolId is SubagentTaskLimits.ListTool or SubagentTaskLimits.GetTool
                ? ToolAccessKind.ReadOnly : ToolAccessKind.Mutation;
            if (prepared.AccessKind != expectedTaskKind)
                throw new SubagentControlRejectedException("subagent_control_binding_invalid");
            if (!SubagentContractValidator.ValidateTeamTask(proposal.ToolId, proposal.Arguments))
                throw new SubagentControlRejectedException("invalid_subagent_arguments");
            intent.DemandActive();
            var receipt = await DispatchTeamTaskAsync(proposal, prepared, ct).ConfigureAwait(false);
            intent.DemandActive();
            return receipt;
        }
        await ValidateAsync(proposal, ct).ConfigureAwait(false);
        var caller = await events.GetRunAsync(proposal.RunId, ct).ConfigureAwait(false);
        if (caller is null || caller.SessionId.Value != intent.SessionId)
            throw new SubagentControlRejectedException("subagent_control_binding_invalid");
        var attempt = await agents.FindAttemptByRunAsync(caller.RunId, ct).ConfigureAwait(false);
        var expectedKind = proposal.ToolId is "agent_wait" or "agent_list" ? ToolAccessKind.ReadOnly : ToolAccessKind.Mutation;
        if (prepared.AccessKind != expectedKind) throw new SubagentControlRejectedException("subagent_control_binding_invalid");
        intent.DemandActive();
        switch (proposal.ToolId)
        {
            case "agent_spawn":
                var request = intent.Arguments.Deserialize<SubagentSpawnRequest>()!;
                var child = await RetryIdempotentAsync(
                    () => children.CreateAsync(caller.RunId, intent.InvocationId, request, ct), ct).ConfigureAwait(false);
                return Receipt("subagent_spawned", new { agent_id = child.AgentId, name = child.Name, role = child.Role, accepted = true });
            case "agent_send":
            {
                var token = TargetToken(intent.Arguments);
                var message = intent.Arguments.GetProperty("message").GetString()!;
                if (attempt is not null)
                {
                    var sender = attempt.Agent;
                    var senderName = sender.Name ?? "unnamed";
                    if (IsLeadToken(token, sender))
                    {
                        await RetryIdempotentAsync(() => agents.AppendRootMessageAsync(sender.RootRunId, sender.AgentId,
                            senderName, intent.InvocationId, message, ct), ct).ConfigureAwait(false);
                        return Receipt("subagent_message_queued", new { target = "lead", from = sender.AgentId, from_name = senderName, accepted = true });
                    }
                    var target = await ResolveVisibleAsync(sender.RootRunId, token, ct).ConfigureAwait(false);
                    await RetryIdempotentAsync(() => agents.AppendFromAgentAsync(sender.RootRunId, sender.AgentId,
                        senderName, target.RootRunId, target.AgentId, intent.InvocationId, message, ct), ct).ConfigureAwait(false);
                    return Receipt("subagent_message_queued", new { agent_id = target.AgentId, name = target.Name, from = sender.AgentId, accepted = true });
                }
                var sendTarget = await ResolveVisibleAsync(caller.RunId, token, ct).ConfigureAwait(false);
                await RetryIdempotentAsync(() => agents.AppendMessageAsync(caller.RunId, sendTarget.RootRunId, sendTarget.AgentId,
                    intent.InvocationId, message, ct), ct).ConfigureAwait(false);
                return Receipt("subagent_message_queued", new { agent_id = sendTarget.AgentId, name = sendTarget.Name, accepted = true });
            }
            case "agent_cancel":
            {
                var cancelTarget = await ResolveVisibleAsync(caller.RunId, TargetToken(intent.Arguments), ct).ConfigureAwait(false);
                await cancellation.CancelAsync(cancelTarget.RootRunId, cancelTarget.AgentId, ct).ConfigureAwait(false);
                return Receipt("subagent_canceled", new { agent_id = cancelTarget.AgentId, name = cancelTarget.Name, canceled = true });
            }
            case "agent_wait":
                return ToolExecutionReceipt.DeferredSubagentWait(prepared.ExecutionId, prepared.ToolCallId);
            case "agent_list":
                return await DispatchAgentListAsync(caller, attempt, intent.Arguments, prepared, proposal.ProviderCallId, ct).ConfigureAwait(false);
            default:
                throw new SubagentControlRejectedException("invalid_subagent_control");
        }

        ToolExecutionReceipt Receipt(string code, object output) => new(prepared.ExecutionId, prepared.ToolCallId,
            ToolExecutionOutcome.Succeeded, code, null, true, JsonSerializer.SerializeToUtf8Bytes(output),
            HarnessPayloadEncoding.Json, proposal.ProviderCallId);
    }

    private async Task<ToolExecutionReceipt> DispatchAgentListAsync(AgentRun caller, SubagentAttempt? sender,
        JsonElement arguments, PreparedToolExecution prepared, string providerCallId, CancellationToken ct)
    {
        if (summaries is null) throw new SubagentControlRejectedException("subagent_list_unavailable");
        var offset = arguments.TryGetProperty("cursor", out var cursor) ? cursor.GetInt32() : 0;
        var limit = arguments.TryGetProperty("limit", out var limitValue) ? limitValue.GetInt32() : 20;
        // A child lists its family (the creating root's children); a root lists its own
        // family plus detached children of earlier roots in the same chat.
        var listRoot = sender?.Agent.RootRunId ?? caller.RunId;
        var page = await summaries.AgentListAsync(listRoot, offset, limit, ct).ConfigureAwait(false);
        return new(prepared.ExecutionId, prepared.ToolCallId, ToolExecutionOutcome.Succeeded, "subagent_listed", null, false,
            JsonSerializer.SerializeToUtf8Bytes(page, TeamJson), HarnessPayloadEncoding.Json, providerCallId);
    }

    /// <summary>
    /// Spawn and send are idempotent by invocation/message id. A transient store or
    /// provisioning failure can therefore be retried once inside the already-authorized
    /// callback; a committed first attempt replays, and an uncommitted one creates the
    /// one intended effect. Unknown/partial effects are not retried here.
    /// </summary>
    internal static async Task<T> RetryIdempotentAsync<T>(Func<Task<T>> action, CancellationToken ct)
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (SubagentControlRejectedException) { throw; }
        catch (HarnessStoreException error) when (SubagentControlFailures.IsDeterministic(error.Code)) { throw; }
        catch (SubagentConfigurationException error) when (SubagentControlFailures.IsDeterministic(error.Code)) { throw; }
        catch (Exception first)
        {
            ct.ThrowIfCancellationRequested();
            try { return await action().ConfigureAwait(false); }
            catch (HarnessStoreException replay) when (replay.Code == "subagent_preparation_incomplete" && IsReportable(first))
            {
                // The first attempt reserved a workspace allocation before it failed
                // (for example while copying files into the worktree). The retry then
                // finds that allocation and refuses as incomplete; report the failure
                // that actually stopped the spawn instead of hiding it behind the replay.
                ExceptionDispatchInfo.Capture(first).Throw();
                throw;
            }
        }
    }

    internal static async Task RetryIdempotentAsync(Func<Task> action, CancellationToken ct)
    {
        try
        {
            await action().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (SubagentControlRejectedException) { throw; }
        catch (HarnessStoreException error) when (SubagentControlFailures.IsDeterministic(error.Code)) { throw; }
        catch (SubagentConfigurationException error) when (SubagentControlFailures.IsDeterministic(error.Code)) { throw; }
        catch (Exception first)
        {
            ct.ThrowIfCancellationRequested();
            try { await action().ConfigureAwait(false); }
            catch (HarnessStoreException replay) when (replay.Code == "subagent_preparation_incomplete" && IsReportable(first))
            {
                ExceptionDispatchInfo.Capture(first).Throw();
                throw;
            }
        }
    }

    private static bool IsReportable(Exception error) => error is RuAgent.Protocol.AgentProtocolException or HarnessStoreException
        or SubagentConfigurationException or RuAgent.Broker.Subagents.Workspaces.SubagentWorkspaceException
        or IOException or UnauthorizedAccessException;

    private static readonly JsonSerializerOptions TeamJson = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private async Task<ToolExecutionReceipt> DispatchTeamTaskAsync(ToolProposal proposal, PreparedToolExecution prepared,
        CancellationToken ct)
    {
        if (tasks is null) throw new SubagentControlRejectedException("phase_not_available");
        var args = proposal.Arguments;
        switch (proposal.ToolId)
        {
            case SubagentTaskLimits.CreateTool:
            {
                var view = await tasks.CreateAsync(proposal.RunId, args.GetProperty("subject").GetString()!,
                    args.TryGetProperty("description", out var description) ? description.GetString()! : string.Empty,
                    ReadStringArray(args, "blocked_by"), ReadStringArray(args, "write_scopes"),
                    ReadAccess(args), proposal.ToolCallId.Value, ct).ConfigureAwait(false);
                return TeamReceipt("team_task_created", new { task = view });
            }
            case SubagentTaskLimits.ListTool:
            {
                var offset = args.TryGetProperty("cursor", out var cursor) ? cursor.GetInt32() : 0;
                var limit = args.TryGetProperty("limit", out var limitValue) ? limitValue.GetInt32() : 50;
                var (items, total) = await tasks.ListPageAsync(proposal.RunId,
                    args.TryGetProperty("status", out var status) ? status.GetString() : null,
                    args.TryGetProperty("owner", out var owner) ? owner.GetString() : null,
                    args.TryGetProperty("unowned", out var unowned) ? unowned.GetBoolean() : null,
                    args.TryGetProperty("ready", out var ready) ? ready.GetBoolean() : null,
                    offset, limit, ct).ConfigureAwait(false);
                int? next = offset + items.Count < total ? offset + items.Count : null;
                return TeamReceipt("team_task_listed", new { tasks = items, total, next_cursor = next });
            }
            case SubagentTaskLimits.GetTool:
            {
                var view = await tasks.GetAsync(proposal.RunId, args.GetProperty("task_id").GetString()!, ct).ConfigureAwait(false)
                    ?? throw new HarnessStoreException("subagent_task_not_found");
                return TeamReceipt("team_task_retrieved", new { task = view });
            }
            case SubagentTaskLimits.UpdateTool:
            {
                var action = args.GetProperty("change").GetString() switch
                {
                    "claim" => SubagentTaskAction.Claim,
                    "release" => SubagentTaskAction.Release,
                    "edit" => SubagentTaskAction.Edit,
                    "set_dependencies" => SubagentTaskAction.SetDependencies,
                    "complete" => SubagentTaskAction.Complete,
                    "reopen" => SubagentTaskAction.Reopen,
                    "reassign" => SubagentTaskAction.Reassign,
                    "delete" => SubagentTaskAction.Delete,
                    _ => throw new HarnessStoreException("subagent_task_arguments_invalid"),
                };
                var view = await tasks.UpdateAsync(proposal.RunId, args.GetProperty("task_id").GetString()!,
                    args.GetProperty("expected_revision").GetInt64(), action,
                    args.TryGetProperty("subject", out var subject) ? subject.GetString() : null,
                    args.TryGetProperty("description", out var updateDescription) ? updateDescription.GetString() : null,
                    ReadStringArray(args, "blocked_by"), ReadStringArray(args, "write_scopes"),
                    args.TryGetProperty("owner", out var owner) && owner.ValueKind == JsonValueKind.String ? owner.GetString() : null, ct).ConfigureAwait(false);
                return TeamReceipt("team_task_updated", new { task = view });
            }
            default:
                throw new SubagentControlRejectedException("invalid_subagent_control");
        }

        ToolExecutionReceipt TeamReceipt(string code, object output) => new(prepared.ExecutionId, prepared.ToolCallId,
            ToolExecutionOutcome.Succeeded, code, null, true, JsonSerializer.SerializeToUtf8Bytes(output, TeamJson),
            HarnessPayloadEncoding.Json, proposal.ProviderCallId);
    }

    private static List<string>? ReadStringArray(JsonElement args, string name) =>
        args.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().Select(item => item.GetString()!).ToList() : null;

    private static SubagentTaskAccess? ReadAccess(JsonElement args) =>
        args.TryGetProperty("required_access", out var value) && value.GetString() == "workspace_write"
            ? SubagentTaskAccess.WorkspaceWrite : args.TryGetProperty("required_access", out _) ? SubagentTaskAccess.Any : null;
}

internal sealed class SubagentControlRejectedException(string code) : Exception(code)
{
    public string Code { get; } = code;
}
