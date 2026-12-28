using System.Text.Json.Nodes;
using RuAgent.Broker.Runtime;
using RuAgent.Harness.Core;
using RuAgent.Protocol;

namespace RuBackend.Harness.Broker;

public sealed partial class InProcessToolGateway
{
    public async Task<ToolProposalDecision> EvaluateAsync(
        ToolProposal proposal,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        var native = await EvaluateNativeSubagentAsync(proposal, cancellationToken).ConfigureAwait(false);
        if (native is not null) return native;
        var proposalArgs = BrokerGatewayContracts.ParseArguments(proposal.Arguments);
        var accessKind = BrokerGatewayContracts.AccessKindForTool(proposal.ToolId, proposalArgs);
        var argsKey = BrokerGatewayContracts.ProposalApprovalArgsKey(proposal);

        BrokerRunLeaseIdentity lease;
        long generation;
        lock (_sync)
        {
            if (IsDisposed)
            {
                throw new ObjectDisposedException(nameof(InProcessToolGateway));
            }

            lease = _lease;
            generation = _generation;
        }

        // A token cached from a resolved approval authorizes the resumed
        // proposal without re-evaluating: the authority consumed the pending
        // approval already, so a second evaluate would only ask again.
        if (_approvals is not null
            && _approvals.TryTakeAuthorizationToken(_runId, lease, argsKey, out var storedToken)
            && storedToken is not null)
        {
            return ToolProposalDecision.Allow(
                accessKind,
                BrokerGatewayContracts.AuthorizationTokenPrefix + storedToken,
                generation);
        }

        var result = await _runtime
            .EvaluateAsync(
                Request(lease.SessionId, AgentMessageTypes.ToolEvaluate, new JsonObject
                {
                    ["run_id"] = _runId,
                    ["tool_id"] = proposal.ToolId,
                    ["tool_version"] = proposal.ToolVersion,
                    ["tool_call_id"] = proposal.ToolCallId.Value,
                    ["arguments"] = proposalArgs.DeepClone(),
                }),
                cancellationToken)
            .ConfigureAwait(false);

        if (result.Error is not null)
        {
            // The wire gateway turns this one refusal into a deny (it is a
            // capability-boundary answer, not a transport failure) and lets
            // every other authority error surface as a transport failure.
            if (string.Equals(result.Error.ErrorCode, "phase_not_available", StringComparison.Ordinal))
            {
                return ToolProposalDecision.Deny(
                    accessKind,
                    "phase_not_available",
                    gatewayGeneration: generation);
            }

            throw new ToolTransportException(result.Error.ErrorCode);
        }

        var decision = result.Decision
            ?? throw new ToolTransportException("invalid_decision");
        return decision.Decision switch
        {
            "allow" => ToolProposalDecision.Allow(
                accessKind,
                decision.AuthorizationToken
                    ?? throw new ToolTransportException("missing_decision_token"),
                generation),
            "deny" => ToolProposalDecision.Deny(
                accessKind,
                decision.ReasonCode ?? "policy_denied",
                decision.SafeSummary,
                generation),
            "ask" => RegisterAsk(
                proposal,
                lease,
                argsKey,
                decision.ApprovalId
                    ?? throw new ToolTransportException("missing_approval_id"),
                accessKind,
                decision.ReasonCode,
                generation),
            _ => throw new ToolTransportException("invalid_decision"),
        };
    }

    private ToolProposalDecision RegisterAsk(
        ToolProposal proposal,
        BrokerRunLeaseIdentity lease,
        string argsKey,
        string brokerApprovalId,
        ToolAccessKind accessKind,
        string? reasonCode,
        long generation)
    {
        var hostApprovalId = BrokerGatewayContracts.InternalApprovalId(brokerApprovalId);
        if (_approvals is not null
            && !_approvals.RegisterAsk(
                proposal.RunId.Value,
                lease,
                hostApprovalId.Value,
                brokerApprovalId,
                argsKey,
                proposal.ToolCallId.Value))
        {
            throw new ToolTransportException("broker_lease_generation_changed");
        }

        return ToolProposalDecision.Ask(
            accessKind,
            hostApprovalId,
            BrokerGatewayContracts.MapAskReasonCode(reasonCode),
            gatewayGeneration: generation);
    }

    public Task<PreparedToolExecution> PrepareAsync(
        ApprovedToolExecution execution,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(execution);
        cancellationToken.ThrowIfCancellationRequested();
        var preparedArgs = BrokerGatewayContracts.ParseArguments(execution.Proposal.Arguments);
        var accessKind = BrokerGatewayContracts.AccessKindForTool(execution.Proposal.ToolId, preparedArgs);
        var canonicalToken = execution.CanonicalIntentToken;
        var hasApprovalToken = canonicalToken.StartsWith(
            BrokerGatewayContracts.AuthorizationTokenPrefix,
            StringComparison.Ordinal);
        var authorizationToken = hasApprovalToken
            ? canonicalToken[BrokerGatewayContracts.AuthorizationTokenPrefix.Length..]
            : canonicalToken;
        // A resumed call either spends the token its approval issued or is allowed again
        // by the intent the approval remembered; either way the user approved this call.
        var approvedByUser = hasApprovalToken
            || _approvals?.IsUserApproved(_runId, execution.Proposal.ToolCallId.Value) == true;

        long generation;
        lock (_sync)
        {
            if (IsDisposed || execution.GatewayGeneration != _generation)
            {
                throw new ToolTransportException("broker_lease_generation_changed");
            }

            generation = _generation;
            _pending[execution.ExecutionId.Value] = new PendingExecution(
                generation,
                execution.Proposal.ToolId,
                execution.Proposal.ToolVersion,
                accessKind,
                authorizationToken,
                execution.Proposal.Arguments.GetRawText(),
                execution.Proposal,
                approvedByUser);
        }

        return Task.FromResult(new PreparedToolExecution(
            execution.ExecutionId,
            execution.Proposal.ToolCallId,
            execution.Proposal.ModelOrder,
            accessKind,
            authorizationToken,
            [],
            generation));
    }

    public async Task<ToolExecutionReceipt> ExecuteAsync(
        PreparedToolExecution execution,
        Func<ToolOutputChunk, ValueTask> publishDelta,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(execution);
        ArgumentNullException.ThrowIfNull(publishDelta);

        PendingExecution pending;
        string sessionId;
        lock (_sync)
        {
            if (!_pending.Remove(execution.ExecutionId.Value, out var found))
            {
                _cancelled.Remove(execution.ExecutionId.Value);
                return BrokerGatewayContracts.FailedReceipt(execution, "decision_stale");
            }

            if (_cancelled.Remove(execution.ExecutionId.Value))
            {
                return new ToolExecutionReceipt(
                    execution.ExecutionId,
                    execution.ToolCallId,
                    ToolExecutionOutcome.Cancelled,
                    "cancelled",
                    null,
                    sideEffectsPossible: found.AccessKind != ToolAccessKind.ReadOnly);
            }

            if (execution.GatewayGeneration != found.Generation
                || _generation != found.Generation)
            {
                return BrokerGatewayContracts.FailedReceipt(execution, "decision_stale");
            }

            pending = found;
            sessionId = _lease.SessionId;
        }

        if (RuAgent.Protocol.Subagents.SubagentContractValidator.IsControlTool(pending.ToolId)
            || RuAgent.Protocol.Subagents.SubagentContractValidator.IsTeamTaskTool(pending.ToolId))
            return await ExecuteNativeSubagentAsync(pending, execution, sessionId, cancellationToken).ConfigureAwait(false);
        if (pending.ToolId == "agent_apply")
        {
            if (_subagents is null) return BrokerGatewayContracts.FailedReceipt(execution, "phase_not_available");
            var applied = await _subagents.Value.ApplyAsync(pending.Proposal, execution, cancellationToken).ConfigureAwait(false);
            return AvoidReconciliation(applied, pending.ToolId);
        }

        // Envelope field, never an argument: the model cannot set it, and approval
        // tokens stay bound to the canonical arguments alone (ADR 0026).
        var imageInput = ReturnsImages(pending.ToolId)
            && _imageInputAccepted is not null
            && await _imageInputAccepted(_runId, cancellationToken).ConfigureAwait(false);
        // The run's pinned browser profile travels the same way (ADR 0055 amendment 2026-11-25).
        var persistentBrowserProfile = pending.ToolId == "browser"
            && _browserPersistentProfile is not null
            && await _browserPersistentProfile(_runId, cancellationToken).ConfigureAwait(false);
        // A foreground command can detach at its wait limit. Its pump keeps
        // spooling, while the gateway stops admitting frames for this call.
        var publishing = true;
        var sequence = 0L;
        var outputGate = new SemaphoreSlim(1);
        async ValueTask PublishTerminalOutputAsync(string stream, long _, string content, bool redacted, CancellationToken token)
        {
            if (!Volatile.Read(ref publishing)) return;
            await outputGate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                if (!Volatile.Read(ref publishing)) return;
                await publishDelta(new ToolOutputChunk(execution.ExecutionId, ++sequence,
                    stream == "stderr" ? ToolOutputStream.Stderr : ToolOutputStream.Stdout, content)).ConfigureAwait(false);
            }
            finally { outputGate.Release(); }
        }

        ToolExecutionReply reply;
        try
        {
            reply = await _runtime
                .ExecuteAuthorizedAsync(
                    Request(sessionId, AgentMessageTypes.ToolExecute, new JsonObject
                    {
                        ["run_id"] = _runId,
                        ["image_input"] = imageInput,
                        ["browser_profile"] = persistentBrowserProfile ? "persistent" : "ephemeral",
                        ["tool_call_id"] = pending.Proposal.ToolCallId.Value,
                        ["tool_id"] = pending.ToolId,
                        ["tool_version"] = pending.ToolVersion,
                        ["authorization_token"] = pending.AuthorizationToken,
                        ["arguments"] = BrokerGatewayContracts.ParseArgumentsJson(pending.ArgumentsJson),
                    }),
                    cancellationToken,
                    PublishTerminalOutputAsync)
                .ConfigureAwait(false);
        }
        finally
        {
            Volatile.Write(ref publishing, false);
        }
        if (reply.Receipt is null)
        {
            if (pending.ToolId == "run_code")
                return new ToolExecutionReceipt(execution.ExecutionId, execution.ToolCallId,
                    ToolExecutionOutcome.OutcomeUnknown, "program_execution_unknown", null, sideEffectsPossible: true,
                    modelContent: BrokerGatewayContracts.ModelContentBytes(BrokerGatewayContracts.WithApproval(
                        new JsonObject { ["error"] = "program_execution_unknown", ["effects_unknown"] = true },
                        pending.ApprovedByUser)));
            return BrokerGatewayContracts.FailedReceipt(
                execution,
                reply.ErrorCode is { Length: > 0 } errorCode ? errorCode : "tool_failed",
                reply.SafeSummary,
                approvedByUser: pending.ApprovedByUser);
        }

        var result = reply.Receipt;
        if (_observeToolResult is not null && result.Status == ToolResultStatuses.Succeeded)
            await _observeToolResult(Lease, pending.ToolId, result.Output, cancellationToken).ConfigureAwait(false);
        // The model never sees an approval card; without this it reads an approved call
        // as one that ran unasked and reports that no approval happened.
        var modelOutput = BrokerGatewayContracts.WithApproval(result.Output, pending.ApprovedByUser);
        if (pending.ToolId == "run_code")
            return new ToolExecutionReceipt(execution.ExecutionId, execution.ToolCallId,
                result.Output["effects_unknown"]?.GetValue<bool>() == true ? ToolExecutionOutcome.OutcomeUnknown
                    : result.Status == ToolResultStatuses.Succeeded ? ToolExecutionOutcome.Succeeded : ToolExecutionOutcome.Failed,
                result.ErrorCode ?? "ok", null, sideEffectsPossible: true,
                modelContent: BrokerGatewayContracts.ModelContentBytes(modelOutput), contentEncoding: RuAgent.Harness.Core.Persistence.HarnessPayloadEncoding.Json);
        switch (result.Status)
        {
            case ToolResultStatuses.Succeeded:
                return BrokerGatewayContracts.SucceededReceipt(execution, modelOutput, pending.AccessKind, result.Image);
            case ToolResultStatuses.Cancelled:
                return new ToolExecutionReceipt(
                    execution.ExecutionId,
                    execution.ToolCallId,
                    ToolExecutionOutcome.Cancelled,
                    "cancelled",
                    null,
                    sideEffectsPossible: pending.AccessKind != ToolAccessKind.ReadOnly);
            default:
                return BrokerGatewayContracts.FailedReceipt(
                    execution,
                    result.ErrorCode is { Length: > 0 } failedCode ? failedCode : "tool_failed",
                    result.SafeSummary,
                    result.Output,
                    pending.ApprovedByUser);
        }
    }

    public Task CancelAsync(ExecutionId executionId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync)
        {
            if (_pending.ContainsKey(executionId.Value))
            {
                _cancelled.Add(executionId.Value);
            }
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Forwards run-scoped cancellation to the runtime so an in-flight terminal
    /// execution terminates its whole process tree through the Job Object.
    ///
    /// Best effort by contract, exactly like the wire gateway: the caller
    /// commits the durable cancelled projection straight after this returns, so
    /// anything that escapes here would fail the cancel request and leave the
    /// run running *and* uncancelled. The runtime keys the cancel by run id and
    /// reports how many executions it stopped, so the run actually asked for is
    /// the one cancelled.
    /// </summary>
    public Task CancelRunAsync(RunId runId, CancellationToken cancellationToken)
    {
        try
        {
            _runtime.CancelRun(runId.Value);
        }
        catch (Exception error) when (error is not OperationCanceledException
            || !cancellationToken.IsCancellationRequested)
        {
            // A disposed runtime or a racing run close needs no cancel from
            // here: the durable cancel is what the caller actually promised.
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Tools whose results can carry an image (ADRs 0026 and 0031): a workspace image
    /// read and a computer screenshot. Only these learn the run's image-input pin.
    /// </summary>
    internal static bool ReturnsImages(string toolId) => toolId is "read" or "computer" or "browser";
}
