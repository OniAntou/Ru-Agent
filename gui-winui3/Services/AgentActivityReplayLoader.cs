using RuAgent.Protocol.Harness;
using RuApp.Models;

namespace RuApp.Services;

/// <summary>Loads durable run feeds in transcript order with bounded parallel reads.</summary>
internal static class AgentActivityReplayLoader
{
    internal const int MaximumConcurrentReads = 4;

    internal static async Task<IReadOnlyList<SessionRunReplay>> LoadAsync(
        string sessionId,
        Func<string, CancellationToken, Task<IReadOnlyList<ApiService.SessionRunRef>?>> listRuns,
        Func<string, CancellationToken, Task<ApiService.RunActivityReplay?>> listActivities,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(listRuns);
        ArgumentNullException.ThrowIfNull(listActivities);
        if (string.IsNullOrWhiteSpace(sessionId)) return Empty();

        var runs = await listRuns(sessionId, cancellationToken).ConfigureAwait(false);
        return await LoadRunsAsync(sessionId, runs, listActivities, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Same replay for a caller that already read the session's run list (the open path
    /// uses one listing for replay, usage and adoption instead of three).
    /// </summary>
    internal static Task<IReadOnlyList<SessionRunReplay>> LoadAsync(
        string sessionId,
        IReadOnlyList<ApiService.SessionRunRef>? runs,
        Func<string, CancellationToken, Task<ApiService.RunActivityReplay?>> listActivities,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(listActivities);
        return LoadRunsAsync(sessionId, runs, listActivities, cancellationToken);
    }

    private static async Task<IReadOnlyList<SessionRunReplay>> LoadRunsAsync(
        string sessionId,
        IReadOnlyList<ApiService.SessionRunRef>? runs,
        Func<string, CancellationToken, Task<ApiService.RunActivityReplay?>> listActivities,
        CancellationToken cancellationToken)
    {
        var empty = Empty();
        if (string.IsNullOrWhiteSpace(sessionId) || runs is null || runs.Count == 0 || cancellationToken.IsCancellationRequested)
            return empty;

        var slots = new SessionRunReplay?[runs.Count];
        using var gate = new SemaphoreSlim(MaximumConcurrentReads);
        var tasks = new Task[runs.Count];
        for (int index = 0; index < runs.Count; index++)
        {
            int slot = index;
            tasks[slot] = LoadSlotAsync(slot, runs[slot]);
        }

        try
        {
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return empty;
        }

        return slots.Select((slot, index) => slot ?? EmptyReplay(runs[index])).ToArray();

        async Task LoadSlotAsync(int slot, ApiService.SessionRunRef run)
        {
            try
            {
                await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    var replay = await listActivities(run.RunId, cancellationToken).ConfigureAwait(false);
                    slots[slot] = replay is null
                        ? EmptyReplay(run)
                        : new SessionRunReplay(
                            run.RunId,
                            RunActivityPageMerger.Items(replay, run.RunId),
                            replay.Transcript,
                            // A run still working is drawn by its live feed; rebuilding it from
                            // an older page would replace rows that arrived since the open.
                            run.IsTerminal ? replay.NextBeforeSequence : null,
                            run.IsTerminal ? replay.OlderCount : 0,
                            run.CreatedAt,
                            EndedAt(run),
                            FallbackNotice(run),
                            replay.ActivitySummary,
                            replay.ActivitySummaryStatus);
                }
                finally
                {
                    gate.Release();
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                slots[slot] = EmptyReplay(run);
            }
            catch (Exception)
            {
                // A damaged activity read preserves the transcript slot and lets
                // other runs render instead of shifting later assistant turns.
                slots[slot] = EmptyReplay(run);
            }
        }
    }

    private static IReadOnlyList<SessionRunReplay> Empty() => Array.AsReadOnly(Array.Empty<SessionRunReplay>());

    private static SessionRunReplay EmptyReplay(ApiService.SessionRunRef run) =>
        new(run.RunId, Array.Empty<AgentActivityItem>(), Array.Empty<ApiService.RunTranscriptEntry>(),
            StartedAt: run.CreatedAt, EndedAt: EndedAt(run), ModelFallbackNotice: FallbackNotice(run));

    private static string? FallbackNotice(ApiService.SessionRunRef run) =>
        run.ModelFallbackSourceCode is { } code ? ModelFallbackPresentation.Notice(run.ProviderModel, run.ProviderBackend, code) : null;

    /// <summary>A run still working has no end yet: its live feed settles the turn.</summary>
    private static DateTimeOffset? EndedAt(ApiService.SessionRunRef run) =>
        run.IsTerminal ? run.TerminalAt : null;
}
