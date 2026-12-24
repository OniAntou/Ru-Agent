using System;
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

        _chatView.SetRequestedWorkspace(workspacePath);
        // Staying on chat should not restart navigation's model/catalog refreshes.
        if (!ReferenceEquals(ContentFrame.Content, _chatView) || Shell.IsSettingsOpen)
            OnNavClick(NavChat, new RoutedEventArgs());
        await _chatView.OpenSessionAsync(session.Id, SessionDraftPresentation.PlaceholderTitle, isNewSession: true);
        return true;
    }

    private void OnChatSessionStarted(object? sender, SessionStartedEventArgs e) => Sidebar.MarkStarted(e.SessionId, e.Prompt);
}
