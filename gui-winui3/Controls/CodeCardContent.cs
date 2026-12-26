using System.Collections.Generic;

namespace RuApp.Controls;

/// <summary>One materialized inline of a code card: either a line break or a highlighted span.</summary>
internal readonly record struct CodeCardToken(bool IsBreak, CodeHighlighter.Span? Span);

/// <summary>
/// Pure token plan for updating a code card's body without rebuilding the whole
/// TextBlock: unchanged leading tokens keep their Run instances, which preserves a
/// selection and the ScrollViewer's horizontal offset across streaming updates.
/// </summary>
internal static class CodeCardContent
{
    public static IReadOnlyList<CodeCardToken> Tokens(
        IReadOnlyList<IReadOnlyList<CodeHighlighter.Span>> lines, int shownLines)
    {
        int count = Math.Clamp(shownLines, 0, lines.Count);
        var tokens = new List<CodeCardToken>();
        for (int line = 0; line < count; line++)
        {
            if (line > 0) tokens.Add(new CodeCardToken(IsBreak: true, Span: null));
            foreach (var span in lines[line])
            {
                if (span.Text.Length > 0) tokens.Add(new CodeCardToken(IsBreak: false, span));
            }
        }
        return tokens;
    }

    public static int RetainedTokenPrefix(
        IReadOnlyList<CodeCardToken> previous, IReadOnlyList<CodeCardToken> next)
    {
        int keep = 0;
        while (keep < previous.Count && keep < next.Count && previous[keep] == next[keep]) keep++;
        return keep;
    }
}
