using RuAgent.Harness.Core.Persistence;

namespace RuAgent.Harness.Core;

/// <summary>
/// Closes a model step that started but whose result was suppressed because the run changed
/// during generation. The durable step boundary treats any <c>model.step_started</c> without a
/// matching <c>model.step_completed</c> as a step still in flight, so without this closing
/// event a suppressed step leaves the boundary closed for the rest of the run: steers and
/// subagent inbox messages are never delivered, and a waiting steer then turns every later
/// final reply into narration instead of letting the run finish (ADR 0056).
/// </summary>
internal static class SuppressedModelStep
{
    public const string SafeCode = "suppressed";
    private const int MaximumAttempts = 8;

    public static async Task CloseAsync(
        IHarnessEventStore store,
        IIdGenerator ids,
        ITimeProvider time,
        RunId runId,
        ModelStepId modelStepId,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < MaximumAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var run = await store.GetRunAsync(runId, cancellationToken).ConfigureAwait(false);
            if (run is null || run.State != HarnessRunState.Running) return;
            var next = run.Advance(run.Status, run.BudgetWindow, run.ModelStepsInWindow,
                run.ToolCallsInWindow, 1, time.UtcNow);
            var commit = new HarnessCommit(runId, run.Version, next,
                [new HarnessEventIntent(ids.NewEventId(), HarnessEventKind.ModelStepCompleted,
                    modelStepId: modelStepId, safeCode: SafeCode)],
                Array.Empty<HarnessPayloadIntent>(), Array.Empty<ConversationOutboxIntent>());
            HarnessCommitResult result;
            try
            {
                result = await store.CommitAsync(commit, cancellationToken).ConfigureAwait(false);
            }
            catch (AgentRunStateException conflict) when (conflict.Code == "run_version_conflict")
            {
                continue;
            }

            if (result.Outcome == HarnessCommitOutcome.VersionConflict) continue;
            return;
        }
    }
}
