using System.Collections.ObjectModel;
using RuApp.Models;

namespace RuApp.Services;

public sealed record SessionHistoryEntry(
    string Role,
    string Content,
    string? SourceRunId,
    int? MessageIndex = null,
    string? SourceMessageId = null,
    int ImageAttachmentCount = 0);

public sealed record SessionHistoryPage(
    string SessionId,
    IReadOnlyList<SessionHistoryEntry> Messages,
    int StartIndex,
    int TotalMessages,
    string? NextCursor,
    long HistoryEpoch,
    int RawMessageCount);

internal sealed class SessionHistoryPageCursor
{
    internal string? SessionId { get; private set; }
    internal long Generation { get; private set; }
    internal long HistoryEpoch { get; private set; }
    internal int StartIndex { get; private set; }
    internal int TotalMessages { get; private set; }
    internal int LoadedPageCount { get; private set; }
    internal string? NextCursor { get; private set; }
    internal bool IsInitialized { get; private set; }
    internal bool CanLoadEarlier => IsInitialized && NextCursor is not null;

    internal void Reset(string sessionId, long generation)
    {
        SessionId = sessionId;
        Generation = generation;
        HistoryEpoch = 0;
        StartIndex = 0;
        TotalMessages = 0;
        LoadedPageCount = 0;
        NextCursor = null;
        IsInitialized = false;
    }

    internal bool Owns(string sessionId, long generation) => IsInitialized
        && string.Equals(SessionId, sessionId, StringComparison.Ordinal)
        && Generation == generation;

    internal bool TrySetNewest(SessionHistoryPage page, string sessionId, long generation)
    {
        if (!IsValidPage(page, sessionId)
            || page.StartIndex + page.RawMessageCount != page.TotalMessages)
        {
            return false;
        }

        SessionId = sessionId;
        Generation = generation;
        HistoryEpoch = page.HistoryEpoch;
        StartIndex = page.StartIndex;
        TotalMessages = page.TotalMessages;
        LoadedPageCount = 1;
        NextCursor = page.NextCursor;
        IsInitialized = true;
        return true;
    }

    internal bool TryPrepend(SessionHistoryPage page, string sessionId, long generation)
    {
        if (!Owns(sessionId, generation)
            || page.HistoryEpoch != HistoryEpoch
            || page.TotalMessages != TotalMessages
            || !IsValidPage(page, sessionId)
            || page.StartIndex >= StartIndex
            || page.StartIndex + page.RawMessageCount != StartIndex)
        {
            return false;
        }

        StartIndex = page.StartIndex;
        NextCursor = page.NextCursor;
        TotalMessages = page.TotalMessages;
        LoadedPageCount++;
        return true;
    }

    private static bool IsValidPage(SessionHistoryPage page, string sessionId) =>
        string.Equals(page.SessionId, sessionId, StringComparison.Ordinal)
        && page.StartIndex >= 0
        && page.TotalMessages >= page.StartIndex
        && page.RawMessageCount >= page.Messages.Count
        && page.RawMessageCount >= 0
        && page.RawMessageCount <= page.TotalMessages - page.StartIndex;
}

internal sealed record SessionRunReplay(
    string RunId,
    IReadOnlyList<AgentActivityItem> Activities,
    IReadOnlyList<ApiService.RunTranscriptEntry> Transcript,
    long? NextBeforeSequence = null,
    int OlderCount = 0,
    DateTimeOffset? StartedAt = null,
    DateTimeOffset? EndedAt = null,
    string? ModelFallbackNotice = null,
    string? ActivitySummary = null,
    string? ActivitySummaryStatus = null)
{
    /// <summary>Older activity of this run is still unread on the Host.</summary>
    public bool HasMore => NextBeforeSequence is not null;
}

/// <summary>Joins durable messages and run replay by identity, never by tail position.</summary>
internal static class SessionTranscriptBuilder
{
    internal static void BindPersistedLiveTurn(IReadOnlyList<SessionHistoryEntry> history,
        string? runId, ChatMessageItem? user, ChatMessageItem assistant)
    {
        if (string.IsNullOrEmpty(runId)) return;
        var projected = SessionHistoryProjection.Project(history.Select(row => (row.Role, row.Content)));
        for (int index = 0; index < history.Count; index++)
        {
            var row = history[index];
            if (row.SourceRunId != runId || !projected[index].Render) continue;
            var target = row.Role == "assistant" ? assistant : row.Role == "user" ? user : null;
            if (target is null) continue;
            target.SourceRunId = runId;
            target.SourceMessageIndex = row.MessageIndex;
        }
    }

    public static List<ChatMessageItem> Build(
        IReadOnlyList<SessionHistoryEntry> history,
        IReadOnlyList<SessionRunReplay> runs,
        string? sessionId = null,
        bool completeHistory = true,
        IReadOnlyDictionary<string, string>? referenceTitles = null)
    {
        var byId = runs.ToDictionary(run => run.RunId, StringComparer.Ordinal);
        var projected = SessionHistoryProjection.Project(history.Select(row => (row.Role, row.Content)));
        var renderedRunIds = history.Select((row, i) => (row, i))
            .Where(pair => pair.row.Role == "assistant" && projected[pair.i].Render)
            .Select(pair => pair.row.SourceRunId).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var applied = new HashSet<string>(StringComparer.Ordinal);
        var fallbackNotices = new HashSet<string>(StringComparer.Ordinal);
        var messages = new List<ChatMessageItem>();
        string? pendingUserRun = null;

        // Messages carry no time of their own. A run starts when its message is sent, so
        // the run's start stands for it; a row with no known run shows none.
        ChatMessageItem Timed(string role, string? runId)
        {
            var started = runId is not null && byId.TryGetValue(runId, out var run) ? run.StartedAt : null;
            return started is { } at
                ? new ChatMessageItem { Role = role, SourceRunId = runId, Timestamp = at.LocalDateTime }
                : new ChatMessageItem { Role = role, SourceRunId = runId, HasSentTime = false };
        }

        void AppendUnansweredRun()
        {
            if (pendingUserRun is { } id && !renderedRunIds.Contains(id)
                && !applied.Contains(id) && byId.TryGetValue(id, out var replay)
                && (replay.Activities.Count > 0 || replay.Transcript.Count > 0))
            {
                var item = Timed("assistant", id);
                messages.AddRange(ApplyReplayAndSplit(item, replay));
                applied.Add(id);
            }
            pendingUserRun = null;
        }

        // Legacy messages have no run ids. Only a balanced history ending in an
        // assistant permits ordinal matching; unmatched runs must not steal an
        // older bubble. Modern/mixed histories always use explicit identities.
        var flags = projected.Select(row => row.Role == "assistant" && row.Render).ToArray();
        var legacy = completeHistory && history.All(row => string.IsNullOrEmpty(row.SourceRunId))
            && flags.Count(flag => flag) == runs.Count
            && history.LastOrDefault()?.Role == "assistant"
            ? ReloadActivitiesPolicy.PlaceReplayedRuns(runs.Count, flags) : null;

        for (int i = 0; i < history.Count; i++)
        {
            var row = history[i];
            if (row.Role == "user")
            {
                AppendUnansweredRun();
                pendingUserRun = row.SourceRunId;
            }
            if (!projected[i].Render) continue;
            var item = Timed(row.Role, row.SourceRunId);
            if (row.Role == "user")
            {
                var (displayText, spans) = SessionReferenceDisplay.UserMessageWithSpans(projected[i].Content, referenceTitles);
                item.Content = displayText;
                item.SessionReferences = spans;
            }
            else
            {
                item.Content = projected[i].Content;
            }
            item.SourceMessageIndex = row.MessageIndex ?? i;
            item.SessionId = sessionId;
            if (row.Role == "user") AttachedPromptDisplay.Apply(item);
            if (row.Role == "user" && row.ImageAttachmentCount > 0)
            {
                item.MissingImageCount = row.ImageAttachmentCount;
            }
            // A fallback run repeats the failed run's request (ADR 0066): its first message is
            // the notice that the model changed, not the user's words a second time. A steer
            // the run took later is the user's own and stays.
            if (row.Role == "user" && row.SourceRunId is { } fallbackRun
                && byId.TryGetValue(fallbackRun, out var fallbackReplay)
                && fallbackReplay.ModelFallbackNotice is { } notice
                && fallbackNotices.Add(fallbackRun))
            {
                item.Role = ModelFallbackPresentation.Role;
                item.Content = notice;
                item.MissingImageCount = 0;
                item.Attachments.Clear();
            }
            if (row.Role == "assistant")
            {
                SessionRunReplay? replay = null;
                if (row.SourceRunId is { } id) byId.TryGetValue(id, out replay);
                else if (legacy is not null && legacy[i].ReplayIndex >= 0)
                    replay = runs[legacy[i].ReplayIndex];
                if (replay is not null && applied.Add(replay.RunId))
                {
                    item.SourceRunId = replay.RunId;
                    messages.AddRange(ApplyReplayAndSplit(item, replay));
                    continue;
                }
                // A steer the run read is drawn as the user's message between two replies.
                messages.AddRange(TranscriptSteerSplitter.Split(item));
                continue;
            }
            messages.Add(item);
        }
        if (completeHistory) AppendUnansweredRun();
        ApplyActivitySummaries(messages, byId);
        return messages;
    }

    /// <summary>
    /// Draws a replayed run onto its reply and splits it around the steers it read. The first
    /// reply part, which sits above everything else the run showed, carries the cursor to the
    /// run's older activity when the Host has more. The reply's own persisted text is captured
    /// before the replay rebuilds it, so a later page can rebuild around the same answer.
    /// </summary>
    internal static IReadOnlyList<ChatMessageItem> ApplyReplayAndSplit(
        ChatMessageItem message, SessionRunReplay replay, string? persistedText = null)
    {
        persistedText ??= message.Content;
        ApplyReplay(message, replay);
        // A reopened turn never streamed here, so its parts are timed from the run's recorded
        // start, steers and end, never from what the message held before. With older activity
        // still unread, the part above the first steer shown may begin on that page, so its
        // start is not known; a run without steers is one part from start to end either way.
        var steered = message.Segments?.Any(segment => segment is ActivitySegment { IsSteer: true }) == true;
        var startedAt = steered && replay.HasMore ? null : replay.StartedAt?.LocalDateTime;
        var parts = TranscriptSteerSplitter.Split(message, startedAt, replay.EndedAt?.LocalDateTime);
        foreach (var part in parts)
        {
            part.OlderActivity = null;
            if (replay.ActivitySummary is { Length: > 0 } summary) part.AiActivitySummary = summary;
        }
        if (replay.NextBeforeSequence is { } next
            && parts.FirstOrDefault(part => part.Role == "assistant") is { } first)
        {
            first.OlderActivity = new RunActivityPaging(replay.RunId, next, replay.OlderCount, persistedText);
        }

        return parts;
    }

    private static void ApplyActivitySummaries(
        IEnumerable<ChatMessageItem> messages, IReadOnlyDictionary<string, SessionRunReplay> byId)
    {
        foreach (var part in messages)
        {
            if (part.Role == "assistant" && part.SourceRunId is { } runId
                && byId.TryGetValue(runId, out var replay) && replay.ActivitySummary is { Length: > 0 } summary)
                part.AiActivitySummary = summary;
        }
    }

    private static void ApplyReplay(ChatMessageItem message, SessionRunReplay replay)
    {
        message.AgentActivities = new ObservableCollection<AgentActivityItem>(replay.Activities);
        AgentActivityGrouper.Reconcile(message.AgentActivities);
        var built = AgentReplaySegmentBuilder.Build(replay.Activities, replay.Transcript, message.Content);
        if (built is null) return;
        message.Content = built.Content;
        message.Segments = built.Segments;
        message.ActivitySplitOffsets = built.Offsets;
    }
}
