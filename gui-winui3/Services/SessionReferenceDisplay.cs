using System.Text;

namespace RuApp.Services;

/// <summary>One readable reference title inside a displayed user message.</summary>
public sealed record SessionReferencePresentationSpan(string SessionId, string Title, int Start, int Length)
{
    public int End => Start + Length;
}

/// <summary>
/// Renders canonical <c>@session:&lt;id&gt;</c> mentions from stored user prompts for the
/// desktop transcript. The Host keeps the mentions in durable history so later runs and native
/// continuations resolve the same sources; the client never shows a raw id. A known id becomes
/// its readable chat title, and an unknown one is dropped with one adjacent space. The plain
/// text stays what copy and the rail preview use, while the bubble styles each title as a link.
/// </summary>
public static class SessionReferenceDisplay
{
    public const string LinkScheme = "ru-session:";

    /// <summary>Plain readable text and the positions of its reference titles.</summary>
    public static (string Text, IReadOnlyList<SessionReferencePresentationSpan> Spans) UserMessageWithSpans(
        string? content, IReadOnlyDictionary<string, string>? titles = null)
    {
        var text = content ?? string.Empty;
        var occurrences = SessionReferenceText.Occurrences(text);
        if (occurrences.Count == 0) return (text, []);

        var display = new StringBuilder(text.Length);
        var spans = new List<SessionReferencePresentationSpan>();
        var cursor = 0;
        foreach (var occurrence in occurrences)
        {
            if (occurrence.Index < cursor) continue;
            var start = occurrence.Index;
            var end = start + occurrence.Length;
            var title = titles is not null
                && titles.TryGetValue(occurrence.SessionId, out var known)
                && !string.IsNullOrWhiteSpace(known)
                ? SessionReferenceSpans.NormalizeTitle(known)
                : null;
            if (title is null)
            {
                if (start > cursor && text[start - 1] is ' ' or '\t') start--;
                else if (end < text.Length && text[end] is ' ' or '\t') end++;
            }
            display.Append(text, cursor, start - cursor);
            if (title is not null)
            {
                var spanStart = display.Length;
                display.Append(title);
                spans.Add(new SessionReferencePresentationSpan(occurrence.SessionId, title, spanStart, title.Length));
            }
            cursor = end;
        }
        display.Append(text, cursor, text.Length - cursor);
        return (display.ToString(), spans);
    }

    public static string UserMessage(string? content, IReadOnlyDictionary<string, string>? titles = null) =>
        UserMessageWithSpans(content, titles).Text;

    /// <summary>
    /// Markdown for the user bubble: each reference title becomes a clickable
    /// <c>[title](ru-session:id)</c> link. Only the user bubble enables these links;
    /// assistant text can never mint one.
    /// </summary>
    public static string BubbleMarkdown(string? content, IReadOnlyList<SessionReferencePresentationSpan>? spans)
    {
        var text = content ?? string.Empty;
        if (spans is null || spans.Count == 0) return text;
        var ordered = spans
            .Where(span => SessionReferenceText.IsCanonicalId(span.SessionId)
                && span.Start >= 0 && span.Length > 0 && span.End <= text.Length
                && string.CompareOrdinal(text, span.Start, span.Title, 0, span.Length) == 0)
            .OrderBy(span => span.Start)
            .ToArray();
        if (ordered.Length == 0) return text;

        var builder = new StringBuilder(text.Length + ordered.Length * 32);
        var cursor = 0;
        foreach (var span in ordered)
        {
            if (span.Start < cursor) continue;
            builder.Append(text, cursor, span.Start - cursor);
            builder.Append('[').Append(EscapeLabel(span.Title)).Append("](")
                .Append(LinkScheme).Append(span.SessionId).Append(')');
            cursor = span.End;
        }
        builder.Append(text, cursor, text.Length - cursor);
        return builder.ToString();
    }

    /// <summary>Maps the composer's inline title spans onto the readable user bubble text.</summary>
    public static IReadOnlyList<SessionReferencePresentationSpan> FromComposerSpans(
        IReadOnlyList<SessionReferenceSpan>? spans) =>
        (spans ?? []).Where(span => SessionReferenceText.IsCanonicalId(span.SessionId)
                && span.Start >= 0 && span.Length > 0)
            .Select(span => new SessionReferencePresentationSpan(span.SessionId, span.Title, span.Start, span.Length))
            .ToArray();

    private static string EscapeLabel(string value) => value
        .Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("[", "\\[", StringComparison.Ordinal)
        .Replace("]", "\\]", StringComparison.Ordinal);
}
