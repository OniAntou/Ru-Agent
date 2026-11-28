using RuApp.Models;

namespace RuApp.Services;

/// <summary>
/// The messages drawn at a chat's tail while its run has not read them yet.
/// </summary>
/// <remarks>
/// The chat a waiting copy belongs to is part of its identity. A session switch must keep a
/// live run's pending message — the run survives on the Host — but it must not let that copy
/// appear in the transcript of the chat now on screen, and one chat's stale entry must not
/// be positioned or counted against another chat. Entries are therefore scoped by session
/// and reconciled one session at a time: a copy the transcript already shows as read is
/// stale, while a steer the run has not read stays until it does.
/// </remarks>
internal sealed class WaitingSteerLedger
{
    private readonly Dictionary<(string SessionId, string ActivityId), ChatMessageItem> _entries = new();

    /// <summary>Records a waiting copy once; a delivery already recorded is refused.</summary>
    internal bool TryAdd(string sessionId, string activityId, ChatMessageItem waiting) =>
        _entries.TryAdd((sessionId, activityId), waiting);

    /// <summary>
    /// Removes the waiting copy of a delivery the run read. The activity id names exactly one
    /// steer, so it is found without knowing which chat's entry holds it.
    /// </summary>
    internal bool TryTake(string activityId, out ChatMessageItem? waiting)
    {
        foreach (var entry in _entries)
        {
            if (!string.Equals(entry.Key.ActivityId, activityId, StringComparison.Ordinal))
            {
                continue;
            }

            waiting = entry.Value;
            _entries.Remove(entry.Key);
            return true;
        }

        waiting = null;
        return false;
    }

    /// <summary>The waiting copy of one delivery in one chat, if this view still has it.</summary>
    internal bool TryGet(string sessionId, string activityId, out ChatMessageItem? waiting) =>
        _entries.TryGetValue((sessionId, activityId), out waiting);

    /// <summary>This chat's waiting copies, in the order they were recorded.</summary>
    internal IReadOnlyList<ChatMessageItem> ForSession(string sessionId) =>
        _entries.Where(entry => string.Equals(entry.Key.SessionId, sessionId, StringComparison.Ordinal))
            .Select(entry => entry.Value)
            .ToList();

    internal int CountForSession(string sessionId) =>
        _entries.Keys.Count(key => string.Equals(key.SessionId, sessionId, StringComparison.Ordinal));

    /// <summary>
    /// The delivery activity ids this chat's waiting copies are recorded under. A caller that
    /// knows which of them the transcript now owns prunes exactly the rest.
    /// </summary>
    internal IReadOnlyCollection<string> ActivityIdsForSession(string sessionId) =>
        _entries.Keys
            .Where(key => string.Equals(key.SessionId, sessionId, StringComparison.Ordinal))
            .Select(key => key.ActivityId)
            .ToArray();

    /// <summary>
    /// Index of this chat's first waiting copy in the transcript, or -1 when it has none.
    /// Rows the run adds stay above its own chat's waiting messages, never above another
    /// chat's copy that somehow lingers on screen.
    /// </summary>
    internal int FirstMessageIndex(IList<ChatMessageItem> messages, string sessionId)
    {
        ArgumentNullException.ThrowIfNull(messages);
        int first = -1;
        foreach (var entry in _entries)
        {
            if (!string.Equals(entry.Key.SessionId, sessionId, StringComparison.Ordinal))
            {
                continue;
            }

            int index = messages.IndexOf(entry.Value);
            if (index >= 0 && (first < 0 || index < first))
            {
                first = index;
            }
        }

        return first;
    }

    /// <summary>
    /// Drops this chat's waiting copies whose delivery activity id is not in
    /// <paramref name="keepActivityIds"/> — the entries whose steer the transcript does not
    /// own yet. Only the named chat is touched: entries of another chat belong to its run
    /// and are never cleared here.
    /// </summary>
    /// <returns>Number of stale entries removed.</returns>
    internal int PruneSession(string sessionId, IReadOnlySet<string> keepActivityIds)
    {
        ArgumentNullException.ThrowIfNull(keepActivityIds);
        var stale = _entries.Keys
            .Where(key => string.Equals(key.SessionId, sessionId, StringComparison.Ordinal)
                && !keepActivityIds.Contains(key.ActivityId))
            .ToList();
        foreach (var key in stale)
        {
            _entries.Remove(key);
        }

        return stale.Count;
    }
}
