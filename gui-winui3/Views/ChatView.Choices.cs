using System;
using System.Linq;
using RuApp.Controls;
using RuApp.Models;
using RuApp.Services;

namespace RuApp.Views
{
    /// <summary>
    /// A clicked suggested reply is the user's own message (ADR 0065): it goes through the
    /// composer exactly as if typed, so it steers or queues during a run like any other, and
    /// it never answers an approval, trust or question card.
    /// </summary>
    public sealed partial class ChatView
    {
        private const string ChoiceNeedsEmptyComposerStatus = "Send or clear your draft first, then choose a suggested reply.";

        private async void OnReplyChoiceSelected(object? sender, ReplyChoiceEventArgs e)
        {
            if (sender is not MarkdownBlock block || _isSessionHistoryLoading || ChatInputTextBox is null) return;
            var message = block.Tag as ChatMessageItem
                ?? Messages.FirstOrDefault(item => block.Tag is TextSegment segment && item.Segments?.Contains(segment) == true);
            if (message is not { ChoicesOpen: true }) return;

            // The draft and its files are the user's; a click must not send or replace them.
            if (!string.IsNullOrWhiteSpace(ChatInputTextBox.Text) || Composer.Attachments.Count > 0)
            {
                ShowAgentInlineStatus(ChoiceNeedsEmptyComposerStatus);
                return;
            }

            message.ChoiceSent = true;
            try
            {
                ChatInputTextBox.Text = e.Label;
                if (_isSendButtonInStopMode || IsActiveAgentRunPending()) await SteerOrQueueCurrentComposerTurnAsync();
                else await SendCurrentMessageAsync();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                GuiDiagnosticWriter.AppendTraceLine($"[ChatView] suggested reply failed: {ex.GetType().Name}");
                ShowAgentError(ex);
            }
            finally
            {
                // Still in the composer means it was not sent: take the label back out, so it
                // is not mistaken for a draft, and let the button work again.
                if (string.Equals(ChatInputTextBox.Text, e.Label, StringComparison.Ordinal))
                {
                    Composer.ClearText();
                    message.ChoiceSent = false;
                }
            }
        }
    }
}
