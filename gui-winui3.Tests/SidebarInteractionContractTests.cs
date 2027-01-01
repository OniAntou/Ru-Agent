using System;
using System.Linq;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

/// <summary>
/// Sidebar row motion and accessibility: chevron toggles glide rows through the
/// owned composition helper instead of the native reposition transition, and row
/// controls expose names/state while staying out of the UIA tree until revealed.
/// </summary>
public sealed class SidebarInteractionContractTests
{
    [Fact]
    public void Chevron_toggles_use_the_cancelable_row_glide()
    {
        var main = GuiSource.ViewText("MainWindow");
        var groupClick = GuiSource.MethodBody(main, "OnWorkspaceGroupClick");
        Assert.Contains("RunSidebarRowMotion", groupClick, StringComparison.Ordinal);
        Assert.Contains("Sidebar.ToggleGroup", groupClick, StringComparison.Ordinal);
        var sectionClick = GuiSource.MethodBody(main, "OnSidebarSectionToggleClick");
        Assert.Contains("RunSidebarRowMotion", sectionClick, StringComparison.Ordinal);
        Assert.Contains("Sidebar.ToggleSection", sectionClick, StringComparison.Ordinal);

        var motionFile = GuiSource.Text("MainWindow.SidebarRowMotion.cs");
        var run = GuiSource.MethodBody(motionFile, "RunSidebarRowMotion");
        Assert.Contains("UiTiming.AnimationsEnabled", run, StringComparison.Ordinal);
        Assert.Contains("CaptureSidebarRowPositions", run, StringComparison.Ordinal);
        Assert.Contains("AnimateSidebarRowPositions", run, StringComparison.Ordinal);
        Assert.Contains("ResetSidebarRowMotion", run, StringComparison.Ordinal);

        var animate = GuiSource.MethodBody(motionFile, "AnimateSidebarRowPositions");
        Assert.Contains("UpdateLayout()", animate, StringComparison.Ordinal);
        Assert.Contains("UiMotion.StopTranslation", animate, StringComparison.Ordinal);
        Assert.Contains("UiMotion.GlideVertically", animate, StringComparison.Ordinal);
        Assert.Contains("SidebarRowGlideMilliseconds", animate, StringComparison.Ordinal);
        Assert.Contains("TransformToVisual(list)", animate, StringComparison.Ordinal);

        var motion = GuiSource.Text("Services", "UiMotion.cs");
        var glide = GuiSource.MethodBody(motion, "GlideVertically");
        Assert.Contains("StopAnimation(TranslationProperty)", glide, StringComparison.Ordinal);
        Assert.Contains("StartAnimation(TranslationProperty", glide, StringComparison.Ordinal);
        Assert.Contains("UiTiming.AnimationsEnabled", glide, StringComparison.Ordinal);
        Assert.Contains("CreateVector3KeyFrameAnimation", glide, StringComparison.Ordinal);
        var stop = GuiSource.MethodBody(motion, "StopTranslation");
        Assert.Contains("StopAnimation(TranslationProperty)", stop, StringComparison.Ordinal);
        Assert.Contains("Vector3.Zero", stop, StringComparison.Ordinal);

        var changed = GuiSource.MethodBody(main, "RefreshSessionMotionPreference");
        Assert.Contains("ResetSidebarRowMotion", changed, StringComparison.Ordinal);
        Assert.DoesNotContain("RepositionThemeTransition", main, StringComparison.Ordinal);
        Assert.DoesNotContain("AddDeleteThemeTransition", main, StringComparison.Ordinal);
    }

    [Fact]
    public void Sidebar_rows_expose_names_and_expanded_state()
    {
        var document = GuiSource.Xml("MainWindow.xaml");
        var groupToggle = GuiSource.Require(document, "WorkspaceGroupToggle");
        Assert.Equal("{x:Bind ToggleName}", GuiSource.AttributeValue(groupToggle, "AutomationProperties.Name"));
        Assert.Equal("{x:Bind ExpandedStateText}", GuiSource.AttributeValue(groupToggle, "AutomationProperties.ItemStatus"));

        var sectionToggles = document.Descendants()
            .Where(element => GuiSource.AttributeValue(element, "AutomationProperties.Name") == "{x:Bind ToggleAutomationName}")
            .ToList();
        Assert.Equal(2, sectionToggles.Count);
        foreach (var toggle in sectionToggles)
            Assert.Equal("{x:Bind ExpandedStateText}", GuiSource.AttributeValue(toggle, "AutomationProperties.ItemStatus"));

        var group = new WorkspaceGroupRow(new WorkspaceGroup("k", "LLM", @"D:\LLM", []), IsExpanded: true);
        Assert.Equal("Toggle workspace LLM", group.ToggleName);
        Assert.Equal("Expanded", group.ExpandedStateText);
        Assert.Equal("Collapsed", (group with { IsExpanded = false }).ExpandedStateText);
        var section = new SidebarSectionRow("recents", "Recents", IsExpanded: true);
        Assert.Equal("Expanded", section.ExpandedStateText);
        Assert.Equal("Collapsed", (section with { IsExpanded = false }).ExpandedStateText);
    }

    [Fact]
    public void Hidden_row_actions_leave_the_UIA_tree_until_revealed()
    {
        var document = GuiSource.Xml("MainWindow.xaml");
        foreach (var name in new[] { "WorkspaceGroupAddButton", "RecentsAddButton", "SessionMoreButton", "SessionDeleteButton" })
        {
            Assert.Equal("Raw", GuiSource.AttributeValue(GuiSource.Require(document, name), "AutomationProperties.AccessibilityView"));
        }

        var main = GuiSource.ViewText("MainWindow");
        var sidebarReveal = GuiSource.MethodBody(main, "SetSidebarRowActionsVisible");
        Assert.Contains("AutomationProperties.SetAccessibilityView(button, visible ? AccessibilityView.Content : AccessibilityView.Raw)", sidebarReveal, StringComparison.Ordinal);
        var sessionReveal = GuiSource.MethodBody(main, "SetSessionRowActionsVisible");
        Assert.Contains("AutomationProperties.SetAccessibilityView(moreButton, visible ? AccessibilityView.Content : AccessibilityView.Raw)", sessionReveal, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.SetAccessibilityView(deleteButton, visible ? AccessibilityView.Content : AccessibilityView.Raw)", sessionReveal, StringComparison.Ordinal);
    }
}
