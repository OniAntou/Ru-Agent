using System.Text;
using System.Text.RegularExpressions;

namespace RuApp.Services;

/// <summary>One <c>@session:&lt;id&gt;</c> occurrence in draft text, at its UTF-16 offset.</summary>
public readonly record struct SessionReferenceOccurrence(int Index, int Length, string SessionId);

/// <summary>The unfinished mention at the caret that opens the composer's session picker.</summary>
public readonly record struct SessionReferenceTrigger(int Start, int Length, string Query)
{
    public int End => Start + Length;
}

/// <summary>Draft text after a reference edit, with the caret that edit wants next.</summary>
public readonly record struct SessionReferenceEdit(string Text, int CaretIndex);



/// <summary>
/// The desktop side of the <c>@session:&lt;id&gt;</c> mention (ADR 0071). The Host owns resolution;
/// these helpers only recognize the canonical form it accepts, help the user pick a chat, and
/// keep the draft text exact so the mention that leaves the composer is the one the Host reads.
/// </summary>
public static partial class SessionReferenceText
{
    /// <summary>Mirrors the Host's per-message bound; the Host still refuses a fourth mention.</summary>
    public const int MaximumReferences = 3;

    /// <summary>Long enough for a title with spaces, short enough not to swallow an ordinary paragraph after '@'.</summary>
    public const int MaximumQueryLength = 64;

    private const string RawPrefix = "session:";

    public static string For(string sessionId) => "@session:" + sessionId.Trim();

    /// <summary>Whether the value is a root-session id in the one spelling the Host parses.</summary>
    public static bool IsCanonicalId(string? value)
    {
        if (value is not { Length: 32 }) return false;
        foreach (var character in value)
            if (character is not ((>= '0' and <= '9') or (>= 'a' and <= 'f'))) return false;
        return true;
    }

    /// <summary>Every canonical mention in the text, in reading order. Titles and short ids are never mentions.</summary>
    public static IReadOnlyList<SessionReferenceOccurrence> Occurrences(string? text)
    {
        if (string.IsNullOrEmpty(text)) return [];
        var found = new List<SessionReferenceOccurrence>();
        foreach (Match match in Mention().Matches(text))
            found.Add(new SessionReferenceOccurrence(match.Index, match.Length, match.Groups["id"].Value));
        return found;
    }

    /// <summary>The distinct sessions named by the text, in first-appearance order.</summary>
    public static IReadOnlyList<string> Ids(string? text)
    {
        var ids = new List<string>();
        foreach (var occurrence in Occurrences(text))
            if (!ids.Contains(occurrence.SessionId, StringComparer.Ordinal)) ids.Add(occurrence.SessionId);
        return ids;
    }

    /// <summary>
    /// The <c>@query</c> being typed immediately before the caret, or null. The '@' must start a
    /// word the way the Host's mention does, and a canonical <c>@session:</c> is never a search.
    /// Spaces belong to the query so a title can be found by several words.
    /// </summary>
    public static SessionReferenceTrigger? FindTrigger(string? draft, int caret)
    {
        if (string.IsNullOrEmpty(draft) || caret <= 0 || caret > draft.Length) return null;
        var start = draft.LastIndexOf('@', caret - 1, caret);
        if (start < 0) return null;
        if (start > 0 && IsWordCharacter(draft[start - 1])) return null;
        var length = caret - start;
        if (length - 1 > MaximumQueryLength) return null;
        var body = draft.Substring(start + 1, length - 1);
        if (body.IndexOfAny(['\r', '\n', '\t']) >= 0) return null;
        if (body.StartsWith(RawPrefix, StringComparison.OrdinalIgnoreCase)) return null;
        return new SessionReferenceTrigger(start, length, body);
    }

    /// <summary>
    /// Removes every mention of one session, with one adjacent horizontal space, so removing a
    /// chip leaves the sentence readable and the caret stays near where it was.
    /// </summary>
    public static SessionReferenceEdit Remove(string draft, string sessionId, int caret = 0)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var id = sessionId.Trim();
        var removed = new List<(int Start, int End)>();
        foreach (var occurrence in Occurrences(draft))
        {
            if (!string.Equals(occurrence.SessionId, id, StringComparison.Ordinal)) continue;
            var start = occurrence.Index;
            var end = occurrence.Index + occurrence.Length;
            if (end < draft.Length && draft[end] is ' ' or '\t') end++;
            else if (start > 0 && draft[start - 1] is ' ' or '\t') start--;
            if (removed.Count > 0 && start <= removed[^1].End) removed[^1] = (removed[^1].Start, Math.Max(removed[^1].End, end));
            else removed.Add((start, end));
        }
        if (removed.Count == 0) return new SessionReferenceEdit(draft, Math.Clamp(caret, 0, draft.Length));

        var builder = new StringBuilder(draft.Length);
        var position = 0;
        foreach (var (start, end) in removed)
        {
            builder.Append(draft, position, start - position);
            position = end;
        }
        builder.Append(draft, position, draft.Length - position);

        caret = Math.Clamp(caret, 0, draft.Length);
        var nextCaret = caret;
        foreach (var (start, end) in removed)
        {
            if (end <= caret) nextCaret -= end - start;
            else if (start < caret) { nextCaret = start; break; }
            else break;
        }
        var text = builder.ToString();
        return new SessionReferenceEdit(text, Math.Clamp(nextCaret, 0, text.Length));
    }

    /// <summary>Whether a letter, digit or underscore would make the '@' part of a word or address.</summary>
    public static bool IsWordCharacter(char value) => char.IsLetterOrDigit(value) || value == '_' || value == '@';

    // The Host's rule (ADR 0071): a root session id is 32 lowercase hex characters, the mention
    // ends there, and an '@' glued to a word or another '@' is not a mention.
    [GeneratedRegex(@"(?<![\w@])@session:(?<id>[0-9a-f]{32})(?![\w-])", RegexOptions.CultureInvariant)]
    private static partial Regex Mention();
}
