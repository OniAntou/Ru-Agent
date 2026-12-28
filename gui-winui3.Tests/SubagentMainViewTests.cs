using Xunit;

namespace RuApp.Tests;

/// <summary>
/// A subagent read in the chat's main view: opened from the side panel, reached back through
/// the header's breadcrumb, with the same explicit user controls as the side panel.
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
        // The composer takes user follow-ups. The three actions are distinct: Send queues a
        // follow-up, Interrupt turn soft-stops only the attempt and leaves the child open, and
        // Stop is the terminal cancellation tombstone. Applying and approvals stay the main agent's.
        var input = GuiSource.Require(document, "SubagentComposerInput");
        Assert.Equal("False", GuiSource.AttributeValue(input, "IsReadOnly"));
        Assert.Equal("OnSubagentComposerTextChanged", GuiSource.AttributeValue(input, "TextChanged"));
        var send = GuiSource.Require(document, "SubagentSendButton");
        Assert.Equal("OnSubagentSendClick", GuiSource.AttributeValue(send, "Click"));
        Assert.Equal("Send follow-up", GuiSource.AttributeValue(send, "AutomationProperties.Name"));
        var interrupt = GuiSource.Require(document, "SubagentInterruptButton");
        Assert.Equal("OnSubagentInterruptClick", GuiSource.AttributeValue(interrupt, "Click"));
        Assert.Equal("Interrupt turn", GuiSource.AttributeValue(interrupt, "AutomationProperties.Name"));
        var stop = GuiSource.Require(document, "SubagentStopButton");
        Assert.Equal("OnSubagentStopClick", GuiSource.AttributeValue(stop, "Click"));
        Assert.Equal("Stop subagent permanently", GuiSource.AttributeValue(stop, "AutomationProperties.Name"));
        // Interrupt and Stop are separate from Send and from each other.
        var turnControls = GuiSource.Require(document, "SubagentTurnControls");
        Assert.True(GuiSource.IsDescendantOf(interrupt, turnControls));
        Assert.True(GuiSource.IsDescendantOf(stop, turnControls));
        Assert.False(GuiSource.IsDescendantOf(send, turnControls));
        Assert.Equal("Collapsed", GuiSource.AttributeValue(turnControls, "Visibility"));
        var composer = GuiSource.Text("Views", "SubagentTreeView.Composer.cs");
        Assert.Contains("client.SendSubagentMessageAsync(_root, agent.AgentId, text", composer);
        Assert.Contains("SubagentPresentation.CanInterrupt(agent)", composer);
        Assert.Contains("SubagentPresentation.CanStop(agent)", composer);
        Assert.Contains("SubagentPresentation.CanFollowUp(agent, _model.Snapshot?.RootStatus)", composer);
        var cancel = GuiSource.MethodBody(composer, "OnSubagentStopClick");
        Assert.Contains("client.CancelSubagentAsync(_root, agent.AgentId", cancel);
        var interruptClick = GuiSource.MethodBody(composer, "OnSubagentInterruptClick");
        Assert.Contains("client.InterruptSubagentAsync(_root, agent.AgentId", interruptClick);
        Assert.DoesNotContain("CancelSubagentAsync", interruptClick);
        var sendClick = GuiSource.MethodBody(composer, "OnSubagentSendClick");
        Assert.Contains("client.SendSubagentMessageAsync(_root, agent.AgentId, text", sendClick);
        Assert.DoesNotContain("ApplySubagentAsync", composer);
        Assert.DoesNotContain("RespondSubagentApprovalAsync", composer);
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

    [Fact]
    public void The_detail_shows_a_read_only_approval_cause_a_next_run_caption_and_a_single_result_version()
    {
        var document = GuiSource.Xml("Views", "SubagentTreeView.xaml");
        var named = GuiSource.NamedElements(document);
        foreach (var added in new[] { "ApprovalNotice", "SubagentNextRunLabel", "SingleResultVersion" })
            Assert.True(named.ContainsKey(added), $"{added} should be rendered in the subagent detail");
        // The approval cause is text only: no approval, apply or send handler joins it.
        var handlers = GuiSource.ClickHandlers(document);
        foreach (var forbidden in new[] { "OnApprove", "OnDeny", "OnApply", "OnSend" })
            Assert.DoesNotContain(handlers, handler => handler.Contains(forbidden, StringComparison.Ordinal));
        Assert.Equal("Collapsed", GuiSource.AttributeValue(named["ApprovalNotice"], "Visibility"));
        Assert.Equal("Next run", GuiSource.AttributeValue(named["SubagentNextRunLabel"], "Text"));
        Assert.Equal("Collapsed", GuiSource.AttributeValue(named["SingleResultVersion"], "Visibility"));

        var composer = GuiSource.Text("Views", "SubagentTreeView.Composer.cs");
        Assert.Contains("SubagentModelChoice.Caption(next)", composer);
        Assert.Contains("SubagentNextRunLabel.Visibility", composer);
        var detail = GuiSource.Text("Views", "SubagentTreeView.Detail.cs");
        Assert.Contains("SubagentPresentation.ApprovalCause(agent)", detail);
        Assert.Contains("ApprovalNotice.Text", detail);
        Assert.Contains("SingleResultVersion.Text = choices.Length == 1", detail);
        Assert.Contains("SingleResultVersion.Visibility = choices.Length == 1", detail);
    }
}
