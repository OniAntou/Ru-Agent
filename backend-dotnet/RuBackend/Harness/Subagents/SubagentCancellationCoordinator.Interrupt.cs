using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Core.Subagents;
using RuAgent.Harness.Persistence;
using RuAgent.Harness.Persistence.Subagents;
using RuAgent.Protocol.Subagents;

namespace RuBackend.Harness.Subagents;

public sealed partial class SubagentCancellationCoordinator
{
    /// <summary>
    /// Soft interrupt: stop the child's current attempt without setting its permanent
    /// cancellation tombstone. The attempt settles as Interrupted, so queued follow-up
    /// messages can continue the same child in a new attempt under the same policy.
    /// Returns false when the visible child is already terminal (an accepted no-op).
    /// </summary>
    public async Task<bool> InterruptAsync(RunId callerRoot, string agentId, CancellationToken ct)
    {
        if (!SubagentContractValidator.IsValidId(agentId))
            throw new HarnessStoreException("subagent_arguments_invalid");
        var visible = await agents.FindVisibleAsync(callerRoot, agentId, ct).ConfigureAwait(false)
            ?? throw new HarnessStoreException("subagent_not_found");
        if (visible.Canceled) throw new HarnessStoreException("subagent_canceled");
        if (await agents.IsFamilyCanceledAsync(visible.RootRunId, ct).ConfigureAwait(false))
            throw new HarnessStoreException("subagent_root_inactive");
        // visible.AgentId is canonical even when the caller passed a short name.
        var attempt = await agents.GetLatestAttemptAsync(visible.RootRunId, visible.AgentId, ct).ConfigureAwait(false)
            ?? throw new HarnessStoreException("subagent_not_found");
        if (attempt.Run.State.IsTerminal()) return false;
        try { await cleanup.CancelAndRemoveRunAsync(attempt.Run.RunId, ct).ConfigureAwait(false); }
        catch (Exception error) when (error is not OperationCanceledException || !ct.IsCancellationRequested)
        { throw new HarnessStoreException("subagent_interrupt_incomplete"); }
        await CloseInterruptedAsync(attempt.Run.RunId, ct).ConfigureAwait(false);
        return true;
    }

    private async Task CloseInterruptedAsync(RunId runId, CancellationToken ct)
    {
        for (var retry = 0; retry < 3; retry++)
        {
            var run = await events.GetRunAsync(runId, ct).ConfigureAwait(false);
            if (run is null || run.State.IsTerminal()) return;
            var commit = SubagentAdmission.CreateInterruptedCommit(run,
                new("evt_" + Guid.NewGuid().ToString("N")), "subagent_interrupted", time.UtcNow);
            var result = await events.CommitAsync(commit, ct).ConfigureAwait(false);
            if (result.Outcome == HarnessCommitOutcome.Committed) return;
            if (result.Outcome != HarnessCommitOutcome.VersionConflict)
                throw new HarnessStoreException("subagent_interrupt_incomplete");
        }
        throw new HarnessStoreException("subagent_interrupt_conflict");
    }
}
