using RuApp.Controls;
using RuApp.Services;

namespace RuApp.Views;

public sealed partial class ChatView
{
    private string? _focusedChangeActivityId;
    private bool _changesPanelExplicitlyOpened;
    // "Show all" lifts the Changes tab's row cap for the session now on screen; a
    // session switch or closing the tab restores the bounded default.
    private bool _showAllChanges;

    private void OnTurnChangesRequested(object? sender, TurnChangesRequestedEventArgs args)
    {
        var owner = args.Message;
        if (_isSessionHistoryLoading || !Messages.Contains(owner)
            || !string.Equals(owner.SessionId, _activeSessionId, StringComparison.Ordinal)) return;
        var summary = TurnChangesProjection.ForMessage(owner);
        if (summary.Files.Count == 0) return;

        _focusedChangeActivityId = summary.Files.FirstOrDefault(file =>
            string.Equals(file.Path, args.FilePath, StringComparison.OrdinalIgnoreCase))?.Edits.LastOrDefault()?.ActivityId;
        _changesPanelExplicitlyOpened = true;
        _sidePanelEditsDirty = true;
        RefreshSidePanelEdits();
        OpenSidePanelTab(SidePanelTabKind.Changes);
        SidePanel.RevealChange(_focusedChangeActivityId);
    }

    private void ClearChangeNavigation()
    {
        // Clearing an absent focus changes neither the rows nor their order; forcing
        // a refresh there projected the whole session on every Changes-tab open.
        bool hadFocusedChange = _focusedChangeActivityId is not null;
        _focusedChangeActivityId = null;
        if (hadFocusedChange) _sidePanelEditsDirty = true;
        SidePanel.RevealChange(null);
    }

    private bool IsTurnChangesOverlay() => _changesPanelExplicitlyOpened && RootGrid is not null
        && HasConversationRows && RootGrid.ActualWidth < SidePanelMinRootWidth
        && _sidePanelPolicy.GetMode(_activeSessionId) == AgentSidePanelMode.Panel
        && _sidePanelPolicy.GetActiveTab(_activeSessionId) == SidePanelTabKind.Changes;

    private bool IsSidePanelOverlay() => IsSubagentOverlay() || IsTurnChangesOverlay();

    /// <summary>
    /// The Changes tab asked to show every changed file: re-project the session
    /// without the bounded row cap. The default cap stays for every other refresh.
    /// </summary>
    private void OnShowAllChangesRequested(object? sender, EventArgs e)
    {
        if (_showAllChanges) return;
        _showAllChanges = true;
        _sidePanelEditsDirty = true;
        RefreshSidePanelEdits();
    }
}
