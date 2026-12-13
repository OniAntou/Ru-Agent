using System.Collections.ObjectModel;
using RuAgent.Client;
using RuAgent.Protocol.Harness;
using RuApp.Models;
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
        // A finished turn recaps its work, with no step count after it.
        Assert.Equal("Listed files", message.ProcessMeta);
        Assert.Equal("\uE8A5", message.ProcessGlyph);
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
        // The header turns red when a step failed even though the turn answered; the
        // tail names the count so the red has a reason the reader can see.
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
        Assert.True(message.ProcessIsFailed);
        Assert.EndsWith(" · 1 failed", message.ProcessMeta, StringComparison.Ordinal);
    }

    private static AgentActivityItem Activity(
        string id = "activity", AgentActivityState state = AgentActivityState.Completed) => new(new(
        id, AgentActivityKind.Explore, state,
        null, null, null, null, null, null, null, null,
        state == AgentActivityState.Failed ? "failed" : "succeeded", null, null, null));
}
