using System;
using System.Collections.Generic;
using RuApp.Models;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class SessionTimeFormatterTests
{
    private static readonly TimeSpan LocalOffset = DateTimeOffset.Now.Offset;
    private static readonly DateTimeOffset Noon = new(2026, 9, 17, 12, 0, 0, LocalOffset);

    [Theory]
    [InlineData(0, "just now")]
    [InlineData(30, "just now")]
    [InlineData(59, "just now")]
    [InlineData(60, "1m")]
    [InlineData(1800, "30m")]
    [InlineData(3599, "59m")]
    [InlineData(3600, "1h")]
    [InlineData(5400, "1h")]
    [InlineData(7200, "2h")]
    [InlineData(86399, "23h")]
    [InlineData(86400, "1d")]
    [InlineData(129600, "1d")]
    [InlineData(2592000, "30d")]
    [InlineData(31536000, "365d")]
    [InlineData(112752000, "1305d")]
    public void Relative_age_uses_compact_units_and_never_a_date(int secondsAgo, string expected)
    {
        var updatedAt = Noon.AddSeconds(-secondsAgo).ToString("O");
        Assert.Equal(expected, SessionTimeFormatter.Format(updatedAt, Noon));
    }

    [Fact]
    public void Age_is_measured_across_offsets_and_future_timestamps_clamp_to_just_now()
    {
        var updatedUtc = Noon.ToUniversalTime().AddHours(-2).ToString("O");
        Assert.Equal("2h", SessionTimeFormatter.Format(updatedUtc, Noon));
        var future = Noon.AddMinutes(5).ToString("O");
        Assert.Equal("just now", SessionTimeFormatter.Format(future, Noon));
    }

    [Theory]
    [InlineData("", "fallback")]
    [InlineData("not-a-date", "fallback")]
    public void Unparseable_input_returns_fallback(string updatedAt, string fallback)
    {
        Assert.Equal(fallback, SessionTimeFormatter.Format(updatedAt, Noon, fallback));
    }

    [Fact]
    public void Missing_timestamps_leave_the_clock_empty()
    {
        Assert.Equal(string.Empty, SessionTimeFormatter.Format("", Noon));
    }

    [Fact]
    public void The_clock_follows_the_last_session_update_not_agent_activity()
    {
        var row = new SessionInfo
        {
            UpdatedAt = new DateTimeOffset(2026, 9, 17, 11, 30, 0, LocalOffset).ToString("O"),
            LastAgentActivityAt = new DateTimeOffset(2026, 9, 17, 10, 0, 0, LocalOffset).ToString("O"),
        };

        Assert.Equal(row.UpdatedAt, row.DisplayTime);

        row.UpdatedAt = "";
        Assert.Equal(row.LastAgentActivityAt, row.DisplayTime);
    }

    [Fact]
    public void Relative_age_refreshes_in_place_only_when_the_label_changes()
    {
        var row = new SessionInfo
        {
            UpdatedAt = new DateTimeOffset(2026, 9, 17, 11, 30, 0, LocalOffset).ToString("O"),
        };
        var changed = new List<string?>();
        row.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        row.RefreshDisplayTimeText(Noon);
        Assert.Equal([nameof(SessionInfo.DisplayTimeText)], changed);

        // Still 30m twenty seconds later: no notification and no row rebuild.
        changed.Clear();
        row.RefreshDisplayTimeText(Noon.AddSeconds(20));
        Assert.Empty(changed);

        changed.Clear();
        row.RefreshDisplayTimeText(Noon.AddMinutes(1));
        Assert.Equal([nameof(SessionInfo.DisplayTimeText)], changed);

        changed.Clear();
        row.RefreshDisplayTimeText(Noon.AddMinutes(1).AddSeconds(10));
        Assert.Empty(changed);

        // 90 minutes old now crosses into the hour unit.
        changed.Clear();
        row.RefreshDisplayTimeText(Noon.AddHours(1));
        Assert.Equal([nameof(SessionInfo.DisplayTimeText)], changed);
    }

    [Fact]
    public void Updating_the_session_timestamp_notifies_the_relative_label()
    {
        var row = new SessionInfo
        {
            UpdatedAt = new DateTimeOffset(2026, 9, 17, 11, 30, 0, LocalOffset).ToString("O"),
        };
        row.RefreshDisplayTimeText(Noon);
        var changed = new List<string?>();
        row.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        row.UpdatedAt = new DateTimeOffset(2026, 9, 17, 11, 59, 30, LocalOffset).ToString("O");

        Assert.Contains(nameof(SessionInfo.DisplayTime), changed);
        Assert.Contains(nameof(SessionInfo.DisplayTimeText), changed);
        Assert.Equal("just now", SessionTimeFormatter.Format(row.DisplayTime, Noon));
    }

    [Fact]
    public void The_sessions_poll_refreshes_labels_in_place_without_rebuilding_rows()
    {
        var text = GuiSource.Require(GuiSource.Xml("MainWindow.xaml"), "SessionTimeText");
        Assert.Equal("{x:Bind DisplayTimeText, Mode=OneWay}", GuiSource.AttributeValue(text, "Text"));

        var init = GuiSource.MethodBody(GuiSource.ViewText("MainWindow"), "InitializeAppAsync");
        Assert.Contains("Sidebar.RefreshDisplayTimes()", init, StringComparison.Ordinal);
        Assert.Contains("Sidebar.RefreshAsync()", init, StringComparison.Ordinal);

        var viewModel = GuiSource.Text("ViewModels", "SessionSidebarViewModel.cs");
        var refresh = GuiSource.MethodBody(viewModel, "RefreshDisplayTimes");
        Assert.Contains("foreach (var session in Sessions)", refresh, StringComparison.Ordinal);
        Assert.Contains("RefreshDisplayTimeText", refresh, StringComparison.Ordinal);
        Assert.DoesNotContain("Render()", refresh, StringComparison.Ordinal);
    }
}
