using System.Collections.Concurrent;
using RuAgent.Harness.Core.Context;
using RuAgent.Harness.Core.Persistence;

namespace RuAgent.Harness.Core;

/// <summary>
/// Spacing for optional compactions, the ones the next request does not need in order to fit.
/// When the trigger sits close to the fixed prompt (system instructions and tool declarations),
/// a compaction frees about one step of growth: the next step crossed the trigger again and the
/// run summarized every step, re-reading the files each checkpoint had replaced. A checkpoint
/// that failed was likewise tried again on every step, two model calls each, without a trace.
/// </summary>
internal sealed partial class AgentRunCompaction
{
    /// <summary>
    /// Model steps an optional compaction waits after the latest checkpoint, or after an optional
    /// checkpoint that could not be made. A required compaction never waits.
    /// </summary>
    internal const int MinimumStepsBetweenOptionalCompactions = 3;

    private readonly ConcurrentDictionary<RunId, CompactionPosition> _failedOptionalCompactions = new();

    /// <summary>Where history stands against its checkpoints: the latest summary and the steps after it.</summary>
    internal readonly record struct CompactionPosition(string? LatestSummaryId, int StepsSinceSummary);

    internal static CompactionPosition PositionOf(ModelContextSnapshot context)
    {
        string? summary = null;
        var steps = 0;
        foreach (var entry in context.Entries)
        {
            if (entry.Kind == ModelContextEntryKind.Summary)
            {
                summary = entry.SourceId;
                steps = 0;
            }
            else if (entry.AssistantStep is not null)
            {
                steps++;
            }
        }

        return new CompactionPosition(summary, steps);
    }

    /// <summary>
    /// True when an optional compaction should wait: too few steps since the latest checkpoint
    /// (token trigger only), or since an optional checkpoint failed against the same history.
    /// </summary>
    private bool OptionalCompactionWaits(RunId runId, ModelContextSnapshot context, bool spaceAfterCheckpoint)
    {
        var position = PositionOf(context);
        if (spaceAfterCheckpoint && position.LatestSummaryId is not null
            && position.StepsSinceSummary < MinimumStepsBetweenOptionalCompactions)
        {
            return true;
        }

        return _failedOptionalCompactions.TryGetValue(runId, out var failed)
            && string.Equals(failed.LatestSummaryId, position.LatestSummaryId, StringComparison.Ordinal)
            && position.StepsSinceSummary - failed.StepsSinceSummary < MinimumStepsBetweenOptionalCompactions;
    }

    /// <summary>
    /// Records an optional compaction that was not committed: the run keeps working, the next
    /// attempt waits, and a run note keeps the failure code. Returns null on a lost commit race.
    /// </summary>
    private async Task<AgentRun?> RecordOptionalCompactionFailureAsync(
        AgentRun run,
        ModelContextSnapshot context,
        ContextCompactionResult compaction,
        CancellationToken cancellationToken)
    {
        _failedOptionalCompactions[run.RunId] = PositionOf(context);
        if (compaction.Outcome != ContextCompactionOutcome.NotAvailable
            || compaction.ErrorCode is not { } code
            || !HarnessIdentifier.IsSafeCode(code))
        {
            return run;
        }

        var next = run.Advance(run.Status, run.BudgetWindow, run.ModelStepsInWindow,
            run.ToolCallsInWindow, 1, _time.UtcNow);
        var commit = await _store.CommitAsync(new HarnessCommit(run.RunId, run.Version, next,
                [new HarnessEventIntent(_ids.NewEventId(), HarnessEventKind.RunNoteAdded, safeCode: code)], [], []),
                cancellationToken)
            .ConfigureAwait(false);
        return commit.Outcome == HarnessCommitOutcome.Committed ? commit.Run : null;
    }

    private void ForgetOptionalCompactionFailure(RunId runId) => _failedOptionalCompactions.TryRemove(runId, out _);
}
