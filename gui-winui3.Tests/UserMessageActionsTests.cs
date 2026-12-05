using System;
using System.Linq;
using RuApp.Models;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

/// <summary>The sent time and Copy button under a user's bubble.</summary>
public sealed class UserMessageActionsTests
{
    [Theory]
    [InlineData("2026-12-05T14:32:00", "14:32")]
    [InlineData("2026-12-03T08:27:00", "03/12 08:27")]
    [InlineData("2025-12-05T14:32:00", "05/12/2025 14:32")]
    public void The_sent_time_carries_the_date_only_when_it_is_not_today(string sent, string expected) =>
        Assert.Equal(expected, ChatMessageItem.FormatSentTime(
            DateTime.Parse(sent, System.Globalization.CultureInfo.InvariantCulture),
            new DateTime(2026, 12, 5, 20, 0, 0)));

    [Fact]
    public void A_restored_message_takes_its_runs_start_and_otherwise_claims_no_time()
    {
        var started = new DateTimeOffset(2026, 12, 3, 8, 27, 0, TimeSpan.Zero);
        var messages = SessionTranscriptBuilder.Build(
            new[]
            {
                new SessionHistoryEntry("user", "timed", "run_1"),
                new SessionHistoryEntry("user", "legacy", null),
            },
            new[]
            {
                new SessionRunReplay("run_1", Array.Empty<AgentActivityItem>(),
                    Array.Empty<ApiService.RunTranscriptEntry>(), StartedAt: started),
            });

        var timed = messages.Single(message => message.Content == "timed");
        Assert.True(timed.HasSentTime);
        Assert.Equal(started.LocalDateTime, timed.Timestamp);

        var legacy = messages.Single(message => message.Content == "legacy");
        Assert.False(legacy.HasSentTime);
        Assert.Equal(string.Empty, legacy.SentTimeLabel);
    }

    [Fact]
    public void The_actions_are_faded_not_collapsed_so_hover_moves_nothing()
    {
        var actions = GuiSource.Require(GuiSource.Xml("Views", "ChatView.xaml"), "UserMessageActions");

        Assert.Equal("0", GuiSource.AttributeValue(actions, "Opacity"));
        Assert.Equal("24", GuiSource.AttributeValue(actions, "Height"));
        Assert.Null(GuiSource.AttributeValue(actions, "Visibility"));
    }
}
