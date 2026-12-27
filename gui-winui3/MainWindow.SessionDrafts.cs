using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using RuApp.Services;
using RuApp.Views;

namespace RuApp;

public sealed partial class MainWindow
{
    private void LeaveChatSession() => Sidebar.LeaveChat();

    /// <summary>
    /// Creates a session in a workspace and opens it as a draft in the chat view. Returns true
    /// when the draft is the chat now on screen, so a caller can put something in its composer;
    /// false when creation failed or a newer navigation took over.
    /// </summary>
    private async Task<bool> CreateDraftSessionAsync(string? workspaceKey, string? workspacePath)
    {
        if (_apiService is null || _chatView is null) return false;
        var openBefore = Sidebar.ActiveSessionId;
        // A new draft leaves the open chat: check its composer draft can be kept
        // before creating a session or replacing an unstarted draft. OpenSessionAsync
        // checks again after detaching the run.
        if (Sidebar.WouldCreateNewDraft(workspaceKey) && !_chatView.CanRetainComposerDraftForSwitch())
        {
            return false;
        }

        var openBeforeRow = openBefore is null
            ? null
            : Sidebar.Sessions.FirstOrDefault(session => session.Id == openBefore);
        var session = await Sidebar.CreateDraftAsync(workspaceKey, workspacePath);
        // A late create must not take over a newer create or session selection.
        if (_closed || session is null) return false;
        if (string.Equals(session.Id, openBefore, StringComparison.OrdinalIgnoreCase))
        {
            // The open chat is already an empty draft: keep it and its composer, just go there.
            if (!ReferenceEquals(ContentFrame.Content, _chatView) || Shell.IsSettingsOpen)
                OnNavClick(NavChat, new RoutedEventArgs());
            _chatView.FocusComposer();
            return true;
        }

        var workspace = new SessionWorkspaceRequest(workspacePath);
        // Staying on chat should not restart navigation's model/catalog refreshes.
        if (!ReferenceEquals(ContentFrame.Content, _chatView) || Shell.IsSettingsOpen)
            OnNavClick(NavChat, new RoutedEventArgs());
        bool opened = await _chatView.OpenSessionAsync(
            session.Id,
            SessionDraftPresentation.PlaceholderTitle,
            isNewSession: true,
            workspace: workspace);
        if (opened) return true;

        // The draft never opened, for example because the open composer draft could not
        // be retained: put the sidebar back on the session still on screen. Selecting it
        // discards the unused draft and restores its workspace group.
        if (string.Equals(Sidebar.ActiveSessionId, session.Id, StringComparison.Ordinal))
        {
            if (openBeforeRow is not null) Sidebar.Select(openBeforeRow);
            else Sidebar.ActivateDrafts(openBefore);
        }
        return false;
    }

    private void OnChatSessionStarted(object? sender, SessionStartedEventArgs e) => Sidebar.MarkStarted(e.SessionId, e.Prompt);
}
