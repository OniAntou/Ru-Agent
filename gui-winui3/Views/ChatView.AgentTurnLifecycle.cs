using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Dispatching;
using Windows.Foundation;
using RuAgent.Client;
using RuAgent.Protocol.Harness;
using RuApp.Controls;
using RuApp.Models;
using RuApp.Services;
using RuApp.ViewModels;
using Windows.Storage.Streams;
using System.IO;

namespace RuApp.Views
{
    public sealed partial class ChatView
    {
        private void BeginAcceptedAgentTurn(
            string sessionId,
            string text,
            List<ImageAttachmentItem>? attachments,
            string? displayUserText,
            IReadOnlyList<SessionReferencePresentationSpan>? sessionReferences,
            bool addUserMessage,
            Action? onAccepted)
        {
            if (!string.Equals(_activeSessionId, sessionId, StringComparison.Ordinal))
            {
                return;
            }

            _activeTurnTiming?.MarkRunAccepted();
            StartNewAgentActivityRun();
            BeginAgentReply(text, attachments, displayUserText, addUserMessage, sessionReferences);
            ClearComposerStatus();
            JumpToLatestForNewTurn();
            ScrollChatToBottom();
            AgentStopButton.Visibility = Visibility.Collapsed;
            UpdateSendButtonMode(isAgentRunning: true);
            UpdateAgentInlineState();
            onAccepted?.Invoke();
        }

        private void BeginAgentReply(string text, List<ImageAttachmentItem>? attachments = null, string? displayUserText = null,
            bool addUserMessage = true, IReadOnlyList<SessionReferencePresentationSpan>? sessionReferences = null)
        {
            _activeAgentRunId = null;
            // CurrentRun can request trust before the accepted-turn callback
            // reaches this method. Only the run/session owner resets its dialog.
            _activeAgentReplyReceived = false;
            _sessionPresentation.BeginTurn();
            _activeAgentUsage = null;
            _replyRenderScheduler.Invalidate();
            _replyTextBase = 0;
            _liveSteerActivityIds.Clear();
            lock (_accumulatorLock)
            {
                _replyAccumulator.Begin(_activeSessionId, _activeSessionId);
            }

            if (addUserMessage)
            {
                Messages.Add(new ChatMessageItem
                {
                    Role = "user",
                    ArrivesLive = true,
                    Content = ChatComposerViewModel.UserMessageContent(displayUserText, text),
                    SessionReferences = sessionReferences ?? [],
                    SessionId = _activeSessionId,
                    Attachments = attachments != null && attachments.Count > 0
                        ? new ObservableCollection<ImageAttachmentItem>(attachments)
                        : new ObservableCollection<ImageAttachmentItem>()
                });
                if (!string.IsNullOrEmpty(_activeSessionId))
                {
                    SessionStarted?.Invoke(this, new SessionStartedEventArgs(
                        _activeSessionId, !string.IsNullOrEmpty(displayUserText) ? displayUserText : text));
                }
            }

            _activeAgentAssistantMessage = new ChatMessageItem
            {
                Role = "assistant",
                Content = string.Empty,
                IsStreaming = true,
                SessionId = _activeSessionId,
                ArrivesLive = true,
            };
            _activeAgentAssistantMessage.AgentActivities = AgentActivities;
            _segmentFrozenLength = 0;
            Messages.Add(_activeAgentAssistantMessage);
        }

        private async Task CompleteActiveAgentTurnAsync(CancellationToken cancellationToken)
        {
            var completion = _sessionPresentation.TryBeginCompletion();
            if (completion is null) return;
            FlushPendingReplyText();
            // Flush any pending coalesced render before completing
            AgentReplySnapshot? pending = _replyRenderScheduler.Flush();
            if (pending != null && _activeAgentAssistantMessage != null)
            {
                if (!Messages.Contains(_activeAgentAssistantMessage))
                {
                    Messages.Add(_activeAgentAssistantMessage);
                }
                ApplyReplyText(_activeAgentAssistantMessage, pending.Text, pending.ResetOffset);
                _activeAgentAssistantMessage.IsStreaming = false;
                _activeAgentAssistantMessage.SettleSegments();
                UpdateLiveTailText(_activeAgentAssistantMessage);
                ScrollChatToBottom();
            }
            else if (_activeAgentAssistantMessage != null)
            {
                _activeAgentAssistantMessage.IsStreaming = false;
                _activeAgentAssistantMessage.SettleSegments();
            }
            ChatMessageItem? placeholder = _activeAgentAssistantMessage;
            var runId = _activeAgentRunId;
            // The view learns a run's id from its reply events, so a run that failed before
            // replying (a quota or payment limit usually fails on the first step) has none
            // here; the controller still holds the run that just ended.
            var endedRunId = runId ?? _agentController?.CurrentRun?.RunId;

            string? latestAssistant = await ReloadSessionHistoryAsync(cancellationToken);
            if (!_sessionPresentation.IsCurrent(completion.Value)
                || !string.Equals(runId, _activeAgentRunId, StringComparison.Ordinal)
                || !ReferenceEquals(placeholder, _activeAgentAssistantMessage)) return;
            if (placeholder is { IsError: false } settledPlaceholder && endedRunId is { Length: > 0 })
            {
                settledPlaceholder.SourceRunId ??= endedRunId;
                TrackCompletedTurnActivitySummary(endedRunId);
            }
            if (latestAssistant is null
                && !_activeAgentReplyReceived
                && placeholder is not null
                && string.IsNullOrWhiteSpace(placeholder.Content)
                && Messages.Contains(placeholder))
            {
                Messages.Remove(placeholder);
            }

            // No run-level failure card is re-appended after a reload. The activity
            // feed is rebuilt from session history, so the settled row that names the
            // failure comes back with everything else; the card used to arrive a
            // second time, below the work it explained.
            _activeAgentAssistantMessage = null;
            _activeAgentRunId = null;
            UpdateAgentInlineState();

            // A message this run never read is retained by the session: it stays above the
            // end of the transcript and the next turn of this chat reads it (ADR 0056).
            RestoreWaitingSteerCopies();
            ShowRetainedSteerNotice();

            // A turn that failed on a limit goes on with the next fallback model first
            // (ADR 0066); that turn's own completion drains the queue.
            if (await TryStartModelFallbackAsync(endedRunId, cancellationToken)) return;

            // Queued turns waited for exactly this moment: the previous turn is over
            // and its transcript is settled, so the next one may start.
            await DrainQueuedTurnsAsync(cancellationToken);
        }

        /// <summary>Settles the reply of a send that failed; returns it when it became an error bubble.</summary>
        private ChatMessageItem? FailActiveAgentReply(Exception exception)
        {
            FlushPendingReplyText();
            AgentReplySnapshot? pending = _replyRenderScheduler.Flush();
            if (pending is not null && _activeAgentAssistantMessage is not null)
            {
                ApplyReplyText(_activeAgentAssistantMessage, pending.Text, pending.ResetOffset);
            }

            bool hasReply = HasRenderedAgentReply();
            _replyRenderScheduler.Invalidate();
            if (_activeAgentAssistantMessage is not null)
            {
                if (!Messages.Contains(_activeAgentAssistantMessage))
                {
                    Messages.Add(_activeAgentAssistantMessage);
                }
                if (!hasReply)
                {
                    _activeAgentAssistantMessage.Content = "Coding Agent could not complete this turn. Please try again later.";
                    UpdateLiveTailText(_activeAgentAssistantMessage);
                }
                _activeAgentAssistantMessage.IsStreaming = false;
                _activeAgentAssistantMessage.SettleSegments();
                _activeAgentAssistantMessage.IsError = !hasReply;
                SyncSegmentErrorState(_activeAgentAssistantMessage);
            }

            var errorBubble = _activeAgentAssistantMessage is { IsError: true } failed ? failed : null;
            _activeAgentAssistantMessage = null;
            _activeAgentRunId = null;
            return errorBubble;
        }

        private void AbandonActiveAgentReply(bool removeUserMessage = false, bool preservePresentation = false)
        {
            _replyRenderScheduler.Invalidate();

            if (removeUserMessage && Messages.Count > 0)
            {
                var last = Messages[^1];
                if (string.Equals(last.Role, "user", StringComparison.Ordinal))
                {
                    Messages.RemoveAt(Messages.Count - 1);
                }
            }

            if (!preservePresentation && _activeAgentAssistantMessage is not null)
            {
                FlushPendingReplyText();
                var abandonedMessage = _activeAgentAssistantMessage;
                abandonedMessage.IsStreaming = false;
                abandonedMessage.SettleSegments();
                if (string.IsNullOrWhiteSpace(abandonedMessage.Content)
                    && Messages.Contains(abandonedMessage))
                {
                    Messages.Remove(abandonedMessage);
                }
            }

            _activeAgentAssistantMessage = null;
            _activeAgentRunId = null;
            _activeAgentReplyReceived = false;
            _sessionPresentation.BeginTurn();
        }
    }
}
