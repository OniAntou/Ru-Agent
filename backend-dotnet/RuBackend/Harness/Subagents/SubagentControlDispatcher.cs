using System.Runtime.ExceptionServices;
using System.Text.Json;
using RuAgent.Broker.Runtime;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Persistence;
using RuAgent.Harness.Persistence.Subagents;
using RuAgent.Protocol.Subagents;

namespace RuBackend.Harness.Subagents;

/// <summary>Durable orchestration only. A live Broker callback permission is required for dispatch.</summary>
public sealed class SubagentControlDispatcher(IHarnessEventStore events, SqliteSubagentStore agents,
    SubagentRunFactory children, SubagentCancellationCoordinator cancellation, SubagentApplyService apply)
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
        var root = await events.GetRunAsync(proposal.RunId, ct).ConfigureAwait(false);
        if (root is null || root.State != HarnessRunState.Running || await agents.IsInternalRunAsync(root.RunId, ct).ConfigureAwait(false))
            throw new SubagentControlRejectedException("subagent_root_inactive");
        // A family may spawn any number of children, so a spawn needs no ownership check here.
        if (proposal.ToolId == "agent_spawn") return;
        var ids = proposal.ToolId == "agent_wait"
            ? proposal.Arguments.GetProperty("agent_ids").EnumerateArray().Select(v => v.GetString()!).ToArray()
            : [proposal.Arguments.GetProperty("agent_id").GetString()!];
        foreach (var id in ids)
        {
            // Owned children, or detached children an earlier root of this session spawned.
            var child = await agents.FindVisibleAsync(root.RunId, id, ct).ConfigureAwait(false)
                ?? throw new SubagentControlRejectedException("subagent_not_found");
            if (proposal.ToolId == "agent_send" && child.Canceled)
                throw new SubagentControlRejectedException("subagent_canceled");
            // A detached child of an earlier root keeps its creating root's family and policy;
            // the later root may message it, but only while that family is not cancelled.
            if (proposal.ToolId == "agent_send" && child.Detached && child.RootRunId != root.RunId
                && await agents.IsFamilyCanceledAsync(child.RootRunId, ct).ConfigureAwait(false))
                throw new SubagentControlRejectedException("subagent_canceled");
        }
    }

    public async Task<ToolExecutionReceipt> DispatchAsync(AuthorizedSubagentControl intent,
        ToolProposal proposal, PreparedToolExecution prepared, CancellationToken ct)
    {
        intent.DemandActive();
        if (intent.RootRunId != proposal.RunId.Value || intent.InvocationId != proposal.ToolCallId.Value
            || intent.ToolId != proposal.ToolId || !JsonElement.DeepEquals(intent.Arguments, proposal.Arguments)
            || prepared.ToolCallId != proposal.ToolCallId || prepared.ModelOrder != proposal.ModelOrder)
            throw new SubagentControlRejectedException("subagent_control_binding_invalid");
        await ValidateAsync(proposal, ct).ConfigureAwait(false);
        var root = await events.GetRunAsync(proposal.RunId, ct).ConfigureAwait(false);
        if (root is null || root.SessionId.Value != intent.SessionId)
            throw new SubagentControlRejectedException("subagent_control_binding_invalid");
        var expectedKind = proposal.ToolId == "agent_wait" ? ToolAccessKind.ReadOnly : ToolAccessKind.Mutation;
        if (prepared.AccessKind != expectedKind) throw new SubagentControlRejectedException("subagent_control_binding_invalid");
        intent.DemandActive();
        switch (proposal.ToolId)
        {
            case "agent_spawn":
                var request = intent.Arguments.Deserialize<SubagentSpawnRequest>()!;
                var child = await RetryIdempotentAsync(
                    () => children.CreateAsync(root.RunId, intent.InvocationId, request, ct), ct).ConfigureAwait(false);
                return Receipt("subagent_spawned", new { agent_id = child.AgentId, role = child.Role, accepted = true });
            case "agent_send":
                var agent = intent.Arguments.GetProperty("agent_id").GetString()!;
                var sendTarget = await agents.FindVisibleAsync(root.RunId, agent, ct).ConfigureAwait(false)
                    ?? throw new SubagentControlRejectedException("subagent_not_found");
                await RetryIdempotentAsync(() => agents.AppendMessageAsync(root.RunId, sendTarget.RootRunId, agent,
                    intent.InvocationId, intent.Arguments.GetProperty("message").GetString()!, ct), ct).ConfigureAwait(false);
                return Receipt("subagent_message_queued", new { agent_id = agent, accepted = true });
            case "agent_cancel":
                var canceled = intent.Arguments.GetProperty("agent_id").GetString()!;
                var target = await agents.FindVisibleAsync(root.RunId, canceled, ct).ConfigureAwait(false)
                    ?? throw new SubagentControlRejectedException("subagent_not_found");
                await cancellation.CancelAsync(target.RootRunId, canceled, ct).ConfigureAwait(false);
                return Receipt("subagent_canceled", new { agent_id = canceled, canceled = true });
            case "agent_wait":
                return ToolExecutionReceipt.DeferredSubagentWait(prepared.ExecutionId, prepared.ToolCallId);
            default:
                throw new SubagentControlRejectedException("invalid_subagent_control");
        }

        ToolExecutionReceipt Receipt(string code, object output) => new(prepared.ExecutionId, prepared.ToolCallId,
            ToolExecutionOutcome.Succeeded, code, null, true, JsonSerializer.SerializeToUtf8Bytes(output),
            HarnessPayloadEncoding.Json, proposal.ProviderCallId);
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
}

internal sealed class SubagentControlRejectedException(string code) : Exception(code)
{
    public string Code { get; } = code;
}
