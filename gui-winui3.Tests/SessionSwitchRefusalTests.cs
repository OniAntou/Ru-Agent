using System.Reflection;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

/// <summary>
/// Regression tests for a session switch refused because the composer draft cannot
/// be retained. The sidebar selection and the chat's requested workspace must stay
/// on the session that is still open, and picking the refused row again must retry.
/// </summary>
public sealed class SessionSwitchRefusalTests
{
    [Fact]
    public void A_refused_open_never_moves_the_sidebar_before_the_chat_accepts()
    {
        string mainWindow = GuiSource.ViewText("MainWindow");
        string handler = GuiSource.MethodBody(mainWindow, "HandleSessionSelectionChangedAsync");
        // Reading the row's workspace must not select it; the sidebar only changes
        // when SessionOpened fires after ChatView has accepted the switch.
        Assert.DoesNotContain("SetRequestedWorkspace", handler, StringComparison.Ordinal);
        Assert.DoesNotContain("Sidebar.Select(", handler, StringComparison.Ordinal);
        Assert.Contains("Sidebar.WorkspaceFor(selected)", handler, StringComparison.Ordinal);
        Assert.Contains("bool opened = await _chatView.OpenSessionAsync(", handler, StringComparison.Ordinal);
        Assert.Contains("SessionSwitchRefusal.SelectionToRestore(", handler, StringComparison.Ordinal);
        Assert.Contains("RestoreSidebarSelection(", handler, StringComparison.Ordinal);

        int open = handler.IndexOf("await _chatView.OpenSessionAsync(", StringComparison.Ordinal);
        int restore = handler.IndexOf("RestoreSidebarSelection(", StringComparison.Ordinal);
        Assert.True(restore > open, "the sidebar row is restored only after the open is refused");
        Assert.Contains("Sidebar.Select(opened)", GuiSource.MethodBody(mainWindow, "OnChatSessionOpened"), StringComparison.Ordinal);
    }

    [Fact]
    public void A_refused_open_returns_false_and_only_commits_the_workspace_after_acceptance()
    {
        string open = GuiSource.MethodBody(GuiSource.ViewText("ChatView"), "OpenSessionAsync");
        string chatView = GuiSource.ViewText("ChatView");
        var method = typeof(RuApp.Views.ChatView).GetMethod(
            "OpenSessionAsync",
            BindingFlags.Instance | BindingFlags.Public);
        Assert.NotNull(method);
        Assert.Equal(typeof(Task<bool>), method!.ReturnType);
        Assert.Contains("SessionWorkspaceRequest? workspace = null", chatView, StringComparison.Ordinal);
        int refused = open.IndexOf("if (openedSession is not { } open) return false;", StringComparison.Ordinal);
        int commit = open.IndexOf("if (workspace is not null) SetRequestedWorkspace(workspace.Path, workspace.IsScratch);", StringComparison.Ordinal);
        Assert.True(refused >= 0, "a refused open must return false before touching any chat state");
        Assert.True(commit > refused, "the requested workspace commits only after the open is accepted");
        Assert.Equal(-1, open.IndexOf("return;", StringComparison.Ordinal));
    }

    [Fact]
    public void A_refused_switch_restores_the_previous_row_only_while_it_still_owns_the_selection()
    {
        // The refusal of the row still selected puts the sidebar back on the session
        // that never closed...
        Assert.Equal("old", SessionSwitchRefusal.SelectionToRestore(
            opened: false,
            requestIsLatest: true,
            selectedSessionId: "new",
            currentlySelectedSessionId: "new",
            previousSessionId: "old"));
        // ...including when no session was open before (empty means clear the row).
        Assert.Equal(string.Empty, SessionSwitchRefusal.SelectionToRestore(
            opened: false,
            requestIsLatest: true,
            selectedSessionId: "new",
            currentlySelectedSessionId: "new",
            previousSessionId: null));
        // A newer click already owns the list: an old refusal must not drag it back.
        Assert.Null(SessionSwitchRefusal.SelectionToRestore(
            opened: false,
            requestIsLatest: true,
            selectedSessionId: "old",
            currentlySelectedSessionId: "newer",
            previousSessionId: "old"));
        // A newer request superseded this refusal.
        Assert.Null(SessionSwitchRefusal.SelectionToRestore(
            opened: false,
            requestIsLatest: false,
            selectedSessionId: "new",
            currentlySelectedSessionId: "new",
            previousSessionId: "old"));
        // An accepted switch keeps the new row; there is nothing to restore.
        Assert.Null(SessionSwitchRefusal.SelectionToRestore(
            opened: true,
            requestIsLatest: true,
            selectedSessionId: "new",
            currentlySelectedSessionId: "new",
            previousSessionId: "old"));
    }

    [Fact]
    public void A_refused_palette_open_does_not_select_the_session_or_move_its_workspace()
    {
        string palette = GuiSource.MethodBody(GuiSource.ViewText("MainWindow"), "OpenSessionFromPaletteAsync");
        Assert.DoesNotContain("SetRequestedWorkspace", palette, StringComparison.Ordinal);
        Assert.DoesNotContain("Sidebar.Select(", palette, StringComparison.Ordinal);
        Assert.Contains("Sidebar.WorkspaceFor(session)", palette, StringComparison.Ordinal);
        Assert.Contains("bool opened = await _chatView.OpenSessionAsync(session.Id, session.Title, workspace: workspace);", palette, StringComparison.Ordinal);
        Assert.Contains("if (opened) SyncSidebarSelection(session.Id);", palette, StringComparison.Ordinal);
    }

    [Fact]
    public void A_refused_new_chat_draft_keeps_the_previous_session_and_workspace()
    {
        string create = GuiSource.MethodBody(GuiSource.ViewText("MainWindow"), "CreateDraftSessionAsync");
        // The workspace request waits for acceptance and a new draft is not even created
        // when the open composer draft cannot be retained.
        Assert.DoesNotContain("SetRequestedWorkspace", create, StringComparison.Ordinal);
        Assert.Contains("Sidebar.WouldCreateNewDraft(workspaceKey) && !_chatView.CanRetainComposerDraftForSwitch()", create, StringComparison.Ordinal);
        Assert.Contains("public bool CanRetainComposerDraftForSwitch() => RetainComposerDraft(checkOnly: true);", GuiSource.ViewText("ChatView"), StringComparison.Ordinal);
        Assert.Contains("var workspace = new SessionWorkspaceRequest(workspacePath);", create, StringComparison.Ordinal);
        Assert.Contains("bool opened = await _chatView.OpenSessionAsync(", create, StringComparison.Ordinal);
        Assert.Contains("isNewSession: true", create, StringComparison.Ordinal);
        Assert.Contains("workspace: workspace);", create, StringComparison.Ordinal);
        Assert.Contains("if (opened) return true;", create, StringComparison.Ordinal);
        // A refused draft puts the sidebar back and reports that the draft is not on screen.
        Assert.Contains("Sidebar.Select(openBeforeRow)", create, StringComparison.Ordinal);
        Assert.Contains("Sidebar.ActivateDrafts(openBefore)", create, StringComparison.Ordinal);
        int rollback = create.IndexOf("Sidebar.Select(openBeforeRow)", StringComparison.Ordinal);
        Assert.True(rollback >= 0);
        Assert.Contains("return false;", create[rollback..], StringComparison.Ordinal);
    }
}
