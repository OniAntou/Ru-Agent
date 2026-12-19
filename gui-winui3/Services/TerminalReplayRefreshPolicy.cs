namespace RuApp.Services;

/// <summary>
/// Decides whether an opened transcript was painted from a run snapshot that has since
/// ended, before the open could adopt it. Replayed Started rows are live projections
/// (Thinking/tool rows); once the run is terminal they must be rebuilt from fresh replay
/// instead of staying frozen with running affordances after adoption is skipped.
/// </summary>
internal static class TerminalReplayRefreshPolicy
{
    /// <param name="painted">The replay the transcript was built from.</param>
    /// <param name="freshRuns">A newer run listing, when available.</param>
    /// <param name="observedTerminalRunId">A run GET that just reported terminal status.</param>
    internal static bool IsNeeded(
        IReadOnlyList<SessionRunReplay> painted,
        IReadOnlyList<ApiService.SessionRunRef>? freshRuns,
        string? observedTerminalRunId = null)
    {
        ArgumentNullException.ThrowIfNull(painted);
        if (painted.Count == 0) return false;

        var freshIds = freshRuns?.Select(run => run.RunId).ToHashSet(StringComparer.Ordinal);
        var terminalIds = freshRuns?
            .Where(run => run.IsTerminal)
            .Select(run => run.RunId)
            .ToHashSet(StringComparer.Ordinal) ?? new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(observedTerminalRunId)) terminalIds.Add(observedTerminalRunId);

        foreach (var replay in painted)
        {
            if (replay.EndedAt is not null) continue;
            if (terminalIds.Contains(replay.RunId)
                || (freshIds is not null && !freshIds.Contains(replay.RunId)))
            {
                return true;
            }
        }

        return false;
    }
}
