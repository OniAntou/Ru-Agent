using System.Linq;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class AgentSidePanelPolicyTests
{
    [Fact]
    public void Defaults_are_the_card_with_only_files_open()
    {
        var policy = new AgentSidePanelPolicy();

        Assert.Equal(AgentSidePanelMode.Card, policy.GetMode("s1"));
        Assert.Equal(new[] { SidePanelTabKind.Files }, policy.GetOpenTabs("s1"));
        Assert.Equal(SidePanelTabKind.Files, policy.GetActiveTab("s1"));
        Assert.False(policy.IsFullscreen("s1"));
    }

    [Fact]
    public void Expand_and_collapse_round_trip()
    {
        var policy = new AgentSidePanelPolicy();

        policy.ExpandToPanel("s1");
        Assert.Equal(AgentSidePanelMode.Panel, policy.GetMode("s1"));

        policy.CollapseToCard("s1");
        Assert.Equal(AgentSidePanelMode.Card, policy.GetMode("s1"));
    }

    [Fact]
    public void Toggle_hides_and_restores_the_previous_mode()
    {
        var policy = new AgentSidePanelPolicy();

        policy.ToggleVisibility("s1");
        Assert.Equal(AgentSidePanelMode.Hidden, policy.GetMode("s1"));
        policy.ToggleVisibility("s1");
        Assert.Equal(AgentSidePanelMode.Card, policy.GetMode("s1"));

        policy.ExpandToPanel("s1");
        policy.ToggleVisibility("s1");
        Assert.Equal(AgentSidePanelMode.Hidden, policy.GetMode("s1"));
        policy.ToggleVisibility("s1");
        Assert.Equal(AgentSidePanelMode.Panel, policy.GetMode("s1"));
    }

    [Fact]
    public void Hiding_from_fullscreen_restores_fullscreen()
    {
        var policy = new AgentSidePanelPolicy();
        policy.ExpandToPanel("s1");
        policy.ToggleFullscreen("s1");

        policy.ToggleVisibility("s1");
        policy.ToggleVisibility("s1");

        Assert.Equal(AgentSidePanelMode.Panel, policy.GetMode("s1"));
        Assert.True(policy.IsFullscreen("s1"));
    }

    [Fact]
    public void Closing_the_active_tab_selects_the_first_open_tab()
    {
        var policy = new AgentSidePanelPolicy();
        policy.OpenTab("s1", SidePanelTabKind.Changes);

        policy.CloseTab("s1", SidePanelTabKind.Changes);

        Assert.Equal(new[] { SidePanelTabKind.Files }, policy.GetOpenTabs("s1"));
        Assert.Equal(SidePanelTabKind.Files, policy.GetActiveTab("s1"));
    }

    [Fact]
    public void Closing_the_last_tab_collapses_to_the_card()
    {
        var policy = new AgentSidePanelPolicy();
        policy.ExpandToPanel("s1");
        policy.OpenTab("s1", SidePanelTabKind.Changes);
        policy.OpenTab("s1", SidePanelTabKind.Tasks);

        policy.CloseTab("s1", SidePanelTabKind.Files);
        policy.CloseTab("s1", SidePanelTabKind.Changes);
        policy.CloseTab("s1", SidePanelTabKind.Tasks);

        Assert.Empty(policy.GetOpenTabs("s1"));
        Assert.Equal(AgentSidePanelMode.Card, policy.GetMode("s1"));
    }

    [Fact]
    public void Expanding_with_no_open_tabs_seeds_files()
    {
        var policy = new AgentSidePanelPolicy();
        policy.CloseTab("s1", SidePanelTabKind.Changes);
        policy.CloseTab("s1", SidePanelTabKind.Tasks);
        policy.CloseTab("s1", SidePanelTabKind.Files);

        policy.ExpandToPanel("s1");

        Assert.Equal(new[] { SidePanelTabKind.Files }, policy.GetOpenTabs("s1"));
        Assert.Equal(SidePanelTabKind.Files, policy.GetActiveTab("s1"));
    }

    [Fact]
    public void Opening_a_closed_tab_adds_and_activates_it()
    {
        var policy = new AgentSidePanelPolicy();
        policy.CloseTab("s1", SidePanelTabKind.Tasks);

        policy.OpenTab("s1", SidePanelTabKind.Tasks);

        Assert.Contains(SidePanelTabKind.Tasks, policy.GetOpenTabs("s1"));
        Assert.Equal(SidePanelTabKind.Tasks, policy.GetActiveTab("s1"));
    }

    [Fact]
    public void Closing_resets_fullscreen()
    {
        var policy = new AgentSidePanelPolicy();
        policy.ExpandToPanel("s1");
        policy.ToggleFullscreen("s1");

        policy.CollapseToCard("s1");

        Assert.False(policy.IsFullscreen("s1"));
    }

    [Fact]
    public void Width_clamp_handles_bounds_and_non_finite_values()
    {
        Assert.Equal(280, AgentSidePanelPolicy.ClampWidth(10));
        Assert.Equal(AgentSidePanelPolicy.MaximumWidth, AgentSidePanelPolicy.ClampWidth(99_999));
        Assert.Equal(420, AgentSidePanelPolicy.ClampWidth(420));
        Assert.Equal(560, AgentSidePanelPolicy.ClampWidth(9_999, 560));
        Assert.Equal(280, AgentSidePanelPolicy.ClampWidth(400, 100));
        Assert.Equal(AgentSidePanelPolicy.DefaultWidth, AgentSidePanelPolicy.ClampWidth(double.NaN));
        Assert.Equal(AgentSidePanelPolicy.DefaultWidth, AgentSidePanelPolicy.ClampWidth(double.PositiveInfinity));
    }

    [Fact]
    public void Maximum_width_follows_the_window_and_keeps_room_for_the_chat()
    {
        // A wide window lets the panel grow until the chat keeps its minimum.
        Assert.Equal(1920 - AgentSidePanelPolicy.MinimumChatWidth, AgentSidePanelPolicy.MaximumWidthFor(1920));
        // No window allows less than the old fixed ceiling.
        Assert.Equal(AgentSidePanelPolicy.BaseMaximumWidth, AgentSidePanelPolicy.MaximumWidthFor(1120));
        Assert.Equal(AgentSidePanelPolicy.BaseMaximumWidth, AgentSidePanelPolicy.MaximumWidthFor(0));
        Assert.Equal(AgentSidePanelPolicy.BaseMaximumWidth, AgentSidePanelPolicy.MaximumWidthFor(double.NaN));
        Assert.Equal(AgentSidePanelPolicy.MaximumWidth, AgentSidePanelPolicy.MaximumWidthFor(100_000));
    }

    [Fact]
    public void Retention_evicts_the_least_recently_touched_session()
    {
        var policy = new AgentSidePanelPolicy();
        for (var index = 0; index < AgentSidePanelPolicy.MaxRetainedSessions; index++)
        {
            policy.ExpandToPanel($"s{index}");
        }

        policy.ExpandToPanel("overflow");

        Assert.Equal(AgentSidePanelMode.Card, policy.GetMode("s0"));
        Assert.Equal(AgentSidePanelMode.Panel, policy.GetMode("s1"));
        Assert.Equal(AgentSidePanelMode.Panel, policy.GetMode("overflow"));
    }

    [Fact]
    public void Blank_session_ids_are_ignored()
    {
        var policy = new AgentSidePanelPolicy();

        policy.ExpandToPanel(null);
        policy.ExpandToPanel("  ");

        Assert.Equal(AgentSidePanelMode.Card, policy.GetMode(null));
        Assert.Equal(AgentSidePanelMode.Card, policy.GetMode("  "));
    }

    [Fact]
    public void Closing_the_sole_files_tab_collapses_the_panel()
    {
        var policy = new AgentSidePanelPolicy();

        policy.CloseTab("s1", SidePanelTabKind.Files);

        Assert.Empty(policy.GetOpenTabs("s1"));
        Assert.Equal(AgentSidePanelMode.Card, policy.GetMode("s1"));
    }

    [Fact]
    public void Moving_a_tab_reorders_the_open_list()
    {
        var policy = new AgentSidePanelPolicy();
        policy.OpenTab("s1", SidePanelTabKind.Changes);
        policy.OpenTab("s1", SidePanelTabKind.Tasks);

        policy.MoveTab("s1", SidePanelTabKind.Files, 2);

        Assert.Equal(
            new[] { SidePanelTabKind.Changes, SidePanelTabKind.Tasks, SidePanelTabKind.Files },
            policy.GetOpenTabs("s1"));
        Assert.Equal(SidePanelTabKind.Tasks, policy.GetActiveTab("s1"));

        policy.MoveTab("s1", SidePanelTabKind.Files, 99);

        Assert.Equal(
            new[] { SidePanelTabKind.Changes, SidePanelTabKind.Tasks, SidePanelTabKind.Files },
            policy.GetOpenTabs("s1"));
    }

    [Fact]
    public void The_terminal_tab_opens_and_closes_like_any_other()
    {
        var policy = new AgentSidePanelPolicy();

        policy.OpenTab("s1", SidePanelTabKind.Terminal);
        Assert.Equal(SidePanelTabKind.Terminal, policy.GetActiveTab("s1"));
        Assert.Contains(SidePanelTabKind.Terminal, policy.GetOpenTabs("s1"));

        policy.CloseTab("s1", SidePanelTabKind.Terminal);
        Assert.DoesNotContain(SidePanelTabKind.Terminal, policy.GetOpenTabs("s1"));
    }

    [Fact]
    public void Removing_a_session_drops_its_state()
    {
        var policy = new AgentSidePanelPolicy();
        policy.ExpandToPanel("s1");

        policy.Remove("s1");

        Assert.Equal(AgentSidePanelMode.Card, policy.GetMode("s1"));
    }
}
