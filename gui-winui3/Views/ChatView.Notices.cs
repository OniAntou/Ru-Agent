using Microsoft.UI.Xaml;
using RuApp.Models;
using RuApp.Services;

namespace RuApp.Views;

/// <summary>
/// App and composer messages in the transcript. They used to share one status line above
/// the composer, where a failure sat apart from the turn it explained; here each one is a
/// row of the conversation where it happened.
/// </summary>
/// <remarks>
/// An empty chat keeps its welcome screen: a message there is one line under the greeting,
/// so a hint does not turn the welcome into a conversation or hide the workspace chip.
/// </remarks>
public sealed partial class ChatView
{
    private readonly ChatNotices _chatNotices = new();
    private string? _failureNoticeRunId;
    private ChatMessageItem? _failureNotice;

    /// <summary>Whether the transcript holds conversation rows rather than only notices.</summary>
    private bool HasConversationRows => ChatNotices.HasConversationRows(Messages);

    private void OnRunPanelLocalStatusShown(string status)
    {
        if (!HasConversationRows)
        {
            ShowWelcomeNotice(status);
            return;
        }

        HideWelcomeNotice();
        if (_chatNotices.PostLocal(Messages, status) is not null) ScrollChatToBottom();
    }

    private void OnRunPanelLocalStatusCleared()
    {
        HideWelcomeNotice();
        _chatNotices.ClearLocal(Messages);
    }

    /// <summary>
    /// A failed run's reason, once per run. A turn whose reply already ended in an error
    /// bubble says it there; otherwise a red notice follows the turn. It is posted again
    /// only when the transcript no longer shows it (the session was reopened).
    /// </summary>
    private void PostRunFailureNotice(string? runId, string status)
    {
        if (string.IsNullOrWhiteSpace(status) || LastTurnEndsInErrorBubble()) return;
        if (string.Equals(_failureNoticeRunId, runId, StringComparison.Ordinal)
            && ChatNotices.IsShown(Messages, _failureNotice))
        {
            return;
        }

        _failureNoticeRunId = runId;
        _failureNotice = _chatNotices.Post(Messages, status, isError: true) ?? _failureNotice;
        ScrollChatToBottom();
    }

    /// <summary>The last turn's reply is a red error bubble (a send that failed in the app).</summary>
    private bool LastTurnEndsInErrorBubble()
    {
        for (var index = Messages.Count - 1; index >= 0; index--)
        {
            var row = Messages[index];
            if (ChatNotices.IsNotice(row)) continue;
            return row.Role == "assistant" && row.IsError;
        }

        return false;
    }

    /// <summary>Takes notices out so a reload can merge persisted rows by position.</summary>
    private void DetachChatNotices() => ChatNotices.Detach(Messages);

    /// <summary>Puts notices back after the rows they followed.</summary>
    private void RestoreChatNotices() => _chatNotices.Restore(Messages);

    /// <summary>The transcript now belongs to another session or a new chat.</summary>
    private void ForgetChatNotices()
    {
        _chatNotices.Clear();
        _failureNoticeRunId = null;
        _failureNotice = null;
        HideWelcomeNotice();
    }

    private void ShowWelcomeNotice(string status)
    {
        if (WelcomeNoticeText is null) return;
        WelcomeNoticeText.Text = status;
        WelcomeNoticeText.Visibility = Visibility.Visible;
    }

    private void HideWelcomeNotice()
    {
        if (WelcomeNoticeText is null) return;
        WelcomeNoticeText.Visibility = Visibility.Collapsed;
        WelcomeNoticeText.Text = string.Empty;
    }
}
