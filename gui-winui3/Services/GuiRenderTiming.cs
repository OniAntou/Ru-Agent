using System.Diagnostics.Metrics;

namespace RuApp.Services;

/// <summary>
/// Content-free UI-thread timings for the Markdown render path and chat resize
/// handlers, in milliseconds. The histograms carry no tags, text or identifiers;
/// a meter or listener failure must never change what the chat shows.
/// </summary>
internal static class GuiRenderTiming
{
    private static readonly Meter Meter = AgentTurnTimingMetrics.PerformanceMeter;
    private static readonly Histogram<double> MarkdownParse = Meter.CreateHistogram<double>(
        "ru.gui.markdown.parse", "ms", "Markdown source parsing and block render keys for one render.");
    private static readonly Histogram<double> MarkdownBuild = Meter.CreateHistogram<double>(
        "ru.gui.markdown.build", "ms", "Applying a rendered Markdown plan to the visible text tree on the UI thread.");
    private static readonly Histogram<double> MarkdownDecorations = Meter.CreateHistogram<double>(
        "ru.gui.markdown.decorations", "ms", "Redrawing inline-code chips and quote bars after a layout pass.");
    private static readonly Histogram<double> RootResize = Meter.CreateHistogram<double>(
        "ru.gui.chat.root_resize", "ms", "One root/window size change through the chat input-width and composer-placement handler.");
    private static readonly Histogram<double> WidthPreview = Meter.CreateHistogram<double>(
        "ru.gui.chat.width_preview", "ms", "One conversation-width drag preview over on-screen rows, composer and rail.");

    internal static void RecordMarkdownParse(TimeSpan elapsed) => Record(MarkdownParse, elapsed);

    internal static void RecordMarkdownBuild(TimeSpan elapsed) => Record(MarkdownBuild, elapsed);

    internal static void RecordMarkdownDecorations(TimeSpan elapsed) => Record(MarkdownDecorations, elapsed);

    internal static void RecordRootResize(TimeSpan elapsed) => Record(RootResize, elapsed);

    internal static void RecordWidthPreview(TimeSpan elapsed) => Record(WidthPreview, elapsed);

    private static void Record(Histogram<double> histogram, TimeSpan elapsed)
    {
        try
        {
            histogram.Record(elapsed.TotalMilliseconds);
        }
        catch
        {
            // Observability is best effort and must never fail a render or resize.
        }
    }
}
