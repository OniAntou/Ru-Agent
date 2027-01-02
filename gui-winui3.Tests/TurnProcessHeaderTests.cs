using System.Collections.ObjectModel;
using RuAgent.Client;
using RuAgent.Protocol.Harness;
using RuApp.Models;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class TurnProcessHeaderTests
{
    [Fact]
    public void Completed_turn_names_the_elapsed_time()
    {
        var message = new ChatMessageItem
        {
            Role = "assistant",
            Content = "done",
            Timestamp = DateTime.Now.AddSeconds(-61),
            IsStreaming = true,
            AgentActivities = new ObservableCollection<AgentActivityItem> { Activity() },
        };

        message.IsStreaming = false;

        Assert.True(message.ShowProcessHeader);
        Assert.StartsWith("Worked for 1m ", message.ProcessHeader);
        Assert.Contains("s", message.ProcessHeader);
        // A finished turn shows only "Worked for X" with no recap tail.
        Assert.Equal(string.Empty, message.ProcessMeta);
        Assert.Equal(RuApp.Controls.ActivityRowGlyphs.For(AgentActivityKind.Explore, null), message.ProcessGlyph);
        Assert.False(message.ProcessIsFailed);
    }

    [Fact]
    public void Failed_turn_keeps_the_duration_in_its_header()
    {
        var message = new ChatMessageItem
        {
            Role = "assistant",
            Content = "failed",
            Timestamp = DateTime.Now.AddSeconds(-5),
            IsStreaming = true,
            IsError = true,
            AgentActivities = new ObservableCollection<AgentActivityItem> { Activity() },
        };

        message.IsStreaming = false;

        Assert.StartsWith("Took 5s", message.ProcessHeader);
        Assert.Contains("failed", message.ProcessHeader);
    }

    [Fact]
    public void Compact_history_without_an_end_time_still_gets_a_header()
    {
        var message = new ChatMessageItem
        {
            Role = "assistant",
            Content = "old answer",
            CompactAgentActivity = true,
            AgentActivities = new ObservableCollection<AgentActivityItem> { Activity() },
        };

        Assert.True(message.ShowProcessHeader);
        Assert.Equal("Worked", message.ProcessHeader);
        Assert.Equal("1m 5s", ChatMessageItem.FormatDuration(TimeSpan.FromSeconds(65)));
        Assert.Equal("1h 2m", ChatMessageItem.FormatDuration(TimeSpan.FromMinutes(62)));
    }

    [Fact]
    public void Answered_turn_with_a_failed_step_says_how_many_failed()
    {
        // A failed tool row stays red on its own; the answered turn's summary line keeps
        // its normal tone and only names the count so the reader can find that row.
        var message = new ChatMessageItem
        {
            Role = "assistant",
            Content = "done anyway",
            Timestamp = DateTime.Now.AddSeconds(-5),
            IsStreaming = true,
            AgentActivities = new ObservableCollection<AgentActivityItem>
            {
                Activity(),
                Activity("failing", AgentActivityState.Failed),
            },
        };

        Assert.DoesNotContain("failed", message.ProcessMeta, StringComparison.Ordinal);

        message.IsStreaming = false;

        Assert.StartsWith("Worked for", message.ProcessHeader);
        Assert.False(message.IsError);
        Assert.True(message.ProcessIsFailed);
        Assert.Equal("1 failed", message.ProcessMeta);
    }

    [Fact]
    public void Only_a_failed_turn_tints_the_summary_line_while_a_failed_row_stays_danger()
    {
        var document = GuiSource.Xml("Views", "ChatView.xaml");
        var disclosure = document.Descendants()
            .Single(element => element.Name.LocalName == "TurnProcessDisclosure");

        // The shared recap line follows the turn's own error state, not any failed row.
        Assert.Equal("{x:Bind IsError, Mode=OneWay}", GuiSource.AttributeValue(disclosure, "HeaderIsFailed"));
        // The individual failed activity row still keeps its danger tone.
        Assert.Equal(ActivityRowTone.Danger, ActivityRowTone.BrushKeyFor(isFailed: true, isWaiting: false));
    }

    private static AgentActivityItem Activity(
        string id = "activity", AgentActivityState state = AgentActivityState.Completed) => new(new(
        id, AgentActivityKind.Explore, state,
        null, null, null, null, null, null, null, null,
        state == AgentActivityState.Failed ? "failed" : "succeeded", null, null, null));
}
