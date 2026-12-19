using RuApp.Models;

namespace RuApp.Services;

/// <summary>
/// App and composer messages (a rejected attachment, a full queue, a run that failed)
/// written into the transcript where they happened, instead of a status line above the
/// composer.
/// </summary>
/// <remarks>
/// <para>
/// A notice is local: history does not hold it, and a reload merges rows by position.
/// Each notice remembers the row it followed, so the view takes notices out before a
/// reload and puts them back after that row: found by instance, else by its history
/// index, else by how many rows preceded it. A notice whose row is gone (a rewind) is
/// dropped.
/// </para>
/// <para>
/// A composer message is transient, as the old status line was: a new one replaces the
/// previous one while that is still the last row, and clearing it removes it from there.
/// A failure notice is never replaced or cleared this way.
/// </para>
/// </remarks>
internal sealed class ChatNotices
{
    /// <summary>The chat row role of a notice.</summary>
    public const string Role = "notice";

    private sealed record Held(ChatMessageItem Item, ChatMessageItem? AfterRow, int? AfterHistoryIndex, int AfterCount);

    private readonly List<Held> _held = [];
    private ChatMessageItem? _local;

    internal int Count => _held.Count;

    internal static bool IsNotice(ChatMessageItem item) => item.Role == Role;

    /// <summary>Whether any row is part of the conversation rather than a notice.</summary>
    internal static bool HasConversationRows(IEnumerable<ChatMessageItem> rows) => rows.Any(row => !IsNotice(row));

    /// <summary>
    /// Appends a notice; null when the text is blank or the last row already says the same,
    /// so a message raised again by the next refresh does not stack.
    /// </summary>
    internal ChatMessageItem? Post(IList<ChatMessageItem> rows, string? text, bool isError = false)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (rows.Count > 0 && rows[^1] is { Role: Role } last && last.Content == text && last.IsError == isError)
            return null;

        var after = LastConversationRow(rows);
        var item = new ChatMessageItem { Role = Role, Content = text, IsError = isError };
        _held.Add(new Held(item, after, after?.SourceMessageIndex, CountConversationRows(rows)));
        rows.Add(item);
        return item;
    }

    /// <summary>
    /// A composer message: rewrites the previous one in place while it is still the last
    /// row, otherwise appends. Returns the row that shows it, or null when nothing changed.
    /// </summary>
    internal ChatMessageItem? PostLocal(IList<ChatMessageItem> rows, string? text)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (_local is not null && rows.Count > 0 && ReferenceEquals(rows[^1], _local))
        {
            if (_local.Content == text) return null;
            _local.Content = text;
            return _local;
        }

        var posted = Post(rows, text);
        if (posted is not null) _local = posted;
        return posted;
    }

    /// <summary>The composer message no longer applies: it leaves the transcript if it is still last.</summary>
    internal void ClearLocal(IList<ChatMessageItem> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (_local is { } local && rows.Count > 0 && ReferenceEquals(rows[^1], local))
        {
            rows.RemoveAt(rows.Count - 1);
            _held.RemoveAll(held => ReferenceEquals(held.Item, local));
        }

        _local = null;
    }

    /// <summary>Whether the transcript still shows this notice.</summary>
    internal static bool IsShown(IList<ChatMessageItem> rows, ChatMessageItem? notice)
        => notice is not null && rows.Contains(notice);

    /// <summary>Takes every notice out of the rows, keeping them for <see cref="Restore"/>.</summary>
    internal static void Detach(IList<ChatMessageItem> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        for (var index = rows.Count - 1; index >= 0; index--)
        {
            if (IsNotice(rows[index])) rows.RemoveAt(index);
        }
    }

    /// <summary>Puts the kept notices back after the rows that preceded them.</summary>
    internal void Restore(IList<ChatMessageItem> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        Detach(rows);
        if (rows.Count == 0)
        {
            Clear();
            return;
        }

        // Positions among the conversation rows, decided before any notice is inserted.
        var placed = new List<(Held Notice, int After)>(_held.Count);
        foreach (var held in _held)
        {
            if (Locate(rows, held) is { } after) placed.Add((held, after));
        }

        _held.Clear();
        var inserted = 0;
        // Stable: notices after the same row keep the order they were raised in.
        foreach (var (notice, after) in placed.OrderBy(entry => entry.After))
        {
            rows.Insert(after + inserted, notice.Item);
            inserted++;
            _held.Add(notice);
        }

        if (_local is not null && !_held.Any(held => ReferenceEquals(held.Item, _local))) _local = null;
    }

    /// <summary>Forgets every notice, for a transcript that belongs to another session.</summary>
    internal void Clear()
    {
        _held.Clear();
        _local = null;
    }

    /// <summary>The count of conversation rows the notice goes after, or null when its row is gone.</summary>
    private static int? Locate(IList<ChatMessageItem> rows, Held held)
    {
        if (held.AfterRow is null) return held.AfterCount == 0 ? 0 : Fallback(rows, held);
        var byInstance = rows.IndexOf(held.AfterRow);
        if (byInstance >= 0) return byInstance + 1;
        if (held.AfterHistoryIndex is { } historyIndex)
        {
            // A reload replaced the row; history numbers it the same way. Not found means
            // the row itself is gone, as after a rewind.
            for (var index = rows.Count - 1; index >= 0; index--)
            {
                if (rows[index].SourceMessageIndex == historyIndex) return index + 1;
            }

            return null;
        }

        return Fallback(rows, held);
    }

    // A live row history has not numbered yet (the turn just sent): the reload returns the
    // same rows, so the count before the notice still places it.
    private static int? Fallback(IList<ChatMessageItem> rows, Held held)
        => held.AfterCount <= rows.Count ? held.AfterCount : null;

    private static ChatMessageItem? LastConversationRow(IList<ChatMessageItem> rows)
    {
        for (var index = rows.Count - 1; index >= 0; index--)
        {
            if (!IsNotice(rows[index])) return rows[index];
        }

        return null;
    }

    private static int CountConversationRows(IList<ChatMessageItem> rows)
    {
        var count = 0;
        foreach (var row in rows)
        {
            if (!IsNotice(row)) count++;
        }

        return count;
    }
}
