using System;
using System.Linq;
using Xunit;

namespace RuApp.Tests;

/// <summary>
/// The side surface's availability contract: docking keeps its 1120px / rows
/// threshold, while a narrow or empty chat opens the same surface as an overlay for
/// every tab. The title-bar toggle, Ctrl+J, the composer's prompt layer and the exit
/// fade all read that one availability rule.
/// </summary>
public sealed class SidePanelOverlayContractTests
{
    [Fact]
    public void The_docked_threshold_stays_1120_with_rows_while_the_overlay_opens_everywhere_else()
    {
        string chat = GuiSource.ViewText("ChatView");
        Assert.Contains("private const double SidePanelMinRootWidth = 1120;", chat, StringComparison.Ordinal);
        string docked = GuiSource.MethodBody(chat, "CanShowSidePanel");
        Assert.Contains("HasConversationRows", docked, StringComparison.Ordinal);
        Assert.Contains("SidePanelMinRootWidth", docked, StringComparison.Ordinal);

        string overlay = GuiSource.MethodBody(chat, "IsSidePanelOverlay");
        Assert.Contains("RootGrid is not null", overlay, StringComparison.Ordinal);
        Assert.Contains("_sidePanelPolicy.GetMode(_activeSessionId) == AgentSidePanelMode.Panel", overlay, StringComparison.Ordinal);
        Assert.Contains("!CanShowSidePanel()", overlay, StringComparison.Ordinal);
        Assert.Contains("HasSidePanelContent()", overlay, StringComparison.Ordinal);
    }

    [Fact]
    public void A_narrow_or_empty_chat_opens_every_tab_as_an_overlay_once_there_is_content()
    {
        string chat = GuiSource.ViewText("ChatView");
        string content = GuiSource.MethodBody(chat, "HasSidePanelContent");
        // A conversation has changes/tasks/subagents to show; an empty chat opens once
        // a folder exists, and never opens onto a host with no workspace at all.
        Assert.Contains("HasConversationRows", content, StringComparison.Ordinal);
        Assert.Contains("!string.IsNullOrWhiteSpace(_agentWorkspace)", content, StringComparison.Ordinal);
        Assert.Contains("_changesPanelExplicitlyOpened", content, StringComparison.Ordinal);

        // Toggling from the card or Hidden cannot dock in a narrow/empty chat: it opens
        // the details panel overlay (keeping the selected tab) instead of returning.
        string toggle = GuiSource.MethodBody(chat, "ToggleSidePanel");
        Assert.Contains("if (!HasSidePanelContent())", toggle, StringComparison.Ordinal);
        Assert.Contains("if (!CanShowSidePanel() && !IsSidePanelOverlay())", toggle, StringComparison.Ordinal);
        Assert.Contains("_sidePanelPolicy.ExpandToPanel(_activeSessionId)", toggle, StringComparison.Ordinal);
        Assert.Contains("_sidePanelPolicy.ToggleVisibility(_activeSessionId)", toggle, StringComparison.Ordinal);
        Assert.Contains("ApplySidePanelState()", toggle, StringComparison.Ordinal);

        // Opening a tab (Files, Tasks, Terminal, Subagents, Changes, Preview) expands
        // to the panel; the overlay visibility then follows the single rule above.
        string openTab = GuiSource.MethodBody(chat, "OpenSidePanelTab");
        Assert.Contains("_sidePanelPolicy.OpenTab(_activeSessionId, kind)", openTab, StringComparison.Ordinal);
        Assert.Contains("_sidePanelPolicy.ExpandToPanel(_activeSessionId)", openTab, StringComparison.Ordinal);
        Assert.Contains("ApplySidePanelState()", openTab, StringComparison.Ordinal);

        // No tab keeps a narrow-window override of its own: Changes and Subagents both
        // use the shared overlay instead of separate predicates.
        Assert.DoesNotContain("IsTurnChangesOverlay", chat, StringComparison.Ordinal);
        Assert.DoesNotContain("IsSubagentOverlay", chat, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_tab_body_renders_in_panel_mode_which_is_what_the_overlay_uses()
    {
        string code = GuiSource.Text("Controls", "AgentSidePanelControl.xaml.cs");
        string apply = GuiSource.MethodBody(code, "ApplyState");
        foreach (string body in new[] { "ChangesBody", "SubagentBrowser", "TasksBody", "FilesBody", "TerminalBody", "FilePreview" })
        {
            Assert.Contains(body + ".Visibility = showPanel", apply, StringComparison.Ordinal);
        }

        // The overlay reuses the fullscreen shape (stretch, opaque, no grip/divider):
        // the view passes fullscreen true for an overlay regardless of the tab.
        string chat = GuiSource.ViewText("ChatView");
        Assert.Contains("bool fullscreen = _sidePanelPolicy.IsFullscreen(_activeSessionId) || overlay;", chat, StringComparison.Ordinal);
        Assert.Contains("SidePanel.SetOverlay(overlay)", GuiSource.MethodBody(chat, "UpdateSidePanelLayout"), StringComparison.Ordinal);

        // Overlay hides the fullscreen button and makes collapse read as closing the
        // overlay, because a card has no overlay shape to collapse to.
        string overlay = GuiSource.MethodBody(code, "SetOverlay");
        Assert.Contains("FullscreenButton.Visibility = overlay ? Visibility.Collapsed : Visibility.Visible", overlay, StringComparison.Ordinal);
        Assert.Contains("Close side panel", overlay, StringComparison.Ordinal);
        Assert.Contains("Collapse side panel", overlay, StringComparison.Ordinal);
    }

    [Fact]
    public void Toggle_button_title_bar_and_palette_read_one_availability_rule()
    {
        string chat = GuiSource.ViewText("ChatView");
        string layout = GuiSource.MethodBody(chat, "UpdateSidePanelLayout");
        // The toggle is enabled and the title bar / palette are told "can toggle" from
        // content, not from the docked shape; the label follows what is on screen.
        Assert.Contains("bool canToggle = HasSidePanelContent();", layout, StringComparison.Ordinal);
        Assert.Contains("MainWindow.Instance?.UpdateSidePanelToggleState(canToggle, !isVisible);", layout, StringComparison.Ordinal);
        Assert.Contains("SidePanelToggleButton.IsEnabled = canToggle;", layout, StringComparison.Ordinal);
        Assert.Contains("string toggleLabel = isVisible ? \"Hide side panel\" : \"Show side panel\";", layout, StringComparison.Ordinal);

        // Ctrl+J and the palette command both call ToggleSidePanel behind the same
        // Shell.CanToggleSidePanel state the chat updates above.
        string palette = GuiSource.Text("MainWindow.CommandPalette.cs");
        Assert.Contains("canRun: () => Shell.CanToggleSidePanel", palette, StringComparison.Ordinal);
        string shortcut = GuiSource.MethodBody(palette, "TryHandleShellShortcut");
        Assert.Contains("if (Shell.CanToggleSidePanel) _chatView?.ToggleSidePanel();", shortcut, StringComparison.Ordinal);
        string titleBar = GuiSource.Text("MainWindow.SidePanel.cs");
        Assert.Contains("public void UpdateSidePanelToggleState(bool canToggle, bool isHidden)", titleBar, StringComparison.Ordinal);
        Assert.Contains("Shell.SetSidePanelState(canToggle, isHidden)", titleBar, StringComparison.Ordinal);
        Assert.Contains("Shell.IsSidePanelHidden ? \"Show the side panel\" : \"Hide the side panel\"", palette, StringComparison.Ordinal);
    }

    [Fact]
    public void The_overlay_covers_the_chat_and_composer_below_a_pending_prompt_layer()
    {
        string chat = GuiSource.ViewText("ChatView");
        string layout = GuiSource.MethodBody(chat, "UpdateSidePanelLayout");
        Assert.Contains("bool coversChat = DoesSidePanelCoverChat();", layout, StringComparison.Ordinal);
        Assert.Contains("Microsoft.UI.Xaml.Controls.Canvas.SetZIndex(SidePanel, coversChat ? 10 : 0);", layout, StringComparison.Ordinal);
        Assert.Contains("UpdateSidePanelPromptLayer(coversChat);", layout, StringComparison.Ordinal);

        string cover = GuiSource.MethodBody(chat, "DoesSidePanelCoverChat");
        Assert.Contains("IsSidePanelOverlay()", cover, StringComparison.Ordinal);

        string prompt = GuiSource.MethodBody(chat, "UpdateSidePanelPromptLayer");
        Assert.Contains("ApprovalPanel.IsShown", prompt, StringComparison.Ordinal);
        Assert.Contains("QuestionPanel.IsShown", prompt, StringComparison.Ordinal);
        Assert.Contains("TrustPanel.IsShown", prompt, StringComparison.Ordinal);
        Assert.Contains("Microsoft.UI.Xaml.Controls.Canvas.SetZIndex(InputContainer, coversChat && promptShowing ? 20 : 0);", prompt, StringComparison.Ordinal);
        Assert.Contains("ApprovalHostGrid.SizeChanged += OnPromptHostSizeChanged;", GuiSource.MethodBody(chat, "InitializeSidePanel"), StringComparison.Ordinal);

        // The prompt slot stays inside the composer in markup; the view keeps it
        // answerable by lifting the composer above the overlay (ZIndex 20 vs 10).
        var document = GuiSource.Xml("Views", "ChatView.xaml");
        Assert.True(GuiSource.IsDescendantOf(GuiSource.Require(document, "ApprovalPanel"), GuiSource.Require(document, "InputContainer")));
        Assert.True(GuiSource.IsDescendantOf(GuiSource.Require(document, "QuestionPanel"), GuiSource.Require(document, "InputContainer")));
        Assert.True(GuiSource.IsDescendantOf(GuiSource.Require(document, "TrustPanel"), GuiSource.Require(document, "InputContainer")));
    }

    [Fact]
    public void The_overlay_exit_fade_does_not_reserve_docked_space_and_keeps_fullscreen_state()
    {
        string chat = GuiSource.ViewText("ChatView");
        string layout = GuiSource.MethodBody(chat, "UpdateSidePanelLayout");
        Assert.Contains("_sidePanelPaintedCovering = overlay || fullscreen;", layout, StringComparison.Ordinal);
        Assert.Contains("SidePanel.Visibility == Visibility.Visible && !_sidePanelPaintedCovering", layout, StringComparison.Ordinal);
        string desired = GuiSource.MethodBody(chat, "IsSidePanelDesiredVisible");
        Assert.Contains("CanShowSidePanel() || IsSidePanelOverlay()", desired, StringComparison.Ordinal);
        // The policy is never told to collapse a tab/mode when the window narrows.
        Assert.DoesNotContain("CollapseToCard", layout, StringComparison.Ordinal);
        Assert.Contains("_sidePanelPolicy.IsFullscreen(_activeSessionId) || overlay", chat, StringComparison.Ordinal);
    }

    [Fact]
    public void Subagent_peek_and_turn_changes_still_lead_to_the_shared_overlay()
    {
        string chat = GuiSource.ViewText("ChatView");
        string peek = GuiSource.MethodBody(chat, "UpdateSubagentPeek");
        Assert.Contains("SubagentPeekButton.Visibility = SidePanel.HasSubagents && !CanShowSidePanel() && HasConversationRows", peek, StringComparison.Ordinal);
        Assert.Contains("SidePanelTabKind.Subagents", GuiSource.MethodBody(chat, "OnSubagentPeekClick"), StringComparison.Ordinal);

        string turnChanges = GuiSource.MethodBody(chat, "OnTurnChangesRequested");
        Assert.Contains("_changesPanelExplicitlyOpened = true;", turnChanges, StringComparison.Ordinal);
        Assert.Contains("OpenSidePanelTab(SidePanelTabKind.Changes)", turnChanges, StringComparison.Ordinal);
        Assert.Contains("SidePanel.RevealChange(_focusedChangeActivityId)", turnChanges, StringComparison.Ordinal);
        // A subagent opened in the main view still steps aside from an overlay/fullscreen panel.
        string openSubagent = GuiSource.MethodBody(chat, "OpenMainSubagentAsync");
        Assert.Contains("if (IsSidePanelOverlay() || _sidePanelPolicy.IsFullscreen(_activeSessionId))", openSubagent, StringComparison.Ordinal);
        Assert.Contains("if (IsSidePanelOverlay()) _sidePanelPolicy.CollapseToCard(_activeSessionId);", openSubagent, StringComparison.Ordinal);
    }

    [Fact]
    public void The_changes_tab_reports_the_true_file_count_and_shows_all_on_request()
    {
        var document = GuiSource.Xml("Controls", "AgentSidePanelControl.xaml");
        var showAll = GuiSource.Require(document, "ShowAllChangesButton");
        Assert.Equal("OnShowAllChangesClick", GuiSource.AttributeValue(showAll, "Click"));
        Assert.Equal("Collapsed", GuiSource.AttributeValue(showAll, "Visibility"));
        Assert.Contains("Show all", GuiSource.AttributeValue(showAll, "Content") ?? string.Empty, StringComparison.Ordinal);

        string panel = GuiSource.Text("Controls", "AgentSidePanelControl.Changes.cs");
        string render = GuiSource.MethodBody(panel, "RenderChanges");
        Assert.Contains("RenderChanges(IReadOnlyList<ChangesTabRow> rows, int added, int removed, int totalFiles)", panel, StringComparison.Ordinal);
        Assert.Contains("_totalChangeFiles = Math.Max(totalFiles, rows.Count);", render, StringComparison.Ordinal);
        string apply = GuiSource.MethodBody(panel, "ApplyChangeRows");
        Assert.Contains("bool moreFiles = _allChangeRows.Count < _totalChangeFiles;", apply, StringComparison.Ordinal);
        Assert.Contains("ShowAllChangesButton.Visibility = moreFiles ? Visibility.Visible : Visibility.Collapsed;", apply, StringComparison.Ordinal);
        Assert.Contains("ChangesSummaryText.Text = SidePanelSummary.ChangesLabel(visible.Count, _totalChangeFiles);", apply, StringComparison.Ordinal);

        string chat = GuiSource.ViewText("ChatView");
        string refresh = GuiSource.MethodBody(chat, "RefreshSidePanelEdits");
        Assert.Contains("_showAllChanges ? int.MaxValue : ChangesTabProjection.MaxRows", refresh, StringComparison.Ordinal);
        Assert.Contains("SidePanel.RenderChanges(projection.Rows, projection.Added, projection.Removed, projection.TotalFiles);", refresh, StringComparison.Ordinal);
        string requested = GuiSource.MethodBody(chat, "OnShowAllChangesRequested");
        Assert.Contains("_showAllChanges = true;", requested, StringComparison.Ordinal);
        Assert.Contains("_sidePanelEditsDirty = true;", requested, StringComparison.Ordinal);
        Assert.Contains("RefreshSidePanelEdits();", requested, StringComparison.Ordinal);
        // The lifted cap is per session view: opening another session (or closing the
        // tab) goes back to the bounded default.
        Assert.Contains("_showAllChanges = false;", GuiSource.MethodBody(chat, "OpenSessionAsync"), StringComparison.Ordinal);
        Assert.Contains("_showAllChanges = false;", GuiSource.MethodBody(chat, "OnSidePanelTabClosed"), StringComparison.Ordinal);
    }
}
