using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using RuApp.Services;

namespace RuApp.Views;

/// <summary>
/// The right side surface's view logic: which host is showing for the active
/// session, how much width the transcript and composer leave for it, the
/// persisted width, and the events the panel control raises. The decisions live
/// in <see cref="AgentSidePanelPolicy"/>; the control only renders. The one
/// exception is the title-bar toggle's state, which MainWindow draws.
/// </summary>
public sealed partial class ChatView
{
    private const double SidePanelMargin = 16;
    private const double SidePanelCardWidth = 280;

    /// <summary>
    /// The side surface only shows when the chat area is at least this wide, so
    /// the transcript, composer and approval card keep a comfortable column
    /// after the surface reserves its space.
    /// </summary>
    private const double SidePanelMinRootWidth = 1120;

    private readonly AgentSidePanelPolicy _sidePanelPolicy = new();
    private readonly SidePanelPreferenceStore _sidePanelWidthStore = new();
    private double _sidePanelWidth;
    private double _sidePanelReserveWidth;

    private void InitializeSidePanel()
    {
        _sidePanelWidth = _sidePanelWidthStore.Load();
        SidePanel.SubagentsChanged += OnSubagentsChanged;
        // A subagent's conversation is drawn with this transcript's own message templates.
        SidePanel.SetSubagentTranscriptTemplates((Microsoft.UI.Xaml.Controls.DataTemplateSelector)Resources["ChatTemplateSelector"]);
        SidePanel.SetSubagentModelCatalog(_subagentModels);
        SidePanel.ExpandRequested += OnSidePanelExpandRequested;
        SidePanel.TabOpenRequested += OnSidePanelTabOpenRequested;
        SidePanel.CollapseRequested += OnSidePanelCollapseRequested;
        SidePanel.FullscreenToggleRequested += OnSidePanelFullscreenToggleRequested;
        SidePanel.TabActivated += OnSidePanelTabActivated;
        SidePanel.TabClosed += OnSidePanelTabClosed;
        SidePanel.TabMoved += OnSidePanelTabMoved;
        SidePanel.TaskStopRequested += OnSidePanelTaskStopRequested;
        SidePanel.TaskOutputRequested += OnSidePanelTaskOutputRequested;
        SidePanel.TasksRefreshRequested += OnSidePanelTasksRefreshRequested;
        SidePanel.WidthChanged += OnSidePanelWidthChanged;
        SidePanel.WidthCommitted += OnSidePanelWidthCommitted;
        SidePanel.SetPreviewOcclusion(() => ApprovalPanel.IsShown || QuestionPanel.IsShown || TrustPanel.IsShown);
        InitializeMainSubagentView();
    }

    /// <summary>Hides or restores the whole surface; the title-bar toggle's action.</summary>
    public void ToggleSidePanel()
    {
        if (!CanShowSidePanel() && !_changesPanelExplicitlyOpened)
        {
            return;
        }

        _sidePanelPolicy.ToggleVisibility(_activeSessionId);
        ApplySidePanelState();
    }

    /// <summary>Drops a deleted session's surface state.</summary>
    public void ForgetSidePanelState(string sessionId) => _sidePanelPolicy.Remove(sessionId);

    /// <summary>
    /// Opens a workspace-local Markdown link in the read-only preview. The
    /// resolver rejects anything outside the open workspace; the preview repeats
    /// the bounds, hidden-path and reparse checks before reading a byte.
    /// </summary>
    public async Task OpenMarkdownLinkAsync(string target)
    {
        try
        {
            string? path = MarkdownLinkResolver.ResolveLocalFile(_agentWorkspace, target);
            if (path is null)
            {
                return;
            }

            await SidePanel.OpenPreviewAsync(_agentWorkspace, path);
        }
        catch (Exception error)
        {
            GuiDiagnosticWriter.AppendTraceLine($"[ChatView] Markdown link preview failed: {error.GetType().Name}");
            ShowAgentInlineStatus("Could not open that file in the preview.");
        }
    }

    /// <summary>
    /// Opens a file the agent presented (ADR 0070) in the read-only preview, which repeats the
    /// bounds, hidden-path and reparse checks; a file moved or deleted since is reported missing.
    /// </summary>
    public async Task OpenPresentedFileAsync(string relativePath)
    {
        try
        {
            if (MarkdownLinkResolver.ResolveWorkspaceRelative(_agentWorkspace, relativePath) is not { } path)
            {
                ShowAgentInlineStatus("That file is not in this chat's workspace.");
                return;
            }

            if (!File.Exists(path))
            {
                ShowAgentInlineStatus($"{Path.GetFileName(path)} is no longer there; it may have been moved or deleted.");
                return;
            }

            await SidePanel.OpenPreviewAsync(_agentWorkspace, path);
        }
        catch (Exception error)
        {
            GuiDiagnosticWriter.AppendTraceLine($"[ChatView] Presented file preview failed: {error.GetType().Name}");
            ShowAgentInlineStatus("Could not open that file in the preview.");
        }
    }

    private bool CanShowSidePanel() =>
        RootGrid is not null && HasConversationRows && RootGrid.ActualWidth >= SidePanelMinRootWidth;

    /// <summary>The state the policy wants right now, re-checked after a fade-out.</summary>
    private bool IsSidePanelDesiredVisible() =>
        (CanShowSidePanel() || IsSidePanelOverlay()) && _sidePanelPolicy.GetMode(_activeSessionId) != AgentSidePanelMode.Hidden;

    private void ApplySidePanelState()
    {
        double previousReserve = _sidePanelReserveWidth;
        UpdateSidePanelLayout();
        if (Math.Abs(previousReserve - _sidePanelReserveWidth) > 0.5)
        {
            ApplyInputWidth(refreshSidePanelState: false);
        }
    }

    /// <summary>
    /// The open generation whose outgoing transcript is still on screen. Bound to the
    /// generation so any other activation ends the deferral instead of leaving the
    /// panel unlaid.
    /// </summary>
    private long? _sidePanelLayoutDeferredFor;

    private bool IsSidePanelLayoutDeferred => _sidePanelLayoutDeferredFor == _sessionOpenGeneration;

    private void DeferSidePanelLayout() => _sidePanelLayoutDeferredFor = _sessionOpenGeneration;

    /// <summary>Lays the side panel out for the transcript now on screen.</summary>
    private void EndSidePanelLayoutDeferral()
    {
        if (_sidePanelLayoutDeferredFor is null) return;
        _sidePanelLayoutDeferredFor = null;
        // The exit fade keeps the panel's width reserved until it ends, which would
        // paint the incoming rows narrow and widen them a moment later. The rows were
        // just swapped, so there is nothing to fade from.
        if (SidePanel is not null && SidePanel.Visibility == Visibility.Visible && !IsSidePanelDesiredVisible())
        {
            SidePanel.CancelVisibilityAnimations();
            SidePanel.Visibility = Visibility.Collapsed;
        }
        ApplySidePanelState();
    }

    private void UpdateSidePanelLayout()
    {
        if (SidePanel is null || RootGrid is null || IsSidePanelLayoutDeferred)
        {
            return;
        }

        bool canShow = CanShowSidePanel();
        var mode = _sidePanelPolicy.GetMode(_activeSessionId);
        // A narrow window temporarily suppresses presentation, not the user's
        // selected mode, tab or fullscreen state.

        bool overlay = IsSidePanelOverlay();
        bool isVisible = (canShow || overlay) && mode != AgentSidePanelMode.Hidden;
        SidePanel.SetPreviewVisibility(isVisible);
        bool subagentReaderCoversChat = overlay || (mode == AgentSidePanelMode.Panel
            && _sidePanelPolicy.GetActiveTab(_activeSessionId) is SidePanelTabKind.Subagents or SidePanelTabKind.Preview or SidePanelTabKind.Changes
            && _sidePanelPolicy.IsFullscreen(_activeSessionId));
        // Cover the composer while retaining the main approval/question overlay's priority (20).
        Microsoft.UI.Xaml.Controls.Canvas.SetZIndex(SidePanel, subagentReaderCoversChat ? 10 : 0);
        UpdateSubagentPeek();
        bool wasVisible = SidePanel.Visibility == Visibility.Visible;
        if (isVisible)
        {
            SidePanel.Visibility = Visibility.Visible;
            SidePanel.ApplyState(
                mode,
                _sidePanelPolicy.GetOpenTabs(_activeSessionId),
                _sidePanelPolicy.GetActiveTab(_activeSessionId),
                _sidePanelPolicy.IsFullscreen(_activeSessionId) || overlay,
                _sidePanelWidth,
                SidePanelMaximumWidth());
            SidePanel.SetSubagentOverlay(overlay);
            if (!wasVisible)
            {
                // The control's own entrance only covers a mode *change*, and a
                // re-show after a hide repeats the same mode.
                SidePanel.PlayVisibilityEntrance();
            }
        }
        else if (wasVisible && !SidePanel.IsVisibilityExiting)
        {
            // The fade runs over the space the panel still reserves; the collapse
            // and the column's shift follow it, unless the surface was asked back
            // while it left.
            SidePanel.PlayVisibilityExit(() =>
            {
                if (IsSidePanelDesiredVisible())
                {
                    return;
                }

                SidePanel.Visibility = Visibility.Collapsed;
                ApplySidePanelState();
            });
        }

        // While the fade is in flight the reserve has to stay: the panel is still
        // painted there, so releasing the space early would jump the column under
        // it. The policy already reads Hidden, so the last rendered mode decides.
        _sidePanelReserveWidth = isVisible
            ? ReserveFor(mode)
            : SidePanel.Visibility == Visibility.Visible ? ReserveFor(SidePanel.CurrentMode) : 0;

        bool canToggle = canShow || _changesPanelExplicitlyOpened;
        MainWindow.Instance?.UpdateSidePanelToggleState(canToggle, mode == AgentSidePanelMode.Hidden);
        SidePanelToggleButton.IsEnabled = canToggle;
        string toggleLabel = mode == AgentSidePanelMode.Hidden ? "Show side panel" : "Hide side panel";
        Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(SidePanelToggleButton, toggleLabel);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(SidePanelToggleButton, toggleLabel);
        UpdateTaskRefreshTimer(isVisible);
        RefreshQuotaCard();
    }

    private void OnSidePanelToggleClick(object sender, RoutedEventArgs e) => ToggleSidePanel();

    /// <summary>How wide the docked panel may grow in this window; the one source for the panel and the reserve.</summary>
    private double SidePanelMaximumWidth() => AgentSidePanelPolicy.MaximumWidthFor(RootGrid?.ActualWidth ?? 0);

    private double ReserveFor(AgentSidePanelMode mode) =>
        mode switch
        {
            AgentSidePanelMode.Card => EffectiveSidePanelReserve(SidePanelCardWidth),
            AgentSidePanelMode.Panel when _sidePanelPolicy.IsFullscreen(_activeSessionId) || IsSidePanelOverlay() => 0,
            AgentSidePanelMode.Panel => EffectiveSidePanelReserve(
                AgentSidePanelPolicy.ClampWidth(_sidePanelWidth, SidePanelMaximumWidth())),
            _ => 0,
        };

    /// <summary>
    /// How much width the surface needs to reserve: only the shift the centered
    /// column needs to clear the host (plus a breathing gap), so a wide window
    /// keeps the chat column centered instead of pushing it off to one side.
    /// </summary>
    private double EffectiveSidePanelReserve(double hostWidth)
    {
        if (RootGrid is null)
        {
            return 0;
        }

        double panelReserve = hostWidth + SidePanelMargin;
        double fullColumn = Math.Min(
            ConversationWidthState.Instance.ComposerWidth,
            RootGrid.ActualWidth - HorizontalInsetFor(RootGrid.ActualWidth));
        double columnRight = (RootGrid.ActualWidth + fullColumn) / 2;
        double panelLeft = RootGrid.ActualWidth - panelReserve;
        double overlap = columnRight + 16 - panelLeft;
        return overlap <= 0 ? 0 : Math.Min(panelReserve, overlap * 2);
    }

    private void OnSidePanelExpandRequested(object? sender, EventArgs e)
    {
        _sidePanelPolicy.ExpandToPanel(_activeSessionId);
        ApplySidePanelState();
        _ = RefreshAgentTasksAsync();
    }

    private void OnSidePanelTabOpenRequested(object? sender, SidePanelTabKind kind)
    {
        if (kind == SidePanelTabKind.Changes)
        {
            ClearChangeNavigation();
            RefreshSidePanelEdits();
        }
        OpenSidePanelTab(kind);
    }

    private void OpenSidePanelTab(SidePanelTabKind kind)
    {
        _sidePanelPolicy.OpenTab(_activeSessionId, kind);
        _sidePanelPolicy.ExpandToPanel(_activeSessionId);
        ApplySidePanelState();
        if (kind == SidePanelTabKind.Tasks)
        {
            _ = RefreshAgentTasksAsync();
        }
    }

    private void OnSidePanelCollapseRequested(object? sender, EventArgs e)
    {
        _sidePanelPolicy.CollapseToCard(_activeSessionId);
        ApplySidePanelState();
    }

    private void OnSidePanelFullscreenToggleRequested(object? sender, EventArgs e)
    {
        _sidePanelPolicy.ToggleFullscreen(_activeSessionId);
        ApplySidePanelState();
    }

    private void OnSidePanelTabActivated(object? sender, SidePanelTabKind kind)
    {
        _sidePanelPolicy.ActivateTab(_activeSessionId, kind);
        ApplySidePanelState();
        if (kind == SidePanelTabKind.Tasks)
        {
            _ = RefreshAgentTasksAsync();
        }
        else if (kind == SidePanelTabKind.Terminal)
        {
            SidePanel.RevealTerminal();
        }
    }

    private void OnSidePanelTabClosed(object? sender, SidePanelTabKind kind)
    {
        if (kind == SidePanelTabKind.Changes)
        {
            ClearChangeNavigation();
            _changesPanelExplicitlyOpened = false;
        }
        if (kind == SidePanelTabKind.Preview) SidePanel.ClearPreview();
        _sidePanelPolicy.CloseTab(_activeSessionId, kind);
        ApplySidePanelState();
    }

    private void OnSidePanelTabMoved(object? sender, SidePanelTabMove move)
    {
        _sidePanelPolicy.MoveTab(_activeSessionId, move.Kind, move.TargetIndex);
        ApplySidePanelState();
    }

    private readonly System.Collections.Generic.HashSet<(string Run, string Execution)> _taskStopsInFlight = new();

    private async void OnSidePanelTaskStopRequested(object? sender, string executionId)
    {
        if (_agentController is null)
        {
            return;
        }

        var runId = ResolveSidePanelTaskRunId();
        if (string.IsNullOrWhiteSpace(runId))
        {
            return;
        }

        var stopKey = (runId, executionId);
        if (!_taskStopsInFlight.Add(stopKey)) return;
        SidePanel.SetTaskStopping(executionId, true);

        long generation = _sessionOpenGeneration;
        var controller = _agentController;
        try
        {
            var result = await controller
                .DispatchCommandAsync(runId, "/tasks kill " + executionId)
                .ConfigureAwait(true);
            if (generation != _sessionOpenGeneration) return;
            if (!string.Equals(result.Status, "succeeded", StringComparison.Ordinal))
            {
                SidePanel.SetTasksStatus($"Could not stop task ({result.Code}). Refresh to check its state.");
                return;
            }
        }
        catch (Exception)
        {
            if (generation != _sessionOpenGeneration) return;
            SidePanel.SetTasksStatus("Stop failed; the host did not answer.");
            return;
        }
        finally
        {
            _taskStopsInFlight.Remove(stopKey);
            SidePanel.SetTaskStopping(executionId, false);
        }

        await RefreshAgentTasksAsync();
    }

    private bool _sidePanelWidthDragging;
    private bool _sidePanelWidthPreviewPending;
    private bool _sidePanelDeferTranscript;

    /// <summary>
    /// The grip reports every pointer move, far faster than frames, so a move only
    /// records the width and queues one pass (<see cref="ApplySidePanelWidthPreview"/>).
    /// The panel's whole layout (tabs, quota card, toggle, timers) waits for the commit
    /// that ends the drag or a keyboard step.
    /// </summary>
    private void OnSidePanelWidthChanged(object? sender, double width)
    {
        if (!_sidePanelWidthDragging) _sidePanelDeferTranscript = ShouldDeferTranscriptReflow();
        _sidePanelWidth = width;
        _sidePanelWidthDragging = true;
        if (_sidePanelWidthPreviewPending) return;
        _sidePanelWidthPreviewPending = true;
        if (!DispatcherQueue.TryEnqueue(ApplySidePanelWidthPreview))
        {
            _sidePanelWidthPreviewPending = false;
            ApplySidePanelState();
        }
    }

    /// <summary>Moves the chat column for the panel's new width: only what depends on the reserve.</summary>
    private void ApplySidePanelWidthPreview()
    {
        _sidePanelWidthPreviewPending = false;
        if (!_sidePanelWidthDragging || SidePanel?.Visibility != Visibility.Visible) return;
        double reserve = ReserveFor(_sidePanelPolicy.GetMode(_activeSessionId));
        if (Math.Abs(reserve - _sidePanelReserveWidth) < 0.5) return;
        _sidePanelReserveWidth = reserve;
        // The column's room changed: a clamped width already previews through
        // OnConversationWidthChanged, so only an unchanged width needs the pass here.
        double before = WidthState.ContentWidth;
        UpdateConversationWidthViewport();
        if (Math.Abs(WidthState.ContentWidth - before) < 0.5) ApplyConversationWidthPreview();
    }

    private void OnSidePanelWidthCommitted(object? sender, double width)
    {
        _sidePanelWidth = width;
        _sidePanelWidthDragging = false;
        _sidePanelDeferTranscript = false;
        _sidePanelWidthStore.TrySave(width);
        // The full layout once: the panel's state, and every realized row, not only those on screen.
        ApplyInputWidth();
    }
}
