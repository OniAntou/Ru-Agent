using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RuAgent.Protocol;
using RuAgent.Protocol.Harness;
using RuApp.Services;
using RuApp.ViewModels;

namespace RuApp.Views
{
    /// <summary>
    /// Enter while a run is working (ADR 0056). By default the message, with its files and
    /// images, steers the run: the Host holds it and the model reads it at its next step.
    /// Commands still need a turn. Settings can make Enter queue it as the next turn instead.
    /// </summary>
    /// <remarks>
    /// Presentation follows DeepSeek Harness. A sent steer appears at once as the user's
    /// message at the tail of the chat, drawn exactly like the message it becomes; Ru's work
    /// keeps arriving above it. When the run reads the steer, the waiting message is replaced
    /// by the message at that point: Ru's reply so far ends, the user's message follows, and
    /// Ru continues in a new reply below it. A reload draws the same order. A steer the run
    /// ends without reading (it finished, or the user pressed Stop) is sent as the next turn,
    /// so Stop also works as "send it now".
    /// </remarks>
    public sealed partial class ChatView
    {
        private const string SteerNeedsTurnStatus = "Commands cannot steer a run; queued as the next turn.";
        private const string SteerTooLongWithFilesStatus = "The message and its files are too long to steer the run; queued as the next turn.";
        private const string SteerImagesNotReadyStatus = "An image is still being prepared, so the message was queued as the next turn.";
        private const string SteerReferencesNeedTurnStatus = "Referenced chats are added when a new turn starts, so this message was queued as the next turn.";

        /// <summary>
        /// Messages sent into a run and not yet read by it, scoped to the chat that sent them.
        /// A switch keeps a live run's pending message, but one chat's copy is never shown,
        /// counted or positioned in another chat's transcript.
        /// </summary>
        private readonly WaitingSteerLedger _waitingSteers = new();

        private async Task SteerOrQueueCurrentComposerTurnAsync()
        {
            if (ComposerSendPreferenceStore.Shared.Current.WhileRunning == ComposerWhileRunning.Queue)
            {
                QueueCurrentComposerTurn();
                return;
            }

            var controller = _agentController;
            var sent = Composer.TakeSnapshot(ChatInputTextBox?.Text ?? string.Empty);
            var text = sent.Text;
            if (controller is null || sent.IsEmpty)
            {
                QueueCurrentComposerTurn();
                return;
            }

            // The Host reads @session mentions only when a new run starts (ADR 0071); a steer
            // is never resolved. Keep the attached chats and hand the message over as the next turn.
            if (sent.HasReferences)
            {
                if (QueueCurrentComposerTurn()) ShowAgentInlineStatus(SteerReferencesNeedTurnStatus);
                return;
            }

            // Text and code files travel inside the prompt text and images beside it, as they
            // do for a turn, so a steer carries whatever a turn can. Commands need a turn.
            if (text.StartsWith('/'))
            {
                if (QueueCurrentComposerTurn()) ShowAgentInlineStatus(SteerNeedsTurnStatus);
                return;
            }

            // No attachments answers true with a null payload list: a plain message must steer.
            if (!ChatComposerViewModel.TryBuildImagePayloads(sent.Attachments, out var imagePayloads)
                || imagePayloads is { Count: > AgentSteerLimits.MaxImages })
            {
                if (QueueCurrentComposerTurn()) ShowAgentInlineStatus(SteerImagesNotReadyStatus);
                return;
            }

            var steerText = ChatComposerViewModel.BuildEffectivePrompt(text, sent.Attachments);
            if (string.IsNullOrWhiteSpace(steerText) && imagePayloads is not { Count: > 0 })
            {
                // Nothing the run could read (a file with no text yet): it needs a turn.
                QueueCurrentComposerTurn();
                return;
            }

            if (steerText.Length > AgentSteerLimits.MaxCharacters)
            {
                if (sent.Attachments.Count > 0)
                {
                    if (QueueCurrentComposerTurn()) ShowAgentInlineStatus(SteerTooLongWithFilesStatus);
                    return;
                }

                ShowAgentInlineStatus($"A message to a working run is at most {AgentSteerLimits.MaxCharacters:N0} characters. Shorten it, or press Stop and send it as a new turn.");
                return;
            }

            // The Host stores a steer as UTF-8 text bounded by bytes as well as characters;
            // refusing here keeps a large non-ASCII message out of a failed POST.
            if (System.Text.Encoding.UTF8.GetByteCount(steerText) > AgentSteerLimits.MaxBytes)
            {
                if (sent.Attachments.Count > 0)
                {
                    if (QueueCurrentComposerTurn()) ShowAgentInlineStatus(SteerTooLongWithFilesStatus);
                    return;
                }

                ShowAgentInlineStatus($"A message to a working run is at most {AgentSteerLimits.MaxBytes:N0} UTF-8 bytes. Shorten it, or press Stop and send it as a new turn.");
                return;
            }

            // Cleared before the request so a second Enter cannot send it twice; every
            // outcome other than a sent steer puts the text and its files back. The chat
            // and its open generation are captured as well: the POST can be overtaken by
            // navigation, and the helpers below belong to whichever chat is open then.
            var sessionId = _activeSessionId;
            var sessionGeneration = _sessionOpenGeneration;
            Composer.ClearAfterSend(sessionId);
            AgentSteerOutcome outcome;
            try
            {
                outcome = await controller.SteerAsync(steerText, imagePayloads, CancellationToken.None);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                GuiDiagnosticWriter.AppendTraceLine($"[ChatView] steer failed: {ex.GetType().Name}");
                outcome = new AgentSteerOutcome(AgentSteerAttempt.Refused, "steer_failed");
            }

            // A retried POST can answer "delivered" after the live feed already drew the
            // same delivery: that copy owns the message, and the answer must not draw it
            // (or split the reply) a second time.
            string? deliveredActivityId = DeliveredSteerActivityId(outcome);
            bool deliveryAlreadyShown = deliveredActivityId is not null
                && _liveSteerActivityIds.Contains(deliveredActivityId);
            switch (ChatSteerOutcomePresenter.Resolve(
                sessionId,
                sessionGeneration,
                _activeSessionId,
                _sessionOpenGeneration,
                outcome,
                deliveryAlreadyShown))
            {
                case ChatSteerOutcomeAction.ShowWaiting:
                    ShowWaitingSteer(SteerActivityId(outcome.SteerId!), steerText, sent.Attachments);
                    break;
                case ChatSteerOutcomeAction.ContinueDelivered:
                    // The set is the one record of what has been drawn. Only the call that
                    // records the delivery continues the turn; without a derived id there
                    // is nothing to match, and the message is shown once as before.
                    if (deliveredActivityId is not null && !_liveSteerActivityIds.Add(deliveredActivityId)) break;
                    ContinueTurnAfterSteer(SteerMessage(steerText, sent.Attachments));
                    break;
                case ChatSteerOutcomeAction.RestoreToComposerThenQueue:
                    // The run had just ended: the message and its files are simply the next turn.
                    RestoreUnsentSteer(sessionId, sent);
                    QueueCurrentComposerTurn();
                    break;
                case ChatSteerOutcomeAction.RestoreToComposerThenReport:
                    RestoreUnsentSteer(sessionId, sent);
                    ShowAgentInlineStatus(SteerRefusedStatus(outcome.ErrorCode));
                    break;
                case ChatSteerOutcomeAction.RestoreToDraftSilently:
                    // Another chat is on screen, so its transcript, composer and queue are
                    // not this message's to touch. The text and files wait in the draft of
                    // the chat that sent them; a sent steer is already with the Host.
                    RestoreSteerToDraft(sessionId, sent);
                    break;
            }
        }

        /// <summary>
        /// The delivery activity id a retried POST names when the Host answers that it already
        /// read the steer. Null for any other answer, including one without a usable id.
        /// </summary>
        private static string? DeliveredSteerActivityId(AgentSteerOutcome outcome) =>
            outcome.Attempt == AgentSteerAttempt.Sent
            && string.Equals(outcome.State, AgentSteerLimits.StateDelivered, StringComparison.Ordinal)
            && AgentSteerLimits.IsValidSteerId(outcome.SteerId)
                ? SteerActivityId(outcome.SteerId!)
                : null;

        /// <summary>The id of the activity the Host publishes when the run reads this steer.</summary>
        private static string SteerActivityId(string steerId) =>
            "act_" + steerId[AgentSteerLimits.IdPrefix.Length..] + "_steer";

        /// <summary>
        /// A steer that was not sent goes back to the composer: its files as chips again,
        /// its text in front of anything typed since.
        /// </summary>
        private void RestoreUnsentSteer(string? sessionId, ComposerSnapshot sent)
        {
            Composer.ReturnAttachments(sessionId, ChatInputTextBox?.Text ?? string.Empty, sent.Attachments);
            if (sent.Text.Length > 0) RestoreToComposer(new[] { sent.Text });
        }

        /// <summary>
        /// Keeps a steer whose chat was left while the request was in flight with that chat
        /// alone; nothing is sent again. The message never moves into the chat that replaced
        /// it — it waits where its own chat can show it.
        /// </summary>
        private void RestoreSteerToDraft(string? sessionId, ComposerSnapshot sent)
        {
            if (string.IsNullOrWhiteSpace(sessionId)) return;
            // The sending chat may be back on screen: it was reopened while the request was
            // still in flight. Its draft is only read on open, so leaving the message there
            // would hide it until the next keystroke replaced it. Show it in the live composer
            // instead, ahead of anything typed since; the box's change keeps the draft in step.
            if (string.Equals(sessionId, _activeSessionId, StringComparison.Ordinal))
            {
                RestoreUnsentSteer(sessionId, sent);
                return;
            }

            if (!Composer.ReturnToDraft(sessionId, sent.Text, sent.Attachments, sent.References))
            {
                GuiDiagnosticWriter.AppendTraceLine("[ChatView] a steer's text could not be kept in its session draft.");
            }
        }

        /// <summary>
        /// The user's message a steer becomes: the typed text, with the files it carried shown
        /// as chips rather than as their inlined text. This window's own steer shows its images;
        /// one read from the Host shows how many it carried, as a reopened turn does.
        /// </summary>
        private Models.ChatMessageItem SteerMessage(
            string text, IReadOnlyList<Models.ImageAttachmentItem>? sentAttachments = null, bool sentNow = true)
        {
            var (written, imageCount) = AgentSteerText.Split(text);
            var message = new Models.ChatMessageItem
            {
                Role = "user",
                ArrivesLive = true,
                HasSentTime = sentNow,
                Content = written,
                SessionId = _activeSessionId,
                Attachments = new ObservableCollection<Models.ImageAttachmentItem>(),
            };
            AttachedPromptDisplay.Apply(message);
            var images = sentAttachments?.Where(attachment => attachment.IsImage).ToList() ?? new();
            foreach (var image in images) message.Attachments!.Add(image);
            if (images.Count == 0 && imageCount > 0) message.MissingImageCount = imageCount;
            return message;
        }

        /// <summary>
        /// The user's message at the tail of the chat, waiting for the run to read it. It is
        /// drawn like any message; only its place says it has not been read yet.
        /// </summary>
        private void ShowWaitingSteer(string activityId, string text, IReadOnlyList<Models.ImageAttachmentItem> attachments)
        {
            if (!_liveSteerActivityIds.Add(activityId)) return;
            var waiting = SteerMessage(text, attachments);
            if (!_waitingSteers.TryAdd(_activeSessionId, activityId, waiting)) return;
            Messages.Add(waiting);
            ScrollChatToBottom();
        }

        /// <summary>
        /// The run read a steer: its waiting message moves to this point of the run. A steer
        /// sent from another window appears here directly.
        /// </summary>
        private void OnSteerDelivered(string activityId, string? text)
        {
            if (_waitingSteers.TryTake(activityId, out var waiting) && waiting is not null)
            {
                // The same message, with its file chips, moves to where the run read it.
                Messages.Remove(waiting);
                ContinueTurnAfterSteer(waiting);
                return;
            }

            if (_liveSteerActivityIds.Add(activityId) && !string.IsNullOrWhiteSpace(text))
            {
                // Sent from another window: its images are read back like a reopened chat's.
                var steer = SteerMessage(text, sentNow: false);
                steer.SourceRunId = _agentController?.CurrentRun?.RunId;
                steer.SourceSteerId = ReplayImageAssignment.SteerIdFromActivityId(activityId);
                ContinueTurnAfterSteer(steer);
                HydrateReplayedImages();
            }
        }

        /// <summary>
        /// Shows a read steer the way any message is shown: the user's bubble ends Ru's reply
        /// so far, and what Ru does next continues in a new reply below it, as if the two had
        /// simply kept messaging. The run is the same one; only the transcript splits. Steers
        /// still waiting stay below, at the tail.
        /// </summary>
        private void ContinueTurnAfterSteer(Models.ChatMessageItem steer)
        {
            var before = _activeAgentAssistantMessage;
            if (before is not null && Messages.Contains(before))
            {
                _replyRenderScheduler.ApplyPending();
                FlushPendingReplyText();
                before.AgentActivities = AgentActivities.Count > 0
                    ? new ObservableCollection<Models.AgentActivityItem>(AgentActivities)
                    : null;
                before.ActivitySplitOffsets = before.AgentActivities is { } kept ? TakeSplitOffsetSnapshot(kept) : null;
                before.ContinuesInLaterReply = true;
                before.IsStreaming = false;
                before.SettleSegments();
                UpdateLiveTailText(before);
                _replyTextBase += before.Content?.Length ?? 0;
                // Rows of the earlier reply keep updating through the feed's item map; the
                // live collection now belongs to the reply that follows the message.
                AgentActivities.Clear();
                _activitySplitOffsetById.Clear();
                _segmentFrozenLength = 0;
                if (before.Segments is null && before.AgentActivities is null && string.IsNullOrWhiteSpace(before.Content))
                {
                    Messages.Remove(before);
                }
            }

            AddAboveWaitingSteers(steer);
            // The run's one change card lands on its last reply and covers the replies above.
            var earlier = new List<Models.AgentActivityItem>();
            if (before is not null)
            {
                if (before.EarlierReplyActivities is { } older) earlier.AddRange(older);
                if (before.AgentActivities is { } shownBefore) earlier.AddRange(shownBefore);
            }

            _activeAgentAssistantMessage = new Models.ChatMessageItem
            {
                Role = "assistant",
                Content = string.Empty,
                IsStreaming = true,
                SessionId = _activeSessionId,
                ArrivesLive = true,
                EarlierReplyActivities = earlier.Count > 0 ? earlier : null,
            };
            _activeAgentAssistantMessage.AgentActivities = AgentActivities;
            AddAboveWaitingSteers(_activeAgentAssistantMessage);
            ScrollChatToBottom();
        }

        /// <summary>Messages of the run stay above this chat's steers that are still waiting at the tail.</summary>
        private void AddAboveWaitingSteers(Models.ChatMessageItem item)
        {
            int firstWaiting = _waitingSteers.FirstMessageIndex(Messages, _activeSessionId);
            if (firstWaiting >= 0) Messages.Insert(firstWaiting, item);
            else Messages.Add(item);
        }

        private static string SteerRefusedStatus(string? errorCode) => errorCode switch
        {
            "prompt_blocked_by_hook" => "A prompt hook refused the message. It is back in the box.",
            "steer_queue_full" => $"{AgentSteerLimits.MaxPending} messages are already waiting for this run. Yours is back in the box.",
            _ => "The message could not be sent. It is back in the box.",
        };

        /// <summary>
        /// Puts text back in the composer. Text typed since stays after it, so nothing the
        /// user wrote is overwritten.
        /// </summary>
        private void RestoreToComposer(IReadOnlyList<string> texts)
        {
            if (texts.Count == 0 || ChatInputTextBox is null) return;
            var current = ChatInputTextBox.Text ?? string.Empty;
            var restored = string.Join(Environment.NewLine, texts);
            ChatInputTextBox.Text = string.IsNullOrEmpty(current) ? restored : restored + Environment.NewLine + current;
            ChatInputTextBox.SelectionStart = ChatInputTextBox.Text.Length;
        }

        /// <summary>
        /// A message the run ended without reading survives a closed app or a switched chat: a
        /// reopened chat asks the session for the steers no run has read and draws them at the
        /// tail, exactly like a message sent into a working run. Nothing is sent again — the
        /// session's next run reads them (ADR 0056).
        /// </summary>
        private async Task RestoreRetainedSteersAsync(string sessionId, long generation, CancellationToken cancellationToken)
        {
            if (_apiService is null) return;
            IReadOnlyList<ApiService.RetainedSteerMessage>? retained;
            try
            {
                retained = await _apiService.ListSessionReturnedSteersAsync(sessionId, cancellationToken);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                GuiDiagnosticWriter.AppendTraceLine($"[ChatView] retained steers could not be read: {ex.GetType().Name}");
                return;
            }

            if (retained is null || !IsCurrentOpen(generation)
                || !string.Equals(sessionId, _activeSessionId, StringComparison.Ordinal)) return;

            // The transcript that just loaded owns every steer the run already read: a
            // delivered steer is drawn there as a user message naming its SourceSteerId. A
            // waiting copy of one is therefore stale, and nothing else would ever remove it.
            // A pending steer is in neither the transcript nor the returned list — the Host
            // lists only what a run ended without reading — so it stays recorded: the live
            // run may still read it, and that delivery must keep its own message and chips.
            PruneDeliveredWaitingSteers(sessionId, DeliveredSteerActivityIds());

            if (retained.Count == 0) return;
            foreach (var steer in retained)
            {
                var activityId = SteerActivityId(steer.SteerId);
                if (_waitingSteers.TryGet(sessionId, activityId, out var existing) && existing is not null)
                {
                    // Still unread: keep its copy on screen instead of drawing a second one.
                    if (!Messages.Contains(existing)) Messages.Add(existing);
                    continue;
                }

                var waiting = SteerMessage(steer.Text, sentNow: false);
                waiting.MissingImageCount = steer.ImageCount;
                if (!_waitingSteers.TryAdd(sessionId, activityId, waiting)) continue;
                Messages.Add(waiting);
            }

            ShowRetainedSteerNotice();
            ScrollChatToBottom();
        }

        /// <summary>
        /// Delivery activity ids of the steers the loaded transcript shows as read: replay
        /// splits a delivered steer into the user's message, naming the steer it came from.
        /// </summary>
        private IReadOnlyCollection<string> DeliveredSteerActivityIds() =>
            Messages
                .Where(message => AgentSteerLimits.IsValidSteerId(message.SourceSteerId))
                .Select(message => SteerActivityId(message.SourceSteerId!))
                .ToArray();

        /// <summary>
        /// Drops this chat's waiting copies whose steer the transcript already shows as read.
        /// Everything the transcript does not own — a steer still pending, or one the session
        /// retained — stays: hiding it would hide a message the run may still read. Only the
        /// named chat is touched.
        /// </summary>
        private void PruneDeliveredWaitingSteers(string sessionId, IReadOnlyCollection<string> deliveredActivityIds)
        {
            if (deliveredActivityIds.Count == 0) return;
            var delivered = deliveredActivityIds.ToHashSet(StringComparer.Ordinal);
            var keep = _waitingSteers.ActivityIdsForSession(sessionId)
                .Where(activityId => !delivered.Contains(activityId))
                .ToHashSet(StringComparer.Ordinal);
            _waitingSteers.PruneSession(sessionId, keep);
        }

        /// <summary>
        /// Reconciles the waiting copies a reopened chat kept against the run it just adopted.
        /// The run's own steer list is the truth for a live run: a delivered steer already has
        /// its transcript row, so its waiting copy goes, while a pending one is still this
        /// run's to read and stays. Fail-soft: a list that cannot be read only leaves the
        /// copies to the next transcript reload, and another chat's entries are never touched.
        /// </summary>
        private async Task ReconcileAdoptedRunSteersAsync(
            string sessionId,
            string runId,
            long generation,
            CancellationToken cancellationToken)
        {
            var controller = _agentController;
            if (controller is null
                || !IsCurrentOpen(generation)
                || !string.Equals(sessionId, _activeSessionId, StringComparison.Ordinal)
                || controller.CurrentRun is not { } adopted
                || !string.Equals(adopted.RunId, runId, StringComparison.Ordinal)
                || !string.Equals(adopted.SessionId, sessionId, StringComparison.Ordinal))
            {
                return;
            }

            AgentSteerListResponse steers;
            try
            {
                steers = await controller.ListSteersAsync(runId, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                GuiDiagnosticWriter.AppendTraceLine($"[ChatView] adopted run's steers could not be read: {ex.GetType().Name}");
                return;
            }

            // The open may have been superseded while the read was in flight, and only the
            // run this chat adopted says anything about its waiting copies.
            if (!IsCurrentOpen(generation)
                || !string.Equals(sessionId, _activeSessionId, StringComparison.Ordinal)
                || !ReferenceEquals(controller, _agentController))
            {
                return;
            }

            var current = _agentController?.CurrentRun;
            if (current is null
                || !string.Equals(current.RunId, runId, StringComparison.Ordinal)
                || !string.Equals(current.SessionId, sessionId, StringComparison.Ordinal))
            {
                return;
            }

            var delivered = steers.Steers
                .Where(steer => string.Equals(steer.State, AgentSteerLimits.StateDelivered, StringComparison.Ordinal)
                    && AgentSteerLimits.IsValidSteerId(steer.SteerId))
                .Select(steer => SteerActivityId(steer.SteerId))
                .ToArray();
            PruneDeliveredWaitingSteers(sessionId, delivered);

            // The transcript that just loaded has no row for a steer this run has not read yet.
            // The run's list names each pending steer, so the copy kept for it belongs at the
            // tail again: the run may read it at its next step.
            foreach (var steer in steers.Steers)
            {
                if (!string.Equals(steer.State, AgentSteerLimits.StatePending, StringComparison.Ordinal)
                    || !AgentSteerLimits.IsValidSteerId(steer.SteerId)
                    || !_waitingSteers.TryGet(sessionId, SteerActivityId(steer.SteerId), out var waiting)
                    || waiting is null
                    || Messages.Contains(waiting))
                {
                    continue;
                }

                // The copy counts as drawn, as the live send recorded it, so a repeated
                // delivery frame cannot draw the message a second time.
                _liveSteerActivityIds.Add(SteerActivityId(steer.SteerId));
                Messages.Add(waiting);
            }
        }

        /// <summary>
        /// A message the run ended without reading is retained by the session, so it stays at
        /// the tail of the chat until the next run of this chat reads it (ADR 0056). The
        /// transcript reload that ends a turn drops rows that are not in history yet; this
        /// puts the waiting copies back so the user keeps seeing what they wrote.
        /// </summary>
        private void RestoreWaitingSteerCopies()
        {
            // Only this chat's copies: another chat's message is not part of the transcript
            // this turn ended in.
            foreach (var waiting in _waitingSteers.ForSession(_activeSessionId))
            {
                if (!Messages.Contains(waiting)) Messages.Add(waiting);
            }
        }

        /// <summary>
        /// Says a message was not read, so nobody wonders why it went unanswered: the next
        /// message they send in this chat brings it to Ru.
        /// </summary>
        private void ShowRetainedSteerNotice()
        {
            var unread = _waitingSteers.CountForSession(_activeSessionId);
            if (unread == 0) return;
            ShowAgentInlineStatus(unread == 1
                ? "Ru did not read your message · it will be sent with your next message."
                : $"{unread} messages Ru did not read will be sent with your next message.");
        }
    }
}
