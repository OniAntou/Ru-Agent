namespace RuApp.Services;

/// <summary>
/// One inline session reference in the composer text. <see cref="Start"/> and <see cref="Length"/>
/// locate the visible session title in the UTF-16 draft; the canonical id is never stored in
/// the text box and is substituted only in the prompt composed for the Host.
/// </summary>
public sealed record SessionReferenceSpan(
    string SessionId,
    string Title,
    int Start,
    int Length,
    bool IsResolved = true)
{
    public int End => Start + Length;
}

/// <summary>Draft text after placing an inline title reference, with the caret and its new span.</summary>
public readonly record struct InlineReferenceEdit(string Text, int CaretIndex, SessionReferenceSpan Span);

/// <summary>Draft text after removing one inline reference at the caret.</summary>
public readonly record struct InlineReferenceRemoval(string Text, int CaretIndex, SessionReferenceSpan Removed);

/// <summary>
/// Inline-mention editing for the desktop composer. A reference is a run of the visible session
/// title inside the ordinary draft text. These operations place that title, keep every span in
/// step with edits, and let Backspace or Delete detach the whole link at a boundary. They never
/// put a @session id in the visible text.</summary>
public static class SessionReferenceSpans
{
    public const string FallbackTitle = "Referenced chat";

    /// <summary>One line, readable title text; the title becomes visible inline so it cannot hold breaks.</summary>
    public static string NormalizeTitle(string? title)
    {
        var clean = string.Join(' ', (title ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return clean.Length == 0 ? FallbackTitle : clean;
    }

    /// <summary>
    /// Replaces the typed @query with the chat title itself, inline in the sentence. One
    /// separating space follows the title unless closing punctuation does, and the caret ends
    /// ready to continue the message. The returned span covers only the title characters.
    /// </summary>
    public static InlineReferenceEdit CompleteInline(string draft, SessionReferenceTrigger trigger, string sessionId, string? title)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentOutOfRangeException.ThrowIfNegative(trigger.Start);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(trigger.End, draft.Length);
        var clean = NormalizeTitle(title);
        var before = draft[..trigger.Start];
        var after = draft[trigger.End..];
        bool addSpace;
        if (after.Length > 0 && after[0] is ' ' or '\t')
        {
            after = after[1..];
            addSpace = after.Length == 0 || !IsClosingPunctuation(after[0]);
        }
        else
        {
            addSpace = after.Length == 0 || after[0] is '\r' or '\n'
                || (!char.IsWhiteSpace(after[0]) && !IsClosingPunctuation(after[0]));
        }
        var suffix = addSpace ? " " : string.Empty;
        var text = before + clean + suffix + after;
        var span = new SessionReferenceSpan(sessionId, clean, before.Length, clean.Length);
        return new InlineReferenceEdit(text, before.Length + clean.Length + suffix.Length, span);
    }

    /// <summary>
    /// Inserts a title at the caret for the session menu's Reference in new chat action,
    /// separated from a word it touches. Nothing is sent and no id enters the text.
    /// </summary>
    public static InlineReferenceEdit InsertInline(string draft, int caret, string sessionId, string? title)
    {
        ArgumentNullException.ThrowIfNull(draft);
        caret = Math.Clamp(caret, 0, draft.Length);
        var clean = NormalizeTitle(title);
        var before = draft[..caret];
        var after = draft[caret..];
        var prefix = before.Length > 0 && !char.IsWhiteSpace(before[^1]) ? " " : string.Empty;
        if (after.Length > 0 && after[0] is ' ' or '\t') after = after[1..];
        var addSpace = after.Length == 0 || !IsClosingPunctuation(after[0]);
        var suffix = addSpace ? " " : string.Empty;
        var inserted = prefix + clean + suffix;
        var span = new SessionReferenceSpan(sessionId, clean, before.Length + prefix.Length, clean.Length);
        return new InlineReferenceEdit(before + inserted + after, before.Length + inserted.Length, span);
    }

    /// <summary>
    /// Maps inline references across one ordinary text edit (typing, deleting, paste or
    /// replacement). A title stays linked when the edit is entirely before or after it,
    /// including insertion directly at its edges; an edit inside the title detaches that
    /// reference and leaves the edited words as plain text.
    /// </summary>
    public static IReadOnlyList<SessionReferenceSpan> Adjust(
        IReadOnlyList<SessionReferenceSpan> spans, string oldText, string newText)
    {
        ArgumentNullException.ThrowIfNull(spans);
        oldText ??= string.Empty;
        newText ??= string.Empty;
        if (string.Equals(oldText, newText, StringComparison.Ordinal)) return spans.ToArray();

        var prefix = 0;
        var limit = Math.Min(oldText.Length, newText.Length);
        while (prefix < limit && oldText[prefix] == newText[prefix]) prefix++;
        var suffix = 0;
        while (suffix < limit - prefix
            && oldText[oldText.Length - 1 - suffix] == newText[newText.Length - 1 - suffix]) suffix++;
        var oldEditStart = prefix;
        var oldEditEnd = oldText.Length - suffix;
        var removed = oldEditEnd - oldEditStart;
        var inserted = newText.Length - oldText.Length + removed;
        var delta = inserted - removed;

        var adjusted = new List<SessionReferenceSpan>(spans.Count);
        foreach (var span in spans)
        {
            if (span.Start < 0 || span.Length <= 0 || span.End > oldText.Length) continue;
            if (oldEditEnd <= span.Start)
            {
                adjusted.Add(span with { Start = span.Start + delta });
            }
            else if (oldEditStart >= span.End)
            {
                adjusted.Add(span);
            }
            // Any edit overlapping the title detaches the reference.
        }
        return adjusted;
    }

    /// <summary>
    /// Backspace or Delete at a title boundary detaches the whole inline link instead of
    /// chewing through its letters. Null when the key is an ordinary edit.
    /// </summary>
    public static InlineReferenceRemoval? RemoveAtCaret(
        string draft, int caret, bool backspace, IReadOnlyList<SessionReferenceSpan> spans)
    {
        if (string.IsNullOrEmpty(draft) || spans.Count == 0 || caret < 0 || caret > draft.Length) return null;
        SessionReferenceSpan? target = null;
        foreach (var span in spans)
        {
            bool hit = backspace
                ? caret == span.End || (caret == span.End + 1 && span.End < draft.Length && draft[span.End] is ' ' or '\t')
                : caret == span.Start;
            if (!hit) continue;
            if (target is null || span.Start < target.Start) target = span;
        }
        if (target is not { } removed) return null;

        var start = removed.Start;
        var end = removed.End;
        if (backspace && caret == end + 1 && end < draft.Length && draft[end] is ' ' or '\t')
        {
            end++;
        }
        else if (end < draft.Length && draft[end] is ' ' or '\t')
        {
            end++;
        }

        var before = draft[..start];
        var after = draft[end..];
        if (backspace && after.Length == 0) before = before.TrimEnd(' ', '\t');
        var text = before + after;
        return new InlineReferenceRemoval(text, Math.Min(start, text.Length), removed);
    }

    private static bool IsClosingPunctuation(char value) => value is ')' or ']' or '}' or ',' or '.' or ';' or ':' or '!' or '?';
}
