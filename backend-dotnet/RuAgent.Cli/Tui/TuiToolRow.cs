using System.Text.RegularExpressions;

namespace RuAgent.Cli.Tui;

internal sealed record TranscriptToolRow(ToolLineStatus Status, string Display, string? Target, string? Metrics,
    int Indent);

/// <summary>
/// The inline tool row: the tool display name, its target and right-aligned metrics, indented
/// as feed content rather than prose.
///
/// Append-only output leads with a state glyph that carries the outcome colour. The screen
/// draws no glyph: a success is quiet text with its added and removed line counts coloured,
/// and a failure paints the whole row red.
/// Pure string-in/line-out so snapshot tests can pin the output.
/// </summary>
public static class TuiToolRow
{
    /// <summary>Narrowest row this renderer produces; requested widths below this clamp up.</summary>
    public const int MinWidth = 14;

    /// <summary>Feed rows sit two cells inside the transcript's text column.</summary>
    public const int Indent = 2;

    /// <summary>
    /// One settled tool row: <c>{indent}{glyph} {Display} {target} {metrics}</c>, right-aligned
    /// to <paramref name="width"/> cells. Metrics are composed by the transcript.
    /// </summary>
    public static string Compose(
        ToolLineStatus status, string display, string? target, string? meta, int width, int indent = Indent) =>
        TuiText.Truncate(
            string.Concat(Layout(status, display, target, meta, width, indent)
                .Select(segment => TuiPalette.Paint(segment.Text, segment.Token))),
            Math.Max(MinWidth, width));

    public static TranscriptLine ComposePresentation(
        ToolLineStatus status, string display, string? target, string? meta, int width, int indent = Indent)
    {
        var tool = new TranscriptToolRow(status, display, target, meta, indent);
        return LayoutPresentation(tool, width) with { Tool = tool };
    }

    internal static TranscriptLine LayoutPresentation(TranscriptToolRow tool, int width)
    {
        var builder = new TranscriptRunBuilder();
        foreach (var segment in Layout(tool.Status, tool.Display, tool.Target, tool.Metrics, width,
            tool.Indent, screen: true))
        {
            builder.Append(segment.Text, segment.Token);
        }

        return builder.Line(TranscriptRole.Tool);
    }

    private static IReadOnlyList<(string Text, TuiToken Token)> Layout(
        ToolLineStatus status, string display, string? target, string? meta, int width, int indent,
        bool screen = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(display);
        var w = Math.Max(MinWidth, width);
        var indentWidth = Math.Clamp(indent, 0, Math.Max(0, w - 8));
        var usable = w - indentWidth;

        var statusToken = status switch
        {
            ToolLineStatus.Failed => TuiToken.Err,
            ToolLineStatus.Unknown => TuiToken.Meta,
            ToolLineStatus.Running => TuiToken.Brand,
            _ => TuiToken.Ok,
        };
        var glyph = status switch
        {
            ToolLineStatus.Failed => "✗",
            ToolLineStatus.Running => "◐",
            ToolLineStatus.Unknown => "·",
            _ => "✓",
        };

        var glyphWidth = screen ? 0 : 2;
        var failedRow = screen && status == ToolLineStatus.Failed;
        var label = DisplayLabel(display);
        // A failed row is already painted red across its width; repeating "failed" and its
        // exit code as a suffix added noise without changing what the reader decides.
        var metrics = status switch
        {
            ToolLineStatus.Failed => string.Empty,
            ToolLineStatus.Unknown => string.IsNullOrWhiteSpace(meta)
                ? "outcome unavailable"
                : "outcome unavailable · " + meta,
            _ => meta ?? string.Empty,
        };

        var contentWidth = Math.Max(1, usable - glyphWidth);
        label = TuiText.Truncate(label, contentWidth);
        var labelWidth = TuiText.VisibleWidth(label);
        var remaining = Math.Max(0, contentWidth - labelWidth);

        var targetText = string.IsNullOrWhiteSpace(target) ? null : ChatDisplayText.Sanitize(target, 512);
        var hasTarget = targetText is not null;
        var metricsWidth = TuiText.VisibleWidth(metrics);
        // The target outranks secondary metrics: drop the metrics before eating the target.
        if (metricsWidth > 0 && remaining < 2 + metricsWidth + (hasTarget ? 6 : 0))
        {
            metrics = string.Empty;
            metricsWidth = 0;
        }
        if (metricsWidth > 0)
        {
            remaining -= 2 + metricsWidth;
        }

        var segments = new List<(string Text, TuiToken Token)>(8);
        if (indentWidth > 0)
        {
            segments.Add((new string(' ', indentWidth), TuiToken.Line));
        }

        if (!screen)
        {
            segments.Add((glyph, statusToken));
            segments.Add((" ", TuiToken.Line));
        }

        segments.Add((label, failedRow ? TuiToken.Err : TuiToken.Meta));

        var targetRoom = remaining > 2 ? remaining - 2 : 0;
        if (hasTarget && targetRoom > 2)
        {
            var clipped = TuiText.MiddleTruncate(targetText!, targetRoom);
            if (clipped.Length > 0)
            {
                segments.Add(("  ", TuiToken.Line));
                segments.Add((clipped, failedRow ? TuiToken.Err : screen ? TuiToken.Soft : TuiToken.Ink));
            }
        }

        if (metricsWidth > 0 && metrics.Length > 0)
        {
            segments.Add(("  ", TuiToken.Line));
            if (status == ToolLineStatus.Failed) segments.Add((metrics, TuiToken.Err));
            else if (screen) AddScreenMetrics(segments, metrics);
            else segments.Add((metrics, TuiToken.Meta));
        }

        return segments;
    }

    // Split after fitting, so colouring the diff counts cannot change the row's width math.
    private static void AddScreenMetrics(List<(string Text, TuiToken Token)> segments, string metrics)
    {
        var diff = Regex.Match(metrics, @"(\+\d+) (\u2212\d+)");
        if (!diff.Success)
        {
            segments.Add((metrics, TuiToken.Meta));
            return;
        }

        if (diff.Index > 0) segments.Add((metrics[..diff.Index], TuiToken.Meta));
        segments.Add((diff.Groups[1].Value, TuiToken.Ok));
        segments.Add((" ", TuiToken.Meta));
        segments.Add((diff.Groups[2].Value, TuiToken.Err));
        if (diff.Index + diff.Length < metrics.Length) segments.Add((metrics[(diff.Index + diff.Length)..], TuiToken.Meta));
    }

    /// <summary>Icon for a provider tool display name (OpenCode's glyph vocabulary).</summary>
    public static string Icon(string display) => DisplayLabel(display) switch
    {
        "View" or "Read" or "Docs" => "→",
        "Explore" or "Search" or "Search files" or "List" or "Glob" => "✱",
        "Edit" or "Write" or "Delete" => "←",
        "Terminal" or "Run" => "$",
        "Fetch" => "%",
        _ => "⚙",
    };

    private static string DisplayLabel(string display) => display.Trim().ToLowerInvariant() switch
    {
        "read_file" or "read" or "view" => "Read",
        "edit_file" or "apply_patch" or "edit" => "Edit",
        "write_file" or "write" => "Write",
        "bash" or "terminal" => "Run",
        "web_fetch" or "fetch" => "Fetch",
        "web_search" or "web search" or "grep" or "search" => "Search",
        "list" => "List",
        "glob" => "Glob",
        "todo" or "plan" => "Plan",
        _ => ChatDisplayText.Sanitize(display, 64),
    };
}
