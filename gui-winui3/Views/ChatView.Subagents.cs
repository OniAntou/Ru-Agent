using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using RuApp.Services;

namespace RuApp.Views;

public sealed partial class ChatView
{
    private bool IsSubagentOverlay() => RootGrid is not null && HasConversationRows &&
        RootGrid.ActualWidth < SidePanelMinRootWidth &&
        _sidePanelPolicy.GetMode(_activeSessionId) == AgentSidePanelMode.Panel &&
        _sidePanelPolicy.GetActiveTab(_activeSessionId) is SidePanelTabKind.Subagents or SidePanelTabKind.Preview;

    private void OnSubagentsChanged(object? sender, EventArgs e) => UpdateSubagentPeek();

    /// <summary>The root's live hint: the observer re-reads its durable snapshot now.</summary>
    private void OnAgentSubagentsChanged(object? sender, string rootRunId)
    {
        if (!DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(() => OnAgentSubagentsChanged(sender, rootRunId));
            return;
        }
        SidePanel.NotifySubagentsChanged(rootRunId);
        if (IsMainSubagentOpen) MainSubagentView.NotifyChanged(rootRunId);
    }

    private void UpdateSubagentPeek()
    {
        if (SubagentPeekButton is null) return;
        SubagentPeekButton.Visibility = SidePanel.HasSubagents && !CanShowSidePanel() && HasConversationRows
            ? Visibility.Visible : Visibility.Collapsed;
        SubagentPeekText.Text = SidePanel.SubagentNotice.Length > 0 ? "Subagents · " + SidePanel.SubagentNotice : "Subagents";
        AutomationProperties.SetName(SubagentPeekButton,
            SidePanel.SubagentNotice.Length > 0 ? "View subagents. " + SidePanel.SubagentNotice : "View subagents");
    }

    private void OnSubagentPeekClick(object sender, RoutedEventArgs e) =>
        OnSidePanelTabOpenRequested(sender, SidePanelTabKind.Subagents);
}

/// <summary>
/// One subagent read in the main view: the side panel's reader in detail-only form, over the
/// same client and root. The header's breadcrumb leads back to the session and switches between
/// the session's subagents. The child stays read-only; the main agent alone messages it.
/// </summary>
public sealed partial class ChatView
{
    // The root the main-view reader observes; null while the chat is on screen.
    private string? _mainSubagentRoot;

    private bool IsMainSubagentOpen => _mainSubagentRoot is not null;

    private void InitializeMainSubagentView()
    {
        MainSubagentView.DetailOnly = true;
        MainSubagentView.TranscriptTemplateSelector = (Microsoft.UI.Xaml.Controls.DataTemplateSelector)Resources["ChatTemplateSelector"];
        MainSubagentView.ModelCatalog = _subagentModels;
        MainSubagentView.SelectionChanged += OnMainSubagentSelectionChanged;
        MainSubagentView.SnapshotChanged += OnMainSubagentSelectionChanged;
        MainSubagentView.CloseRequested += OnMainSubagentCloseRequested;
        MainSubagentView.SizeChanged += OnMainSubagentSizeChanged;
        SidePanel.SubagentMainViewRequested += OnSubagentMainViewRequested;
    }

    private void DisposeMainSubagentView()
    {
        SidePanel.SubagentMainViewRequested -= OnSubagentMainViewRequested;
        MainSubagentView.SelectionChanged -= OnMainSubagentSelectionChanged;
        MainSubagentView.SnapshotChanged -= OnMainSubagentSelectionChanged;
        MainSubagentView.CloseRequested -= OnMainSubagentCloseRequested;
        MainSubagentView.SizeChanged -= OnMainSubagentSizeChanged;
        MainSubagentView.Dispose();
    }

    private void OnSubagentMainViewRequested(object? sender, string agentId) => _ = OpenMainSubagentAsync(agentId);

    private async Task OpenMainSubagentAsync(string agentId)
    {
        var (client, root) = SidePanel.SubagentBinding;
        if (client is null || root.Length == 0) return;
        // A prompt card for the user lives under the chat; it is answered before anything covers it.
        if (ApprovalPanel.IsShown) { ApprovalPanel.FocusDecision(); return; }
        if (QuestionPanel.IsShown) { QuestionPanel.FocusAnswer(); return; }
        if (TrustPanel.IsShown) return;
        _mainSubagentRoot = root;
        MainSubagentView.Bind(client, root);
        // A narrow window shows the panel over the chat; it steps aside for the child.
        if (IsSidePanelOverlay() || _sidePanelPolicy.IsFullscreen(_activeSessionId))
        {
            if (_sidePanelPolicy.IsFullscreen(_activeSessionId)) _sidePanelPolicy.ToggleFullscreen(_activeSessionId);
            if (IsSidePanelOverlay()) _sidePanelPolicy.CollapseToCard(_activeSessionId);
            ApplySidePanelState();
        }
        ApplyMainSubagentVisibility();
        // The switcher holds the keyboard, so Escape (ChatView.OnChatSurfaceKeyDown) leads back.
        ChatHeaderSubagentButton.Focus(FocusState.Programmatic);
        await MainSubagentView.OpenAgentAsync(agentId);
    }

    /// <summary>Back to the chat. Every path that leaves the child ends here.</summary>
    private void CloseMainSubagent()
    {
        if (!IsMainSubagentOpen) return;
        _mainSubagentRoot = null;
        MainSubagentView.ShowList();
        MainSubagentView.Bind(null, null);
        ApplyMainSubagentVisibility();
        if (ChatInputTextBox is not null && ChatInputTextBox.Visibility == Visibility.Visible)
            ChatInputTextBox.Focus(FocusState.Programmatic);
    }

    /// <summary>The panel moved to another root, or none: a child of the old one has no place here.</summary>
    private void CloseMainSubagentIfRootChanged()
    {
        if (IsMainSubagentOpen && SidePanel.SubagentBinding.Root != _mainSubagentRoot) CloseMainSubagent();
    }

    private void OnMainSubagentCloseRequested(object? sender, EventArgs e) => CloseMainSubagent();

    /// <summary>
    /// While the chat is collapsed its own size reports stop, so the reader tells the shared
    /// width how much room the column has; the chat takes this over again when it returns.
    /// </summary>
    private void OnMainSubagentSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (IsMainSubagentOpen && MainSubagentView.ColumnViewportWidth > 0)
            WidthState.SetViewportWidth(MainSubagentView.ColumnViewportWidth + ConversationWidthState.EdgeBudget);
    }
    private void OnChatHeaderParentClick(object sender, RoutedEventArgs e) => CloseMainSubagent();
    private void OnMainSubagentSelectionChanged(object? sender, EventArgs e) => UpdateChatHeaderSubagent();

    private void ApplyMainSubagentVisibility()
    {
        var open = IsMainSubagentOpen;
        MainSubagentView.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        ReadingColumn.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        InputContainer.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        if (open) NewMessagesPill.Visibility = Visibility.Collapsed;
        ApplyMainSubagentMargin();
        UpdateChatHeaderSubagent();
    }

    /// <summary>The reader keeps clear of the docked panel, as the chat column does.</summary>
    private void ApplyMainSubagentMargin()
    {
        if (MainSubagentView is not null) MainSubagentView.Margin = new Thickness(0, 0, _sidePanelReserveWidth, 0);
    }

    private void UpdateChatHeaderSubagent()
    {
        var row = IsMainSubagentOpen && MainSubagentView.SelectedAgentId is { } id
            && MainSubagentView.Snapshot?.Agents.FirstOrDefault(agent => agent.AgentId == id) is { } agent
                ? SubagentPresentation.Row(agent) : null;
        var open = IsMainSubagentOpen;
        ChatHeaderTitle.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        ChatHeaderParentButton.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        ChatHeaderSubagentSeparator.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        ChatHeaderSubagentButton.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (open)
        {
            var parent = ChatHeaderTitle.Text;
            ChatHeaderParentText.Text = parent;
            var back = "Back to " + (parent.Length > 0 ? parent : "the main chat");
            ToolTipService.SetToolTip(ChatHeaderParentButton, back);
            AutomationProperties.SetName(ChatHeaderParentButton, back);
            var title = row?.Title ?? "Subagent";
            ChatHeaderSubagentText.Text = title;
            ToolTipService.SetToolTip(ChatHeaderSubagentButton, title);
            AutomationProperties.SetName(ChatHeaderSubagentButton,
                "Subagent: " + (row?.AutomationLabel ?? title) + ". Switch subagent");
        }
        FitChatHeaderTitle();
    }

    /// <summary>The session's subagents, in the panel's order: working, needing attention, finished.</summary>
    private void OnChatHeaderSubagentMenuOpening(object? sender, object e)
    {
        ChatHeaderSubagentMenu.Items.Clear();
        var now = DateTimeOffset.UtcNow;
        var rows = MainSubagentView.Snapshot?.Agents.Select(agent => SubagentPresentation.Row(agent, now))
            .OrderBy(row => row.Group).ToArray() ?? [];
        SubagentGroup? group = null;
        foreach (var row in rows)
        {
            if (group is not null && group != row.Group) ChatHeaderSubagentMenu.Items.Add(new MenuFlyoutSeparator());
            group = row.Group;
            var current = row.AgentId == MainSubagentView.SelectedAgentId;
            // Ru's menus are text only; the trailing check marks the child on screen.
            var state = row.Elapsed.Length > 0 ? $"{row.Status} · {row.Elapsed}" : row.Status;
            var item = new ToggleMenuFlyoutItem
            {
                Text = $"{row.Title} · {state}",
                IsChecked = current,
                Tag = row.AgentId,
            };
            AutomationProperties.SetName(item, row.AutomationLabel + (current ? ", current" : ""));
            item.Click += OnChatHeaderSubagentItemClick;
            ChatHeaderSubagentMenu.Items.Add(item);
        }
        if (rows.Length == 0)
            ChatHeaderSubagentMenu.Items.Add(new MenuFlyoutItem { Text = "No subagents yet", IsEnabled = false });
    }

    private void OnChatHeaderSubagentItemClick(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleMenuFlyoutItem { Tag: string agentId }) return;
        if (agentId != MainSubagentView.SelectedAgentId) _ = MainSubagentView.OpenAgentAsync(agentId);
    }
}
