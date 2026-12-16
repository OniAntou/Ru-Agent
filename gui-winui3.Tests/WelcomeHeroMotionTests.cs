using System;
using Xunit;

namespace RuApp.Tests;

/// <summary>
/// The empty-state hero's content and motion contract: the workspace readout,
/// the greeting, and bounded reduced-motion-aware transitions.
/// </summary>
public sealed class WelcomeHeroMotionTests
{
    [Fact]
    public void The_welcome_hero_keeps_the_title_and_a_setup_link_only_when_needed()
    {
        // The subtitle and the three starter chips were removed by owner
        // direction: the empty state keeps the greeting. The one later addition
        // (owner direction, 2026-10-22) is the provider-setup link, shown only
        // before any model is chosen. The workspace readout moved into the
        // composer's folder chip, which is also where the folder is picked.
        var document = GuiSource.Xml("Views", "ChatView.xaml");
        foreach (var name in new[]
        {
            "WelcomeHeroPanel", "WelcomeTitleText", "WelcomeSetupRow", "WorkspaceChipButton",
        })
        {
            GuiSource.Require(document, name);
        }

        Assert.DoesNotContain("WelcomeWorkspaceRow", GuiSource.NamedElements(document).Keys);

        Assert.Equal(
            "{x:Bind ModelSelection.NeedsProviderSetup, Mode=OneWay}",
            GuiSource.AttributeValue(GuiSource.Require(document, "WelcomeSetupRow"), "Visibility"));
        Assert.Contains(
            "ProviderSettingsRequested",
            GuiSource.MethodBody(GuiSource.ViewText("ChatView"), "OnWelcomeSetupClick"),
            StringComparison.Ordinal);

        var named = GuiSource.NamedElements(document);
        Assert.DoesNotContain("WelcomeSubtitleText", named.Keys);
        Assert.DoesNotContain("SuggestionPanel", named.Keys);
        Assert.DoesNotContain("OnSuggestionClick", GuiSource.ViewText("ChatView"), StringComparison.Ordinal);
    }

    [Fact]
    public void An_empty_chat_centers_the_composer_with_the_workspace_chip_above_it()
    {
        var document = GuiSource.Xml("Views", "ChatView.xaml");
        var chip = GuiSource.Require(document, "WorkspaceChipButton");
        var composer = GuiSource.Require(document, "InputBorder");
        Assert.True(chip.IsBefore(composer));
        Assert.Equal("Center", GuiSource.AttributeValue(GuiSource.Require(document, "WelcomeTitleText"), "TextAlignment"));

        var code = GuiSource.ViewText("ChatView");
        Assert.Contains(
            "SetComposerCentered(showHero)",
            GuiSource.MethodBody(code, "UpdateWelcomeHero"),
            StringComparison.Ordinal);
        Assert.Contains(
            "UiTiming.AnimationsEnabled",
            GuiSource.MethodBody(code, "SetComposerCentered"),
            StringComparison.Ordinal);
        // A minimum, so a long draft or a prompt card grows the row instead of clipping.
        Assert.Contains(
            "RowDefinitions[2].MinHeight",
            GuiSource.MethodBody(code, "ApplyComposerPlacement"),
            StringComparison.Ordinal);
    }

    [Fact]
    public void The_hero_motion_is_bounded_and_reduced_motion_aware()
    {
        var code = GuiSource.ViewText("ChatView");
        string hero = GuiSource.MethodBody(code, "UpdateWelcomeHero");
        Assert.Contains("UiTiming.AnimationsEnabled", hero, StringComparison.Ordinal);
        Assert.Contains("PlayWelcomeHeroEntrance", hero, StringComparison.Ordinal);

        string entrance = GuiSource.MethodBody(code, "PlayWelcomeHeroEntrance");
        Assert.Contains("BeginTime", entrance, StringComparison.Ordinal);

        // Decorative startup motion never delays a loading status change.
        var status = GuiSource.MethodBody(GuiSource.ViewText("WelcomeOverlay"), "SetStatusText");
        Assert.Contains("_statusLabel.Text = text", status, StringComparison.Ordinal);
        Assert.DoesNotContain("Storyboard", status, StringComparison.Ordinal);
    }
}
