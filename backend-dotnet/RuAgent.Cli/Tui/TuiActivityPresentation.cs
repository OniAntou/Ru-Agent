namespace RuAgent.Cli.Tui;

public sealed record TuiActivitySpan(string Text, TuiToken Tone);

/// <summary>
/// Semantic parts of the transcript's live row. The spinner hangs in the two cells of feed
/// indent, followed by the muted action, the brightest target and inline metrics; the row
/// that settles replaces it with the same left-to-right flow.
/// </summary>
public sealed record TuiActivityPresentation(
    string Glyph, string Action, string? Target, string Metrics, TuiToken Tone)
{
    public IReadOnlyList<TuiActivitySpan> Fit(int width)
    {
        if (width <= 0) return [];
        var glyph = ChatDisplayText.Sanitize(Glyph, 8);
        var action = ChatDisplayText.Sanitize(Action, 128);
        var target = ChatDisplayText.Sanitize(Target ?? string.Empty, 512);
        var metrics = ChatDisplayText.Sanitize(Metrics, 128);

        var w = Math.Max(1, width);
        var head = TuiText.Truncate(glyph + " " + action, w);
        var spans = new List<TuiActivitySpan>(8);
        if (head.StartsWith(glyph, StringComparison.Ordinal))
        {
            spans.Add(new(glyph, Tone));
            if (head.Length > glyph.Length)
            {
                spans.Add(new(head[glyph.Length..], TuiToken.Meta));
            }
        }
        else
        {
            spans.Add(new(head, Tone));
        }

        var remaining = Math.Max(0, w - TuiText.VisibleWidth(head));
        var hasTarget = target.Length > 0;
        var metricsWidth = TuiText.VisibleWidth(metrics);
        if (metricsWidth > 0 && remaining < 2 + metricsWidth + (hasTarget ? 6 : 0))
        {
            metrics = string.Empty;
            metricsWidth = 0;
        }
        if (metricsWidth > 0)
        {
            remaining -= 2 + metricsWidth;
        }

        var targetRoom = remaining > 2 ? remaining - 2 : 0;
        if (hasTarget && targetRoom > 2)
        {
            var clipped = TuiText.MiddleTruncate(target, targetRoom);
            if (clipped.Length > 0)
            {
                spans.Add(new("  " + clipped, TuiToken.Ink));
            }
        }

        if (metricsWidth > 0 && metrics.Length > 0)
        {
            spans.Add(new("  " + metrics, TuiToken.Meta));
        }

        return spans;
    }
}
