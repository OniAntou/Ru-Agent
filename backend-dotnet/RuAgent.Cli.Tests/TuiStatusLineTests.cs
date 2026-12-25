using RuAgent.Cli.Tui;
using Xunit;

namespace RuAgent.Cli.Tests;

public sealed class TuiStatusLineTests
{
    private static TuiStatusLine Create()
    {
        TuiPalette.Level = TuiColorLevel.None;
        return new TuiStatusLine(new TuiSurface(new StringWriter()));
    }

    [Fact]
    public void SetTokensKeepsTheAccumulatedToolCount()
    {
        // Usage frames arrive between tool calls; they used to reset the live row's
        // tool counter to zero via SetCounters(tokens, 0).
        var status = Create();
        status.SetState(TuiRunState.Tool);
        status.AddTool();

        status.SetTokens(1234);

        var row = status.Compose(120);
        Assert.Contains("1 tool", row, StringComparison.Ordinal);
        Assert.Contains(TuiStatusLine.FormatTokens(1234), row, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(20)]
    [InlineData(40)]
    [InlineData(60)]
    [InlineData(80)]
    [InlineData(200)]
    public void Compose_AlwaysFillsExactlyTheViewportWidth(int width)
    {
        var status = Create();
        status.SetState(TuiRunState.Tool);
        status.SetActivity("Edit src/app.cs:12-40");
        status.SetElapsed(1.1);
        status.SetCounters(12400, 4);

        Assert.Equal(width, TuiText.VisibleWidth(status.Compose(width)));
    }

    [Fact]
    public void Reset_clears_counters_from_the_previous_run()
    {
        var status = Create();
        status.SetCounters(12_400, 3);
        status.Reset();

        var row = TuiText.Strip(status.Compose(80));

        Assert.DoesNotContain("12.4K", row);
        Assert.DoesNotContain("3 tools", row);
    }

    [Fact]
    public void Thinking_row_uses_brand_frame_and_line_elapsed()
    {
        TuiPalette.Level = TuiColorLevel.TrueColor;
        try
        {
            var status = new TuiStatusLine(new TuiSurface(new StringWriter()));
                status.SetState(TuiRunState.Thinking);
            status.SetElapsed(1.5);
            var row = status.Compose(80);
            Assert.Equal(80, TuiText.VisibleWidth(row));
            Assert.Contains(TuiPalette.Code(TuiToken.Brand), row);
        }
        finally
        {
            TuiPalette.ResetLevel();
        }
    }

    [Fact]
    public void Waiting_trust_row_does_not_spin_or_count_up()
    {
        var status = Create();
        status.SetState(TuiRunState.WaitingTrust);
        status.SetDetail(@"C:\untrusted\workspace");
        // A run waiting on trust has executed nothing, so a spinner frame and a running
        // elapsed clock read as a slow model. That mislabelling is what this row replaces.
        status.SetElapsed(937.4);

        var row = TuiText.Strip(status.Compose(80));

        Assert.Contains("workspace needs trust", row);
        Assert.Contains(@"C:\untrusted\workspace", row);
        Assert.DoesNotContain("937.4s", row);
        Assert.DoesNotContain("Thinking", row);
        Assert.DoesNotContain("⠋", row);
        Assert.Equal(80, TuiText.VisibleWidth(status.Compose(80)));
    }

    [Fact]
    public void Paused_row_does_not_spin_or_count_up()
    {
        var status = Create();
        status.SetState(TuiRunState.Paused);
        status.SetDetail("model_step_budget_exhausted · Continue");
        // A parked run is waiting on the operator, not on the model: a spinner frame and
        // a running clock would read as work in flight.
        status.SetElapsed(937.4);

        var row = TuiText.Strip(status.Compose(80));

        Assert.Contains("run paused", row);
        Assert.Contains("model_step_budget_exhausted", row);
        Assert.Contains("Continue", row);
        Assert.DoesNotContain("937.4s", row);
        Assert.DoesNotContain("Thinking", row);
        Assert.DoesNotContain("⠋", row);
        Assert.Equal(80, TuiText.VisibleWidth(status.Compose(80)));
    }

    [Fact]
    public void Compose_ThinkingShowsSpinnerAndCounters()
    {
        var status = Create();
        status.SetState(TuiRunState.Thinking);
        status.SetElapsed(2.1);
        status.SetCounters(12400, 4);

        var text = status.Compose(80);

        Assert.Contains("Thinking", text, StringComparison.Ordinal);
        Assert.Contains("2.1s", text, StringComparison.Ordinal);
        Assert.DoesNotContain("turn", text, StringComparison.Ordinal);
        Assert.Contains("⇣12.4K", text, StringComparison.Ordinal);
        Assert.Contains("4 tools", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Presentation_KeepsOnlyElapsedAndDropsTheToolCounter()
    {
        var status = Create();
        status.SetState(TuiRunState.Tool);
        status.SetActivity("reading", "app.cs");
        status.SetElapsed(12.4);
        status.SetCounters(12_400, 3);

        var phase = status.Presentation(120);

        Assert.Equal("12.4s", phase.Metrics);
        Assert.DoesNotContain("3 tools", string.Join(string.Empty,
            phase.Fit(120).Select(span => span.Text)), StringComparison.Ordinal);
    }

    [Fact]
    public void Compose_ToolStateShowsTheActivityLabel()
    {
        var status = Create();
        status.SetState(TuiRunState.Tool);
        status.SetActivity("Edit src/app.cs:12-40");
        status.SetElapsed(1.1);

        var text = status.Compose(80);

        Assert.Contains("Edit src/app.cs:12-40", text, StringComparison.Ordinal);
        Assert.Contains("1.1s", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Compose_FallsBackToAGenericLabelWithoutActivity()
    {
        var status = Create();
        status.SetState(TuiRunState.Tool);

        Assert.Contains("Running tool", status.Compose(80), StringComparison.Ordinal);
    }

    [Fact]
    public void Compose_DropsCountersOnNarrowTerminals()
    {
        var status = Create();
        status.SetState(TuiRunState.Thinking);
        status.SetElapsed(1.0);
        status.SetCounters(12400, 4);

        var narrow = status.Compose(40);

        Assert.Contains("Thinking", narrow, StringComparison.Ordinal);
        Assert.DoesNotContain("⇣", narrow, StringComparison.Ordinal);
    }

    [Fact]
    public void Compose_IdleShowsTheLastRunSummary()
    {
        var status = Create();
        status.SetElapsed(18.4);
        status.SetDetail("3 files changed");
        status.SetCounters(12400, 4);

        var text = status.Compose(80);

        Assert.Contains("✓ idle", text, StringComparison.Ordinal);
        Assert.Contains("18.4s", text, StringComparison.Ordinal);
        Assert.Contains("3 files changed", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Compose_IdleWithoutCountersHintsHelp()
    {
        var status = Create();

        Assert.Contains("/help", status.Compose(80), StringComparison.Ordinal);
    }

    [Fact]
    public void Compose_WaitingApprovalAndFailureUseTheirOwnGlyphs()
    {
        var status = Create();
        status.SetState(TuiRunState.WaitingApproval);
        Assert.Contains("▲ approval needed", status.Compose(80), StringComparison.Ordinal);

        status.SetState(TuiRunState.Failed);
        Assert.Contains("✗ last run failed", status.Compose(80), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0.4, "0.4s")]
    [InlineData(18.44, "18.4s")]
    [InlineData(62, "1m02s")]
    [InlineData(125.6, "2m05s")]
    [InlineData(3599, "59m59s")]
    [InlineData(3600, "1h 00m")]
    [InlineData(6641, "1h 50m")]
    public void FormatElapsed_UsesSecondsThenMinutes(double seconds, string expected)
    {
        Assert.Equal(expected, TuiStatusLine.FormatElapsed(seconds));
    }

    [Theory]
    [InlineData(0, "0")]
    [InlineData(999, "999")]
    [InlineData(12400, "12.4K")]
    [InlineData(1000, "1K")]
    public void FormatTokens_CompactsThousands(long tokens, string expected)
    {
        Assert.Equal(expected, TuiStatusLine.FormatTokens(tokens));
    }

}
