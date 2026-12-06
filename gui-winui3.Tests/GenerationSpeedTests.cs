using RuApp.Models;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

/// <summary>
/// The tokens-per-second figure a run shows: measured by the backend per request, summed
/// over the requests that were timed, and never guessed for the ones that were not.
/// </summary>
public sealed class GenerationSpeedTests
{
    private static AgentModelUsage Report(int output, int? generationMs) =>
        new(10, output, output + 10, null, null) { GenerationMs = generationMs };

    [Fact]
    public void Parse_reads_the_backends_generation_time()
    {
        var usage = AgentModelUsage.Parse("""{"input_tokens":10,"output_tokens":120,"generation_ms":2000}""");

        Assert.Equal(2000, usage!.GenerationMs);
        Assert.Equal(60, usage.TokensPerSecond);
        Assert.Null(AgentModelUsage.Parse("""{"input_tokens":10,"output_tokens":120}""")!.GenerationMs);
    }

    [Fact]
    public void An_untimed_report_has_no_speed()
    {
        Assert.Null(Report(100, null).TokensPerSecond);
    }

    [Theory]
    [InlineData(100, 299)]
    [InlineData(4, 5000)]
    public void A_burst_or_a_handful_of_tokens_is_not_a_speed(int output, int milliseconds)
    {
        Assert.Null(Report(output, milliseconds).TokensPerSecond);
    }

    [Fact]
    public void A_run_divides_the_timed_tokens_by_the_timed_time_and_skips_untimed_steps()
    {
        // 100 tokens in 2 s and 300 in 3 s are 80 tok/s; the 1,000 untimed tokens must not count.
        var run = RunUsageAccumulator.Sum([Report(100, 2000), Report(1000, null), Report(300, 3000)]);

        Assert.Equal(5000, run!.GenerationMs);
        Assert.Equal(400, run.TimedOutputTokens);
        Assert.Equal(1400, run.OutputTokens);
        Assert.Equal(80, run.TokensPerSecond);
    }

    [Fact]
    public void A_run_with_no_timed_step_has_no_speed()
    {
        var run = RunUsageAccumulator.Sum([Report(100, null), Report(300, null)]);

        Assert.Null(run!.GenerationMs);
        Assert.Null(run.TokensPerSecond);
    }

    [Theory]
    [InlineData(4.26, "4.3 tok/s")]
    [InlineData(61.6, "62 tok/s")]
    public void Speed_reads_with_one_decimal_only_under_ten(double rate, string expected)
    {
        Assert.Equal(expected, AgentModelUsage.FormatSpeed(rate));
    }

    [Fact]
    public void A_reply_shows_its_speed_only_once_the_backend_timed_it()
    {
        var message = new ChatMessageItem { Role = "assistant" };
        Assert.False(message.HasSpeed);
        Assert.Equal(string.Empty, message.SpeedLabel);

        message.Usage = Report(120, 2000);
        Assert.True(message.HasSpeed);
        Assert.Equal("60 tok/s", message.SpeedLabel);

        message.Usage = Report(120, null);
        Assert.False(message.HasSpeed);
    }

    [Fact]
    public void A_reply_shows_its_duration_and_row_only_once_settled_with_text()
    {
        var message = new ChatMessageItem
        {
            Role = "assistant",
            Content = "Done.",
            Timestamp = new DateTime(2026, 1, 1, 10, 0, 0),
            IsStreaming = true,
        };
        Assert.False(message.ShowReplyMeta);
        Assert.Equal(string.Empty, message.DurationLabel);

        message.SettleAt(new DateTime(2026, 1, 1, 10, 1, 12));
        Assert.True(message.ShowReplyMeta);
        Assert.Equal("1m 12s", message.DurationLabel);

        message.IsError = true;
        Assert.False(message.ShowReplyMeta);
        message.IsError = false;
        message.Content = " ";
        Assert.False(message.ShowReplyMeta);
    }

    [Fact]
    public void The_speed_row_is_faded_not_collapsed_and_follows_the_pointer()
    {
        var markup = GuiSource.Xml("Views", "ChatView.xaml");
        var speed = GuiSource.Require(markup, "AssistantMessageSpeed");
        Assert.Equal("0", GuiSource.AttributeValue(speed, "Opacity"));
        Assert.Equal("24", GuiSource.AttributeValue(speed, "Height"));
        Assert.Contains("ShowReplyMeta", GuiSource.AttributeValue(speed, "Visibility"));

        var copy = speed.Descendants().Single(node => node.Name.LocalName == "Button");
        Assert.Equal("OnCopyUserMessageClick", GuiSource.AttributeValue(copy, "Click"));
        Assert.Equal("Copy message", GuiSource.AttributeValue(copy, "AutomationProperties.Name"));
        Assert.Null(GuiSource.AttributeValue(copy, "ToolTipService.ToolTip"));
        var labels = speed.Elements().Where(node => node.Name.LocalName == "TextBlock").ToArray();
        Assert.Contains("DurationLabel", GuiSource.AttributeValue(labels[0], "Text"));
        Assert.Contains("SpeedLabel", GuiSource.AttributeValue(labels[1], "Text"));
        Assert.Contains("HasSpeed", GuiSource.AttributeValue(labels[1], "Visibility"));

        var column = speed.Parent!;
        Assert.Equal("OnAssistantMessagePointerEntered", GuiSource.AttributeValue(column, "PointerEntered"));
        Assert.Equal("OnAssistantMessagePointerExited", GuiSource.AttributeValue(column, "PointerExited"));
        Assert.Equal("Transparent", GuiSource.AttributeValue(column, "Background"));
    }

    [Fact]
    public void The_runs_table_has_a_speed_column_between_tokens_and_hit()
    {
        var xaml = GuiSource.Text("Controls", "SessionUsagePanel.xaml");
        Assert.Contains("ColumnDefinitions=\"44,*,64,64,56,56\"", xaml);
        Assert.Contains("Grid.Column=\"3\" Text=\"Speed\"", xaml);
        Assert.Contains("Grid.Column=\"5\" Text=\"Cost\"", xaml);
        var row = GuiSource.Text("Controls", "SessionUsagePanel.xaml.cs");
        Assert.Contains("new[] { 44d, double.NaN, 64d, 64d, 56d, 56d }", row);
    }
}
