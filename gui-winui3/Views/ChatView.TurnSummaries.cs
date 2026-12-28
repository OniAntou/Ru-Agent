using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using RuApp.Models;
using RuApp.Services;

namespace RuApp.Views
{
    public sealed partial class ChatView
    {
        private TurnActivitySummaryPoller? _turnSummaryPoller;
        private long _turnSummaryGeneration = -1;

        private TurnActivitySummaryPoller EnsureTurnSummaryPoller()
        {
            return _turnSummaryPoller ??= new TurnActivitySummaryPoller(
                (runId, token) => _apiService is { } api
                    ? api.GetRunActivitySummaryAsync(runId, token)
                    : Task.FromResult<ApiService.RunActivitySummarySnapshot?>(null),
                (runId, summary) =>
                {
                    if (DispatcherQueue.HasThreadAccess) ApplyTurnActivitySummary(runId, summary);
                    else DispatcherQueue.TryEnqueue(() => ApplyTurnActivitySummary(runId, summary));
                });
        }

        private void ApplyTurnActivitySummary(string runId, string summary)
        {
            if (string.IsNullOrWhiteSpace(summary)) return;
            foreach (var message in Messages)
            {
                if (message.Role == "assistant" && string.Equals(message.SourceRunId, runId, StringComparison.Ordinal))
                    message.AiActivitySummary = summary;
            }
        }

        private void TrackTurnActivitySummariesFromReplay(
            string sessionId, long generation, IReadOnlyList<SessionRunReplay> replayedRuns)
        {
            var poller = EnsureTurnSummaryPoller();
            if (_turnSummaryGeneration != generation)
            {
                _turnSummaryGeneration = generation;
                poller.Reset();
            }

            foreach (var run in replayedRuns)
            {
                if (run.ActivitySummaryStatus is "pending" or "running")
                    TrackTurnSummary(poller, sessionId, run.RunId);
            }
        }

        private void TrackCompletedTurnActivitySummary(string? runId)
        {
            if (string.IsNullOrWhiteSpace(runId) || _activeSessionId is not { Length: > 0 } sessionId) return;
            TrackTurnSummary(EnsureTurnSummaryPoller(), sessionId, runId);
        }

        private void TrackTurnSummary(TurnActivitySummaryPoller poller, string sessionId, string runId) =>
            poller.Track(runId, () => string.Equals(_activeSessionId, sessionId, StringComparison.Ordinal));
    }
}
