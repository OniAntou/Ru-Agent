using RuAgent.Client;
using RuAgent.Protocol.Harness;
using RuApp.Models;

namespace RuApp.Services;

internal readonly record struct AgentActivityFeedUpdate(
    AgentActivityItem Item,
    bool Added,
    bool Changed,
    IReadOnlyList<TodoItemModel>? TodoPanelItems);

/// <summary>Maintains activity identity and arrival order independently of view effects.</summary>
internal sealed class AgentActivityFeedPresenter
{
    private readonly Dictionary<string, AgentActivityItem> _items = new(StringComparer.Ordinal);

    internal AgentActivityFeedUpdate? Apply(AgentActivityModel activity, ICollection<AgentActivityItem> rows)
    {
        ArgumentNullException.ThrowIfNull(activity);
        ArgumentNullException.ThrowIfNull(rows);
        if (string.IsNullOrWhiteSpace(activity.ActivityId)) return null;

        var now = Environment.TickCount64;
        if (_items.TryGetValue(activity.ActivityId, out var existing))
        {
            var wasRunning = existing.IsRunning;
            var changed = existing.UpdateFrom(activity);
            if (changed) existing.ObserveLiveFrame(created: false, wasRunning, now);
            return new AgentActivityFeedUpdate(existing, Added: false, Changed: changed,
                TodoPanelItems: activity.Todos is null ? null : LatestTodos(rows));
        }

        var item = new AgentActivityItem(activity);
        // Only this path sees a row happen live; replay and adoption never call it.
        item.ObserveLiveFrame(created: true, wasRunning: false, now);
        // A live row newer than a still-Started Thinking row proves that row's
        // transient completion frame was missed (for example while reattaching).
        // Settle it in place; a real Completed frame remains free to enrich it.
        foreach (var other in rows)
        {
            if (!ReferenceEquals(other, item))
            {
                other.SettleSupersededThinking();
            }
        }

        _items.Add(item.ActivityId, item);
        rows.Add(item);
        return new AgentActivityFeedUpdate(item, Added: true, Changed: true,
            TodoPanelItems: activity.Todos is null ? null : LatestTodos(rows));
    }

    internal void RegisterExisting(AgentActivityItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        _items.TryAdd(item.ActivityId, item);
    }

    /// <summary>
    /// Rebuilds a running Thinking row from the first reasoning preview when its original
    /// transient start frame was missed, as happens after reopening a session whose model
    /// step began while another session was on screen. The Host's live activity or durable
    /// replay still owns the row identity; this only recreates the row the preview names.
    /// Returns null for a reset/terminal/parked run or a preview outside the active session.
    /// </summary>
    internal static AgentActivityModel? ThinkingFromPreview(
        AgentReasoningPreviewModel preview,
        AgentRunModel? run,
        string? activeSessionId)
    {
        ArgumentNullException.ThrowIfNull(preview);
        if (string.IsNullOrWhiteSpace(preview.ActivityId)
            || preview.IsReset
            || run is null
            || !string.Equals(run.SessionId, activeSessionId, StringComparison.Ordinal)
            || !string.Equals(run.Status, "running", StringComparison.Ordinal))
        {
            return null;
        }

        // Same shape as the live started Thinking frame: no detail yet (the preview is
        // the detail) and no sequences, so the real completion frame is always accepted.
        return new AgentActivityModel(
            preview.ActivityId,
            AgentActivityKind.Thinking,
            AgentActivityState.Started,
            FileName: null,
            LineStart: null,
            LineEnd: null,
            Symbol: null,
            Count: null,
            Added: null,
            Removed: null,
            DurationMs: null,
            SafeCode: "in_progress",
            ToolDisplay: null,
            DurableSequence: null,
            TransientSequence: null);
    }

    /// <summary>
    /// Routes one absolute thinking-preview line to the row it names. An id this feed has
    /// never seen is refused here: the activity frame owns arrival, and the view may
    /// synthesize a missing row from the preview before calling again.
    /// </summary>
    /// <returns>True when the row exists and absorbed the line.</returns>
    internal bool ApplyThinkingPreview(string activityId, string text)
    {
        if (string.IsNullOrEmpty(activityId) || !_items.TryGetValue(activityId, out var item))
        {
            return false;
        }

        item.SetThinkingPreview(text);
        return true;
    }

    /// <summary>
    /// Settles the Thinking row a durable <c>model.step_completed</c> names if it is still
    /// running; a row already settled with its completion details is left untouched.
    /// </summary>
    internal bool SettleThinking(string activityId, ICollection<AgentActivityItem> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (string.IsNullOrEmpty(activityId)
            || !_items.TryGetValue(activityId, out var item)
            || !rows.Contains(item))
        {
            return false;
        }

        return item.SettleSupersededThinking();
    }

    internal IReadOnlyList<TodoItemModel>? RegisterReplayedMessages(IEnumerable<ChatMessageItem> messages)
    {
        ArgumentNullException.ThrowIfNull(messages);
        IReadOnlyList<TodoItemModel>? latestTodos = null;
        foreach (var message in messages)
        {
            if (message.AgentActivities is not { } activities) continue;
            foreach (var item in activities)
            {
                RegisterExisting(item);
                if (item.Todos is not null) latestTodos = item.Todos;
            }
        }

        return latestTodos;
    }

    internal void Clear() => _items.Clear();

    /// <summary>The newest still-running terminal row, if any, to reattach output on adoption.</summary>
    internal static AgentActivityItem? RunningTerminalRow(IEnumerable<AgentActivityItem> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows.LastOrDefault(static item => item.Kind == AgentActivityKind.Terminal && item.IsRunning);
    }

    private static IReadOnlyList<TodoItemModel>? LatestTodos(IEnumerable<AgentActivityItem> rows) =>
        rows.LastOrDefault(static item => item.Todos is not null)?.Todos;
}
