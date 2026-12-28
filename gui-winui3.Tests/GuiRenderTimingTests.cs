using System.Diagnostics.Metrics;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class GuiRenderTimingTests
{
    [Fact]
    public void Ui_render_and_resize_timings_publish_untagged_milliseconds_on_the_gui_meter()
    {
        var measurements = new List<(string Name, double Value, int TagCount)>();
        using var listener = new MeterListener
        {
            InstrumentPublished = (instrument, target) =>
            {
                if (instrument.Meter.Name == AgentTurnTimingMetrics.MeterName)
                {
                    target.EnableMeasurementEvents(instrument);
                }
            },
        };
        listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) =>
        {
            lock (measurements)
            {
                measurements.Add((instrument.Name, value, tags.Length));
            }
        });
        listener.Start();

        GuiRenderTiming.RecordMarkdownParse(TimeSpan.FromMilliseconds(12.5));
        GuiRenderTiming.RecordMarkdownBuild(TimeSpan.FromMilliseconds(3.25));
        GuiRenderTiming.RecordMarkdownDecorations(TimeSpan.FromMilliseconds(1.5));
        GuiRenderTiming.RecordRootResize(TimeSpan.FromMilliseconds(7));
        GuiRenderTiming.RecordWidthPreview(TimeSpan.FromMilliseconds(2));

        AssertSample(measurements, "ru.gui.markdown.parse", 12.5);
        AssertSample(measurements, "ru.gui.markdown.build", 3.25);
        AssertSample(measurements, "ru.gui.markdown.decorations", 1.5);
        AssertSample(measurements, "ru.gui.chat.root_resize", 7);
        AssertSample(measurements, "ru.gui.chat.width_preview", 2);
    }

    [Fact]
    public void Render_and_resize_paths_record_their_own_ui_thread_work()
    {
        string rendering = GuiSource.Text("Controls", "MarkdownBlock.Rendering.cs");
        Assert.Contains("GuiRenderTiming.RecordMarkdownParse", rendering, StringComparison.Ordinal);
        Assert.Contains("GuiRenderTiming.RecordMarkdownBuild", rendering, StringComparison.Ordinal);
        Assert.Contains("GuiRenderTiming.RecordMarkdownDecorations",
            GuiSource.Text("Controls", "MarkdownBlock.QuoteBars.cs"), StringComparison.Ordinal);

        string chat = GuiSource.ViewText("ChatView");
        Assert.Contains("GuiRenderTiming.RecordRootResize", chat, StringComparison.Ordinal);
        Assert.Contains("GuiRenderTiming.RecordWidthPreview", chat, StringComparison.Ordinal);
    }

    private static void AssertSample(
        List<(string Name, double Value, int TagCount)> measurements, string name, double expected)
    {
        lock (measurements)
        {
            Assert.Contains(measurements, sample =>
                sample.Name == name
                && sample.TagCount == 0
                && Math.Abs(sample.Value - expected) < 0.0001);
        }
    }
}
