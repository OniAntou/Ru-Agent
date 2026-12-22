using Xunit;

namespace RuApp.Tests;

/// <summary>
/// A subagent read in the chat's main view: opened from the side panel, reached back through
/// the header's breadcrumb, and still read-only.
/// </summary>
public sealed class SubagentMainViewTests
{
    [Fact]
    public void The_breadcrumb_leads_from_the_session_to_a_switchable_subagent()
    {
        var document = GuiSource.Xml("Views", "ChatView.xaml");
        var leading = GuiSource.Require(document, "ChatHeaderLeading");
        var title = GuiSource.Require(document, "ChatHeaderTitle");
        var parent = GuiSource.Require(document, "ChatHeaderParentButton");
        var separator = GuiSource.Require(document, "ChatHeaderSubagentSeparator");
        var subagent = GuiSource.Require(document, "ChatHeaderSubagentButton");
        var permission = GuiSource.Require(document, "ChatHeaderPermission");

        foreach (var part in new[] { parent, separator, subagent }) Assert.Same(leading, part.Parent);
        // Session › subagent, then the permission label, as the plain title reads today.
        Assert.True(GuiSource.DocumentOrder(document, title) < GuiSource.DocumentOrder(document, parent));
        Assert.True(GuiSource.DocumentOrder(document, parent) < GuiSource.DocumentOrder(document, separator));
        Assert.True(GuiSource.DocumentOrder(document, separator) < GuiSource.DocumentOrder(document, subagent));
        Assert.True(GuiSource.DocumentOrder(document, subagent) < GuiSource.DocumentOrder(document, permission));
        foreach (var part in new[] { parent, separator, subagent })
            Assert.Equal("Collapsed", GuiSource.AttributeValue(part, "Visibility"));

        Assert.Equal("OnChatHeaderParentClick", GuiSource.AttributeValue(parent, "Click"));
        var menu = GuiSource.Require(document, "ChatHeaderSubagentMenu");
        Assert.True(GuiSource.IsDescendantOf(menu, subagent));
        Assert.Equal("OnChatHeaderSubagentMenuOpening", GuiSource.AttributeValue(menu, "Opening"));
        Assert.Contains("CloseMainSubagent();", GuiSource.MethodBody(GuiSource.Text("Views", "ChatView.Subagents.cs"), "OnChatHeaderParentClick"));
    }

    [Fact]
    public void The_main_view_reader_takes_the_chats_rows_and_stays_under_the_side_panel()
    {
        var document = GuiSource.Xml("Views", "ChatView.xaml");
        var reader = GuiSource.Require(document, "MainSubagentView");
        Assert.Equal("SubagentTreeView", reader.Name.LocalName);
        Assert.Same(GuiSource.Require(document, "RootGrid"), reader.Parent);
        Assert.Equal("1", GuiSource.AttributeValue(reader, "Grid.Row"));
        Assert.Equal("2", GuiSource.AttributeValue(reader, "Grid.RowSpan"));
        Assert.Equal("Collapsed", GuiSource.AttributeValue(reader, "Visibility"));
        // Declared first, so an overlay panel draws above it.
        Assert.True(GuiSource.DocumentOrder(document, reader) < GuiSource.DocumentOrder(document, GuiSource.Require(document, "SidePanel")));

        var code = GuiSource.Text("Views", "ChatView.Subagents.cs");
        Assert.Contains("MainSubagentView.DetailOnly = true;", GuiSource.MethodBody(code, "InitializeMainSubagentView"));
        var visibility = GuiSource.MethodBody(code, "ApplyMainSubagentVisibility");
        Assert.Contains("ReadingColumn.Visibility = open ? Visibility.Collapsed", visibility);
        Assert.Contains("InputContainer.Visibility = open ? Visibility.Collapsed", visibility);
        Assert.Contains("ApplyMainSubagentMargin();", GuiSource.MethodBody(GuiSource.Text("Views", "ChatView.SessionHistory.cs"), "ApplyComposerWidth"));
    }

    [Fact]
    public void A_prompt_for_the_user_or_a_new_root_returns_to_the_chat()
    {
        var run = GuiSource.Text("Views", "ChatView.AgentRun.cs");
        // Every card shown, not only a live arrival: a reopened run's card too.
        var cards = GuiSource.MethodBody(run, "OnRunPanelPropertyChanged");
        Assert.Contains("CloseMainSubagent();\n                        ApprovalPanel.Show(", cards.ReplaceLineEndings("\n"));
        Assert.Contains("CloseMainSubagent();\n                        QuestionPanel.Show(", cards.ReplaceLineEndings("\n"));
        Assert.Contains("CloseMainSubagent();", GuiSource.MethodBody(run, "ResetAgentState"));
        // Escape leads back from the child before the run's own Escape policy can stop the run.
        var escape = GuiSource.MethodBody(run, "OnChatSurfaceKeyDown");
        Assert.True(escape.IndexOf("CloseMainSubagent();", StringComparison.Ordinal)
            < escape.IndexOf("AgentRunKeyboardPolicy.Resolve", StringComparison.Ordinal));
        // A card already waiting is answered before anything covers it.
        var open = GuiSource.MethodBody(GuiSource.Text("Views", "ChatView.Subagents.cs"), "OpenMainSubagentAsync");
        Assert.True(open.IndexOf("ApprovalPanel.IsShown", StringComparison.Ordinal)
            < open.IndexOf("ApplyMainSubagentVisibility();", StringComparison.Ordinal));
        Assert.Contains("CloseMainSubagentIfRootChanged();", GuiSource.MethodBody(run, "UpdateAgentInlineState"));
        Assert.Contains("CloseMainSubagent();", GuiSource.MethodBody(GuiSource.Text("Views", "ChatView.WorkspaceTrust.cs"), "AskWorkspaceTrustAsync"));
    }

    [Fact]
    public void The_panel_opens_the_main_view_from_its_own_target_and_keeps_the_row_click()
    {
        var document = GuiSource.Xml("Views", "SubagentTreeView.xaml");
        foreach (var list in new[] { "WorkingList", "AttentionList", "FinishedList" })
            Assert.Equal("OnTaskClick", GuiSource.AttributeValue(GuiSource.Require(document, list), "ItemClick"));
        var handlers = GuiSource.ClickHandlers(document);
        Assert.Contains("OnRowOpenInMainView", handlers);
        Assert.Contains("OnDetailOpenInMainView", handlers);

        var code = GuiSource.ViewText("SubagentTreeView");
        // The main view has no list to go back to, and no header: the breadcrumb names the child.
        Assert.Contains("DetailHeader.Visibility = value ? Visibility.Collapsed", code);
        Assert.Contains("_model.SelectedAgentId is null && !DetailOnly", code);
        // Its column resizes like the chat's, through the width both share.
        var layer = GuiSource.Require(document, "WidthHandleLayer");
        Assert.Equal("Collapsed", GuiSource.AttributeValue(layer, "Visibility"));
        Assert.Contains("WidthHandleLayer.Visibility = value ? Visibility.Visible", code);
        foreach (var side in new[] { "WidthHandleLeft", "WidthHandleRight" })
        {
            var handle = GuiSource.Require(document, side);
            Assert.Same(layer, handle.Parent);
            Assert.Equal("OnWidthHandlePointerPressed", GuiSource.AttributeValue(handle, "PointerPressed"));
        }
        Assert.Contains("WidthState.PreviewWidth(", code);
        // A ScrollViewer centres by desired width: the column is sized outright, so short rows
        // (a capped user bubble) cannot shift it off the composer's centre.
        Assert.False(GuiSource.HasAttribute(GuiSource.Require(document, "DetailColumn"), "MaxWidth"));
        Assert.Contains("DetailColumn.Width = ", code);
        Assert.Contains("WidthState.SetViewportWidth(MainSubagentView.ColumnViewportWidth",
            GuiSource.Text("Views", "ChatView.Subagents.cs"));
        // Still read-only there: only the main agent messages a subagent.
        Assert.Equal("True", GuiSource.AttributeValue(GuiSource.Require(document, "SubagentComposerInput"), "IsReadOnly"));
        // The composer's Send button is the user's Stop for a working child, through the same
        // cancellation as agent_cancel; it never sends a message.
        var send = GuiSource.Require(document, "SubagentSendButton");
        Assert.Equal("OnSubagentSendClick", GuiSource.AttributeValue(send, "Click"));
        var composer = GuiSource.Text("Views", "SubagentTreeView.Composer.cs");
        Assert.Contains("client.CancelSubagentAsync(_root, agent.AgentId", composer);
        Assert.Contains("SubagentPresentation.CanStop(agent)", composer);
        Assert.Contains("AgentComposerPresentation.StopGlyph", composer);
    }

    [Fact]
    public void The_subagent_detail_omits_result_status_role_and_model_captions()
    {
        var document = GuiSource.Xml("Views", "SubagentTreeView.xaml");
        var named = GuiSource.NamedElements(document);
        foreach (var removed in new[] { "SelectedStatus", "SelectedModel", "ResultStatus", "ResultBar" })
            Assert.False(named.ContainsKey(removed), $"{removed} should not be rendered in the subagent detail");

        // Multiple-result version switching remains available without a visible status caption.
        Assert.True(named.ContainsKey("ResultVersions"));
        var code = GuiSource.ViewText("SubagentTreeView");
        foreach (var removed in new[] { "SelectedStatus", "SelectedModel", "ResultStatus", "ResultBar", "RenderDetailStatus" })
            Assert.DoesNotContain(removed, code, StringComparison.Ordinal);
        Assert.Equal("2", GuiSource.AttributeValue(named["SubagentComposer"], "Grid.Row"));
    }
}
