using System.Text;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace RuApp.Controls;

/// <summary>Identifies the unchanged block prefix, including resolved reference links.</summary>
internal sealed record MarkdownRenderKey(Type Kind, string Source, string Links);

internal static class MarkdownRenderPlan
{
    internal static string PrepareSource(string value)
    {
        var lines = value.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var recovered = new List<string>(lines.Length);
        char fence = '\0';
        int fenceLength = 0;
        foreach (var line in lines)
        {
            var start = line.TrimStart();
            int run = 0;
            if (start.Length > 0 && start[0] is '`' or '~')
                while (run < start.Length && start[run] == start[0]) run++;
            if (fence != '\0')
            {
                recovered.Add(line);
                if (run >= fenceLength && start[0] == fence && string.IsNullOrWhiteSpace(start[run..])) fence = '\0';
            }
            else if (run >= 3)
            {
                fence = start[0];
                fenceLength = run;
                recovered.Add(line);
            }
            else if (line.StartsWith("    ", StringComparison.Ordinal) || line.StartsWith('\t')) recovered.Add(line);
            else recovered.AddRange(Services.MarkdownRecovery.SplitLine(line));
        }
        return string.Join('\n', recovered);
    }

    internal static IReadOnlyList<MarkdownRenderKey> Keys(MarkdownDocument document, string source)
    {
        var keys = new MarkdownRenderKey[document.Count];
        for (int index = 0; index < document.Count; index++)
        {
            var block = document[index];
            keys[index] = new MarkdownRenderKey(block.GetType(), KeySource(block, source), LinksKey(block));
        }
        return keys;
    }

    /// <summary>
    /// The block's source as the key sees it. Markdig leaves an unclosed fenced code
    /// block's span over its opening fence while its lines grow, so key the whole tail
    /// until the fence closes; otherwise a streaming code card would look unchanged.
    /// </summary>
    private static string KeySource(Block block, string source)
    {
        if (block is FencedCodeBlock { ClosingFencedCharCount: 0 }
            && block.Span.Start >= 0 && block.Span.Start < source.Length)
        {
            return source[block.Span.Start..];
        }

        return block.Span.Start >= 0 && block.Span.End >= block.Span.Start && block.Span.End < source.Length
            ? source.Substring(block.Span.Start, block.Span.Length)
            : string.Empty;
    }

    private static string LinksKey(Block block)
    {
        StringBuilder? builder = null;
        if (block is LeafBlock leaf)
        {
            if (leaf.Inline is not null) AppendLinks(leaf.Inline, ref builder);
        }
        else
        {
            foreach (var item in block.Descendants().OfType<LeafBlock>())
            {
                if (item.Inline is not null) AppendLinks(item.Inline, ref builder);
            }
        }
        return builder?.ToString() ?? string.Empty;
    }

    private static void AppendLinks(ContainerInline parent, ref StringBuilder? builder)
    {
        foreach (var inline in parent)
        {
            if (inline is LinkInline link)
            {
                builder ??= new StringBuilder();
                AppendPart(builder, link.Url);
                AppendPart(builder, link.Title);
            }
            if (inline is ContainerInline nested)
            {
                AppendLinks(nested, ref builder);
            }
        }
    }

    private static void AppendPart(StringBuilder builder, string? value)
    {
        if (value is null)
        {
            builder.Append('\0');
            return;
        }
        builder.Append(value.Length).Append(':').Append(value).Append('\n');
    }

    internal static int RetainedPrefix(IReadOnlyList<MarkdownRenderKey> previous, IReadOnlyList<MarkdownRenderKey> next)
    {
        int count = 0;
        while (count < previous.Count && count < next.Count && previous[count] == next[count]) count++;
        return count;
    }
}
