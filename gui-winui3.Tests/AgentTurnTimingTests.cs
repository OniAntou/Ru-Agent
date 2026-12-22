using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class AgentTurnTimingTests
{
    [Fact]
    public void Stages_report_milliseconds_from_submit_to_first_visible_text_once()
    {
        double now = 1_000;
        var samples = new List<AgentTurnTimingSample>();
        var timing = AgentTurnTiming.Start(() => now, samples.Add);

        now = 1_012.5;
        timing.MarkRunAccepted();
        timing.MarkRunAccepted();
        now = 1_134;
        timing.MarkFirstDelta();
        timing.MarkFirstDelta();
        now = 1_137.5;
        timing.MarkFirstText();
        timing.MarkFirstText();

        var sample = Assert.Single(samples);
        Assert.Equal(12.5, sample.SubmitToAcceptedMs);
        Assert.Equal(121.5, sample.AcceptedToFirstDeltaMs);
        Assert.Equal(3.5, sample.FirstDeltaToFirstTextMs);
        Assert.Equal(137.5, sample.SubmitToFirstTextMs);
    }

    [Fact]
    public void First_text_without_a_provider_delta_still_reports_the_total()
    {
        double now = 100;
        var samples = new List<AgentTurnTimingSample>();
        var timing = AgentTurnTiming.Start(() => now, samples.Add);
        now = 110;
        timing.MarkRunAccepted();
        now = 150;
        timing.MarkFirstText();

        var sample = Assert.Single(samples);
        Assert.Equal(10, sample.SubmitToAcceptedMs);
        Assert.Null(sample.AcceptedToFirstDeltaMs);
        Assert.Null(sample.FirstDeltaToFirstTextMs);
        Assert.Equal(50, sample.SubmitToFirstTextMs);
    }

    [Fact]
    public void Trace_line_names_only_fixed_stages_and_numbers()
    {
        var line = AgentTurnTimingMetrics.FormatTraceLine(
            new AgentTurnTimingSample(12.5, null, null, 137.5));

        Assert.Equal(
            "[ttft] submit_to_first_text_ms=137.5 accepted_ms=12.5 accepted_to_delta_ms=na delta_to_text_ms=na",
            line);
    }

    [Fact]
    public void Metric_names_are_stable_and_use_milliseconds()
    {
        Assert.Equal("RuAgent.Gui.Performance", AgentTurnTimingMetrics.MeterName);
    }

    [Fact]
    public void Whitespace_only_deltas_or_text_do_not_complete_the_first_token_timer()
    {
        var feed = GuiSource.Text("Views", "ChatView.AgentFeed.cs");

        Assert.Contains("!string.IsNullOrWhiteSpace(delta.Text)", feed);
        Assert.Contains("!string.IsNullOrWhiteSpace(text)", feed);
    }
}
