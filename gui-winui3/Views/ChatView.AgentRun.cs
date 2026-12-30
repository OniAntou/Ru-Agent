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
        private long _agentTurnGeneration;
        private CancellationTokenSource? _submissionCancellation;
        private TaskCompletionSource? _submissionSettled;

        /// <summary>The run panel's state: status line, Stop, send face, approval, question, trust guard.</summary>
        public AgentRunPanelViewModel RunPanel { get; } = new();

        private void ShowAgentInlineStatus(string status) => RunPanel.ShowLocalStatus(status);

        /// <summary>
        /// Drops local feedback so only actionable run status can remain. Without this a
        /// transient message ("Submitting approval…") outlives the moment it described.
        /// </summary>
        private void ClearComposerStatus()
        {
            RunPanel.ClearLocalStatus();
            UpdateAgentInlineState();
        }

        private bool _isSendButtonInStopMode => RunPanel.IsRunning;

        // The markup binds its initial send face to these, so the XAML and the runtime
        // assignment below read the same vocabulary instead of holding two copies.
        public string SendFaceGlyph => AgentComposerPresentation.SendGlyph;

        public string SendFaceName => AgentComposerPresentation.SendName;

        public AgentPermissionPreset CurrentAgentPreset => Presets.Preset;

        public void SetAgentPreset(AgentPermissionPreset preset)
        {
            if (preset != AgentPermissionPreset.FullAccess)
            {
                // Leaving Full Access drops this open session's confirmation, so
                // choosing it again later asks before committing the elevation.
                _fullAccessConfirmation.Clear();
            }

            Presets.Choose(preset);
            UpdateAgentInlineState();
        }

        private void UpdateSendButtonMode(bool isAgentRunning) => RunPanel.SetRunning(isAgentRunning);

        private void OnRunPanelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(AgentRunPanelViewModel.IsRunning):
                    ApplySendFace();
                    UpdateQueuedTurnsPanel();
                    break;
                case nameof(AgentRunPanelViewModel.IsStopVisible):
                    // Messages go to the transcript (ChatView.Notices); the row above the
                    // composer only holds Stop.
                    AgentStopButton.Visibility = RunPanel.IsStopVisible ? Visibility.Visible : Visibility.Collapsed;
                    Services.UiMotion.SetVisible(AgentInlinePanel, RunPanel.IsStopVisible);
                    break;
                case nameof(AgentRunPanelViewModel.IsInteractionEnabled):
                    ApprovalPanel.SetDecisionEnabled(RunPanel.IsInteractionEnabled);
                    QuestionPanel.SetSubmitEnabled(RunPanel.IsInteractionEnabled);
                    AgentStopButton.IsEnabled = RunPanel.IsInteractionEnabled;
                    break;
                case nameof(AgentRunPanelViewModel.Approval):
                    if (RunPanel.Approval is { } approval)
                    {
                        // The card lives under the chat: a subagent in the main view gives way to it.
                        CloseMainSubagent();
                        ApprovalPanel.Show(
                            approval.Summary,
                            approval.TerminalCommand,
                            approval.CanAllowSessionDirectory,
                            approval.CanRememberAllowAlways,
                            approval.CanRememberForSession);
                    }
                    else
                    {
                        ApprovalPanel.Hide(handOff: PromptSlotIsTaken);
                    }

                    ApplyTodoShelfForPromptCard();
                    break;
                case nameof(AgentRunPanelViewModel.Question):
                    if (RunPanel.Question is { } question)
                    {
                        CloseMainSubagent();
                        QuestionPanel.Show(question.InputId, question.Question, question.Options);
                    }
                    else
                    {
                        QuestionPanel.Hide(handOff: PromptSlotIsTaken);
                    }

                    ApplyTodoShelfForPromptCard();
                    break;
            }
        }

        /// <summary>
        /// Keep the visible face in sync with the action a click will perform.
        /// A delayed glyph swap can still look like Send while the button stops a run.
        /// </summary>
        private void ApplySendFace()
        {
            if (SendButton is null) return;
            AutomationProperties.SetName(SendButton, RunPanel.SendName);
            RunPanel.SetWhileRunning(ComposerSendPreferenceStore.Shared.Current.WhileRunning);
            if (ChatInputTextBox is not null) ChatInputTextBox.PlaceholderText = RunPanel.ComposerPlaceholder;
            if (SendButtonIcon is null) return;

            SendButtonIcon.Glyph = RunPanel.SendGlyph;
            SendButtonIcon.Margin = RunPanel.IsRunning ? new Thickness(0) : new Thickness(-1, 1, 0, 0);
            if (Application.Current.Resources.TryGetValue("RuOnAccentBrush", out var onAccent) && onAccent is Brush onAccentBrush)
            {
                SendButtonIcon.Foreground = onAccentBrush;
            }
        }

        /// <summary>Approval arrives via SSE while the user may be scrolled up; put the keyboard on it once.</summary>
        private void OnRunPanelApprovalArrived() => ApprovalPanel.FocusDecision();

        private void OnRunPanelQuestionArrived()
        {
            // FocusAnswer only when the composer is not holding a steer being
            // typed: taking the keyboard here would route the next keystrokes
            // into the answer box. Otherwise the card appears and its polite
            // live region announces the question where the keyboard already is.
            bool composerFocused = ChatInputTextBox is not null
                && ReferenceEquals(FocusManager.GetFocusedElement(XamlRoot), ChatInputTextBox);
            if (QuestionFocusPolicy.ShouldFocusAnswer(composerFocused, ChatInputTextBox?.Text))
            {
                QuestionPanel.FocusAnswer();
            }
        }

        private void OnRunPanelTrustPromptRequested() => ShowWorkspaceTrustCardAsync();

        private void UpdateAgentInlineState()
        {
            // Read surfaces retain this session's last root after Stop releases the controller.
            if (_agentController?.CurrentRun is { } presented && presented.SessionId == _activeSessionId)
                _sidePanelTasksRunId = presented.RunId;
            SidePanel.BindSubagents(_agentController?.SubagentClient, ResolveSidePanelTaskRunId());
            CloseMainSubagentIfRootChanged();
            RunPanel.ForgetTrustIfRunChanged(
                _agentController, _agentController?.CurrentRun?.RunId, _agentController?.CurrentRun?.SessionId, _activeSessionId);
            // The card is a prompt for one run: when that run no longer waits for trust, or the
            // guard moved on, the card goes away without a decision.
            if (_trustCardWait is not null
                && (!RunPanel.IsTrustPromptOpen || _agentController?.NeedsWorkspaceTrust != true))
            {
                DismissWorkspaceTrustCard();
            }
            bool agentBusy = AgentRunActivityPolicy.Evaluate(SnapshotRunActivity()).IsSessionBusy;
            if (_agentBusySeen && !agentBusy)
            {
                SettleAgentActivitiesAfterRun();
            }

            _agentBusySeen = agentBusy;

            // The rules live in AgentInlinePanelPolicy and the state around them in
            // RunPanel; this method only projects the controller into them.
            var controller = _agentController;
            var hasController = controller is not null;
            bool runBelongsToAnotherSession = controller?.CurrentRun is { } currentRun
                && !string.Equals(currentRun.SessionId, _activeSessionId, StringComparison.Ordinal);
            bool keepTerminalFailureVisible = hasController
                && AgentFailurePresentation.ShouldKeepVisible(
                    controller!.CurrentRun?.Status,
                    ResolveFailureReason(controller));
            bool isRunningForStatus = AgentRunActivityPolicy.Evaluate(SnapshotRunActivity()).ShowsStopAffordance;
            string statusText = hasController
                ? AgentFailurePresentation.InlineFailureStatus(
                    controller!.CurrentRun?.Status,
                    ResolveFailureReason(controller),
                    isRunningForStatus,
                    HasRenderedAgentReply(),
                    controller!.CurrentRun?.FailureSite)
                : string.Empty;

            AgentApprovalPrompt? approval = controller is { HasPendingApproval: true }
                ? new AgentApprovalPrompt(
                    controller.PendingApprovalId ?? string.Empty,
                    AgentApprovalSummaryPresentation.Render(controller.PendingApprovalSummary),
                    AgentApprovalPresentation.ResolveTerminalCommand(controller.PendingApprovalCommand, AgentActivities),
                    AgentApprovalPresentation.CanAllowSessionDirectory(controller.PendingApprovalSummary),
                    AgentApprovalPresentation.CanRememberAllowAlways(controller.PendingApprovalSummary),
                    AgentApprovalPresentation.CanRememberForSession(controller.PendingApprovalSummary))
                : null;
            AgentQuestionPrompt? question = controller is { HasPendingInput: true }
                ? new AgentQuestionPrompt(
                    controller.PendingInputId ?? string.Empty,
                    AgentQuestionPresentation.RenderQuestion(controller.PendingInputQuestion),
                    AgentQuestionPresentation.RenderOptions(controller.PendingInputOptions))
                : null;

            if (keepTerminalFailureVisible && !runBelongsToAnotherSession)
            {
                PostRunFailureNotice(controller!.CurrentRun?.RunId, statusText);
            }

            RunPanel.Evaluate(new AgentRunPanelInput(
                new AgentInlinePanelInput(
                    HasController: hasController,
                    RunBelongsToAnotherSession: runBelongsToAnotherSession,
                    IsBusy: controller?.IsBusy == true,
                    CanCancel: controller?.CanCancel == true,
                    HasPendingApproval: controller?.HasPendingApproval == true,
                    HasPendingInput: controller?.HasPendingInput == true,
                    NeedsWorkspaceTrust: controller?.NeedsWorkspaceTrust == true,
                    KeepTerminalFailureVisible: keepTerminalFailureVisible,
                    RunPending: IsActiveAgentRunPending(),
                    StatusText: statusText,
                    InteractionPending: _agentActionPending),
                approval,
                question));

            UpdateSidePanel(RunPanel.IsRunning);

            // A prompt that arrived while the reader scrolled up is brought back into view.
            if (RunPanel.Approval is not null || RunPanel.Question is not null)
            {
                ScrollChatToBottom();
            }
        }

        private readonly Dictionary<string, string> _requestedWorkspaceBySession = new(StringComparer.Ordinal);

        internal const string DeclinedTrustStatus =
            "Not started: the workspace was not trusted. Your message is back in the box.";

        /// <summary>The Host's workspace path for a session, supplied by the shell's session list.</summary>
        public Func<string, string?>? SessionWorkspaceResolver { get; set; }

        private static string ResolveFailureReason(AgentRunController controller)
        {
            // The SSE final_snapshot only carries the bare run status ("failed"),
            // which tells the user nothing. Prefer the durable terminal error
            // code (repeated_tool_call, provider_rate_limited, ...) whenever the
            // stream text is just a bare status word.
            string streamText = controller.StatusText ?? string.Empty;
            string? terminalCode = string.Equals(controller.CurrentRun?.Status, "failed", StringComparison.Ordinal)
                ? controller.CurrentRun?.TerminalErrorCode
                : null;
            if (!string.IsNullOrWhiteSpace(terminalCode) && IsBareRunStatusWord(streamText))
            {
                return terminalCode!;
            }

            return streamText;
        }

        private static bool IsBareRunStatusWord(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return true;
            }

            return text.Trim() is string trimmed
                && (string.Equals(trimmed, "failed", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(trimmed, "completed", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(trimmed, "cancelled", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(trimmed, "interrupted", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(trimmed, "Run ended.", StringComparison.OrdinalIgnoreCase));
        }

        // ── Run activity ───────────────────────────────────────
        // "Is a run in hand for this session?" is one question with one answer, asked
        // by the send guard, the delta gate, the tool-output gate, the inline panel,
        // and the composer mode. It lives in AgentRunActivityPolicy; the view only
        // projects its own state and the controller's into it.
        private AgentRunActivityInput SnapshotRunActivity()
        {
            string? runSessionId = _agentController?.CurrentRun?.SessionId;
            return new AgentRunActivityInput(
                IsSendingTurn: _isSendingUserTurn,
                HasRun: _agentController?.CurrentRun is not null,
                RunSessionId: runSessionId,
                ActiveSessionId: _activeSessionId,
                CanCancel: _agentController?.CanCancel == true,
                HasPendingApproval: _agentController?.HasPendingApproval == true,
                HasPendingInput: _agentController?.HasPendingInput == true,
                NeedsWorkspaceTrust: _agentController?.NeedsWorkspaceTrust == true,
                IsBusy: _agentController?.IsBusy == true);
        }

        /// <summary>
        /// True while this session has a run in hand, including the send window. The
        /// synchronous send guard lives here: entry points (Enter key, Send click) use
        /// this, so a second Enter during the create-run await cannot produce a
        /// duplicate user bubble and a duplicate run.
        /// </summary>
        private bool IsActiveAgentRunPending() =>
            AgentRunActivityPolicy.Evaluate(SnapshotRunActivity()).IsGuarded;

        /// <summary>
        /// Whether a live stream frame belongs in this chat: the controller is busy on
        /// this session, or the view is between tapping Send and the run existing. Every
        /// live-stream gate asks this one question.
        /// </summary>
        private bool HasRunInHand() =>
            AgentRunActivityPolicy.Evaluate(SnapshotRunActivity()) is { IsSessionBusy: true }
                or { Reason: AgentRunActivityReason.Sending };

        /// <summary>
        /// The controller's own view of the run, without the send guard.
        /// SendAgentTurnAsync must use this: it already holds the guard, so asking the
        /// guarded question there would block its own caller.
        /// </summary>
        private bool IsControllerRunPending() =>
            AgentRunActivityPolicy.IsControllerRunPending(SnapshotRunActivity());

        private void ResetAgentState(bool preserveTranscript = false)
        {
            // The trust card belongs to the session on screen; leaving it unanswered.
            DismissWorkspaceTrustCard();
            CancelPreparingSubmission();
            ClearChangeNavigation();
            _changesPanelExplicitlyOpened = false;
            _sidePanelTasksRunId = null;
            SidePanel.ClearPreview();
            _taskObservation.Reset();
            _taskObservationRunId = null;
            RenderTaskObservation();
            SidePanel.BindSubagents(_agentController?.SubagentClient, null);
            CloseMainSubagent();
            _agentTurnGeneration++;
            if (preserveTranscript)
                SuspendAgentFeedUpdates();
            else
                ClearAgentActivities();
            // An opening session keeps the outgoing shelf until its own transcript
            // replaces the rows: hiding it now resized the transcript under the old rows.
            if (!preserveTranscript)
                ClearTodoPanel();
            // The queue belongs to the session that was on screen; a queue that
            // followed the user into another conversation would send a turn into the
            // wrong transcript.
            Composer.Queue.Clear();

            _sessionPresentation.StopMonitoring();
            _sessionHistoryPresenter.SetActionPending(false);
            _isSendingUserTurn = false;
            _activeAgentUsage = null;
            // The preset is deliberately not reset here. It is session-scoped
            // and owned by the user: a Full Access session reopened in the GUI
            // came back Standard, and a Standard one came back Plan, both
            // without a word on screen. The default is already in the field
            // initialiser and the XAML SelectedIndex; these lines only ever
            // narrowed what the user had chosen.
            Presets.ForgetStoredVersion();
            AbandonActiveAgentReply(preservePresentation: preserveTranscript);

            RunPanel.Reset();
        }

        private static string StripDisplayMarkers(string content) => ChatDisplayMarkers.Strip(content);

        private async void OnSendClick(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_isSendButtonInStopMode || IsActiveAgentRunPending())
                {
                    await StopActiveAgentAsync();
                    return;
                }

                await SendCurrentMessageAsync();
            }
            catch (Exception ex)
            {
                GuiDiagnosticWriter.WriteCrashEvent(ex);
                ShowAgentError(ex);
            }
        }

        private void OnRemoveAttachmentClick(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string id)
            {
                var removed = Composer.Attachments.FirstOrDefault(item => item.Id == id);
                Composer.RemoveAttachment(_activeSessionId, ChatInputTextBox.Text, id);
                // A copy staged for this chip alone goes with it; a sent copy stays for the run.
                if (removed is { IsStagedCopy: true, ReferencePath: { } staged }
                    && !Composer.Attachments.Any(item => string.Equals(item.ReferencePath, staged, StringComparison.OrdinalIgnoreCase)))
                {
                    RuAgent.Client.Attachments.AttachmentStaging.TryRemove(staged, _agentWorkspace);
                }
            }
        }
        private async void OnChatInputPreviewKeyDown(object sender, KeyRoutedEventArgs e)
        {
            try
            {
                // Open composer menus own their navigation keys before paste, Escape or send.
                // The @ picker is checked first because it is anchored to the caret and only
                // ever open while its query is being typed; the two never stack.
                if (TryHandleSessionReferenceMenuKey(e))
                {
                    e.Handled = true;
                    return;
                }

                if (TryHandleSlashMenuKey(e))
                {
                    e.Handled = true;
                    return;
                }

                // Backspace or Delete beside an inline chat link detaches the whole link.
                if (TryHandleInlineReferenceRemoval(e))
                {
                    e.Handled = true;
                    return;
                }

                if (e.Key == Windows.System.VirtualKey.V)
                {
                    var ctrlDown = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control)
                        .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
                    if (ctrlDown)
                    {
                        var package = Windows.ApplicationModel.DataTransfer.Clipboard.GetContent();
                        if (package.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.Bitmap)
                            || package.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.StorageItems))
                        {
                            e.Handled = true;
                            await TryPasteImageFromClipboardAsync();
                            return;
                        }
                    }
                }

                if (e.Key == Windows.System.VirtualKey.Escape)
                {
                    if (TryDismissChatOwnedFlyout())
                    {
                        e.Handled = true;
                        return;
                    }

                    // Escape is the one key that belongs to the app rather than to the
                    // text field, so it is the only way out of a run that needs no mouse.
                    // The decision is not made here: an open approval outranks the run, and
                    // that precedence lives in one policy so it can be tested.
                    var escape = AgentRunKeyboardPolicy.Resolve(
                        runInHand: _isSendButtonInStopMode || IsActiveAgentRunPending(),
                        approvalShowing: ApprovalPanel?.IsShown == true,
                        questionShowing: QuestionPanel?.IsShown == true || TrustPanel?.IsShown == true,
                        flyoutShowing: IsChatFlyoutShowing());

                    switch (escape)
                    {
                        case EscapeOutcome.DenyApproval:
                            e.Handled = true;
                            break;
                        // An approval showing with focus in the composer: the panel cannot
                        // see the key, so it is swallowed here rather than falling through
                        // to stop the run. Denying needs the panel's own handler.
                        case EscapeOutcome.StopRun:
                            e.Handled = true;
                            await StopActiveAgentAsync();
                            return;
                        default:
                            // No run, no question: the field keeps Escape, which is what a
                            // single-line box is for.
                            break;
                    }
                }

                if (e.Key == Windows.System.VirtualKey.Enter)
                {
                    var shiftDown = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift)
                        .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
                    if (!shiftDown)
                    {
                        e.Handled = true;
                        if (_isSendButtonInStopMode || IsActiveAgentRunPending())
                        {
                            // A second thought reaches the run in hand: it steers it by
                            // default, or waits as the next turn when Settings says queue.
                            await SteerOrQueueCurrentComposerTurnAsync();
                            return;
                        }
                        await SendCurrentMessageAsync();
                    }
                }
            }
            catch (Exception ex)
            {
                GuiDiagnosticWriter.AppendTraceLine($"Error in OnChatInputPreviewKeyDown: {ex.Message}");
            }
        }

        /// <summary>
        /// Escape anywhere in the chat surface that the composer did not already answer.
        /// </summary>
        /// <remarks>
        /// The composer is a Preview handler, so it sees the key first and marks it
        /// handled; this one only fires when focus is on the transcript, a panel or
        /// anywhere else in the surface. Both resolve the same policy, so Escape means
        /// the same thing whichever of them receives it.
        ///
        /// An open approval is deliberately not answered from here. The panel's own
        /// handler owns that decision, and this handler only sees the case where the
        /// panel is on screen but focus is elsewhere; swallowing the key is the safe
        /// outcome, because the alternative would be stopping the run over a question the
        /// user has not been asked yet.
        /// </remarks>
        private async void OnChatSurfaceKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key != Windows.System.VirtualKey.Escape)
            {
                return;
            }

            if (TryDismissChatOwnedFlyout())
            {
                e.Handled = true;
                return;
            }

            // A subagent in the main view: Escape goes back to the chat, never stops the run.
            if (IsMainSubagentOpen && !IsChatFlyoutShowing())
            {
                e.Handled = true;
                CloseMainSubagent();
                return;
            }

            var escape = AgentRunKeyboardPolicy.Resolve(
                runInHand: _isSendButtonInStopMode || IsActiveAgentRunPending(),
                approvalShowing: ApprovalPanel?.IsShown == true,
                questionShowing: QuestionPanel?.IsShown == true || TrustPanel?.IsShown == true,
                flyoutShowing: IsChatFlyoutShowing());

            if (escape == EscapeOutcome.DenyApproval)
            {
                e.Handled = true;
                return;
            }

            if (escape != EscapeOutcome.StopRun)
            {
                return;
            }

            e.Handled = true;
            try
            {
                await StopActiveAgentAsync();
            }
            catch (Exception ex)
            {
                // The composer handler logs its own failures; this one must not throw out
                // of a key event, or the exception surfaces as an unhandled app crash
                // rather than as a run that did not stop.
                GuiDiagnosticWriter.AppendTraceLine($"Escape failed to stop the run: {ex.Message}");
            }
        }

        private void OnInputDragOver(object sender, DragEventArgs e)
        {
            if (e.DataView.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.StorageItems))
            {
                e.AcceptedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Copy;
                e.DragUIOverride.Caption = "Drop to attach files / images";
                e.DragUIOverride.IsContentVisible = true;
            }
        }

        private async Task SendCurrentMessageAsync()
        {
            if (_isSendingUserTurn || _isSessionHistoryLoading)
            {
                return;
            }

            long submittedGeneration = _agentTurnGeneration;
            CancellationTokenSource? submissionCancellation = null;
            TaskCompletionSource? submissionSettled = null;
            AgentTurnTiming? turnTiming = null;
            try
            {
                // A custom command becomes its prompt before anything reads the draft,
                // so the limit check, the transcript and the Agent all see the same text.
                ExpandCustomCommandInComposer();
                var snapshot = Composer.TakeSnapshot(ChatInputTextBox.Text);
                string text = snapshot.Text;
                var attachments = snapshot.Attachments.ToList();

                if (snapshot.IsEmpty) return;
                if (text.Length == 0 && attachments.Count == 0 && snapshot.HasReferences)
                {
                    ShowAgentInlineStatus("Add a question or instruction for the referenced chats.");
                    return;
                }

                // Each inline title link becomes its canonical @session:<id> mention only here,
                // in place in the sentence, before any inlined document. The text box never held ids.
                string promptText = SessionReferenceComposer.ComposeHostPrompt(snapshot.RawText, snapshot.References).Trim();
                // The Host rejects a prompt over its bound after the run request is
                // already in flight, so check the composed text (typed text, referenced chats
                // and every inlined document) before the composer enters its sending face.
                string effectivePrompt = ChatComposerViewModel.BuildEffectivePrompt(promptText, attachments);
                if (ChatComposerViewModel.PromptLimitStatus(effectivePrompt) is { } promptLimit)
                {
                    ShowAgentInlineStatus(promptLimit);
                    return;
                }

                if (attachments.Count == 0 && text.Trim().Equals("/skills", StringComparison.OrdinalIgnoreCase))
                {
                    Composer.ClearText();
                    CustomizeRequested?.Invoke(this, EventArgs.Empty);
                    return;
                }

                if (TryHandleAdvisorCommand(text, attachments.Count)) return;
                if (TryHandleGoalCommand(text, attachments.Count)) return;

                // The limit is checked before the composer enters its sending face:
                // bailing out after UpdateSendButtonMode(true) leaves the button showing
                // Stop with no run behind it, and the next send starts from a broken state.
                if (ChatAttachmentIntakePresenter.TurnAdmissionStatus(snapshot.ImageCount) is { } admissionStatus)
                {
                    ShowAgentInlineStatus(admissionStatus);
                    return;
                }

                submissionCancellation = new CancellationTokenSource();
                turnTiming = AgentTurnTiming.Start();
                _activeTurnTiming = turnTiming;
                CancelPreparingSubmission();
                _submissionCancellation = submissionCancellation;
                submissionSettled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _submissionSettled = submissionSettled;
                CancellationToken submissionToken = submissionCancellation.Token;
                Task<ChatSubmissionPresenter.RunSubmissionSnapshot?> submissionTask =
                    ChatSubmissionPresenter.CaptureRunSubmissionAsync(
                        () => ModelSelection.TryCaptureRunSelection(out var selection) ? selection : null,
                        () => EnsureAgentSessionAsync(submissionToken, _sessionOpenGeneration),
                        () => _activeSessionId,
                        () => _sessionOpenGeneration,
                        submissionToken);

                _isSendingUserTurn = true;
                UpdateSendButtonMode(isAgentRunning: true);

                var submission = await submissionTask;
                submissionToken.ThrowIfCancellationRequested();
                if (submission is null)
                {
                    ShowAgentInlineStatus("Model selection is still loading. Choose a provider and model before sending.");
                    UpdateSendButtonMode(isAgentRunning: false);
                    return;
                }

                string submittedSessionId = submission.SessionId;
                // Recovery can activate a replacement session while the create retries;
                // the guard and the draft clear both follow that accepted identity.
                var draft = new ChatSubmissionPresenter.SubmissionDraft(
                    submittedSessionId,
                    () => submittedGeneration == _agentTurnGeneration,
                    () => _activeSessionId,
                    () => Composer.IsUnchangedSince(snapshot, ChatInputTextBox.Text),
                    _ => Composer.ClearAfterSend(submittedSessionId, snapshot),
                    sessionId => submittedSessionId = sessionId);
                bool accepted = await ChatSubmissionPresenter.SubmitAsync(
                    onAccepted => SendAgentTurnAsync(
                        effectivePrompt,
                        submissionToken,
                        submission.ProviderSelection,
                        expectedSubmission: submission,
                        attachments: attachments,
                        displayUserText: text,
                        sessionReferences: SessionReferenceDisplay.FromComposerSpans(snapshot.References),
                        onAccepted: onAccepted,
                        onSessionRecovered: draft.RebindSession),
                    draft.TryAccept);
                if (!accepted && submittedGeneration == _agentTurnGeneration)
                {
                    UpdateSendButtonMode(isAgentRunning: false);
                }
            }
            catch (Exception ex)
            {
                if (ex is OperationCanceledException && submissionCancellation?.IsCancellationRequested == true)
                {
                    return;
                }
                if (submittedGeneration == _agentTurnGeneration)
                {
                    ShowAgentError(ex, FailActiveAgentReply(ex));
                }
            }
            finally
            {
                if (submittedGeneration == _agentTurnGeneration)
                {
                    _isSendingUserTurn = false;
                    UpdateAgentInlineState();
                }
                if (submissionCancellation is { } current)
                {
                    if (ReferenceEquals(_submissionCancellation, current))
                    {
                        _submissionCancellation = null;
                    }
                    current.Dispose();
                }
                if (submissionSettled is { } settled)
                {
                    if (ReferenceEquals(_submissionSettled, settled)) _submissionSettled = null;
                    settled.TrySetResult();
                }
                if (ReferenceEquals(_activeTurnTiming, turnTiming)) _activeTurnTiming = null;
            }
        }

        private void CancelPreparingSubmission() => _submissionCancellation?.Cancel();

        /// <summary>
        /// Takes what the composer holds and puts it behind the run in hand. False
        /// means the text stayed where it was: nothing to queue, or the queue is full.
        /// </summary>
        private bool QueueCurrentComposerTurn()
        {
            if (!ModelSelection.TryCaptureRunSelection(out var providerSelection))
            {
                ShowAgentInlineStatus("Model selection is still loading. Choose a provider and model before sending.");
                return false;
            }

            if (ChatInputTextBox is not null) ExpandCustomCommandInComposer();
            var snapshot = Composer.TakeSnapshot(ChatInputTextBox?.Text ?? string.Empty);
            if (snapshot.Text.Length == 0 && snapshot.Attachments.Count == 0 && snapshot.HasReferences)
            {
                ShowAgentInlineStatus("Add a question or instruction for the referenced chats.");
                return false;
            }
            string promptText = SessionReferenceComposer.ComposeHostPrompt(snapshot.RawText, snapshot.References).Trim();
            string effectivePrompt = ChatComposerViewModel.BuildEffectivePrompt(promptText, snapshot.Attachments);
            if (ChatComposerViewModel.PromptLimitStatus(effectivePrompt) is { } promptLimit)
            {
                ShowAgentInlineStatus(promptLimit);
                return false;
            }

            return Composer.QueueCurrent(_activeSessionId, snapshot.RawText, providerSelection);
        }

        /// <summary>
        /// Shows a row's fold chevron while the pointer is on it, or while it holds focus.
        /// </summary>
        /// <remarks>
        /// The chevron says "this line folds", which a reader learns once; after that it is a
        /// column of glyphs down the whole feed. It is collapsed rather than dimmed — a muted
        /// glyph at low opacity is the double dimming the palette rules exist to prevent — and
        /// it sits in a fixed-width box so the label beside it does not jump sideways the
        /// moment the pointer arrives. Focus counts as hovering, because a keyboard reader has
        /// no pointer to reveal it with.
        /// </remarks>
        private void OnActivityTogglePointerEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e) =>
            SetActivityChevronVisible(sender, true);

        private void OnActivityTogglePointerExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            // Moving from the verb onto the subject stays on the same foldable line.
            if (sender is FrameworkElement { Parent: FrameworkElement header } && IsPointerWithin(header, e))
            {
                return;
            }

            SetActivityChevronVisible(sender, false);
        }

        /// <summary>
        /// Folds the row from anywhere on its line. The toggle keeps its own click (and its
        /// keyboard and automation behaviour); a tap on the subject or the numbers after it
        /// flips the same state the toggle is bound to.
        /// </summary>
        private void OnActivityHeaderTapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
        {
            if (sender is not FrameworkElement { DataContext: AgentActivityItem item } header
                || e.OriginalSource is not DependencyObject source
                || IsInsideToggle(source, header))
            {
                return;
            }

            if (item.IsFeedGrouped)
            {
                item.IsFeedGroupExpanded = !item.IsFeedGroupExpanded;
            }
            else if (item.ShowRowDetailToggle)
            {
                item.IsEditPreviewExpanded = !item.IsEditPreviewExpanded;
            }
            else if (item.HasThinkingDetail)
            {
                item.IsThinkingExpanded = !item.IsThinkingExpanded;
            }
            else if (item.Kind == AgentActivityKind.Deliverable && item.RelativePath is { Length: > 0 } presented)
            {
                // A presented file opens in the read-only preview, the path a workspace link takes;
                // it is never launched with its default application (ADR 0070).
                _ = OpenPresentedFileAsync(presented);
            }
            else
            {
                return;
            }

            e.Handled = true;
        }

        /// <summary>
        /// Opens a presented file from the row's focusable Open action. The whole-header pointer
        /// shortcut calls the same preview path; a click on this button is ignored there so the
        /// preview opens once.
        /// </summary>
        private async void OnDeliverableOpenClick(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement { Tag: AgentActivityItem item }
                || item.Kind != AgentActivityKind.Deliverable
                || item.RelativePath is not { Length: > 0 } presented)
            {
                return;
            }

            await OpenPresentedFileAsync(presented);
        }

        private void OnActivityHeaderPointerEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e) =>
            SetHeaderChevronVisible(sender, true);

        private void OnActivityHeaderPointerExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e) =>
            SetHeaderChevronVisible(sender, false);

        private static void SetHeaderChevronVisible(object sender, bool visible)
        {
            if (sender is not Panel header)
            {
                return;
            }

            foreach (var toggle in header.Children.OfType<ToggleButton>())
            {
                // A focused toggle keeps its chevron: focus counts as hovering.
                if (toggle.Visibility == Visibility.Visible
                    && (visible || toggle.FocusState == FocusState.Unfocused))
                {
                    SetActivityChevronVisible(toggle, visible);
                }
            }
        }

        private static bool IsInsideToggle(DependencyObject source, DependencyObject header)
        {
            for (var node = source; node is not null && !ReferenceEquals(node, header); node = VisualTreeHelper.GetParent(node))
            {
                // Includes the delivered-file Open button as well as fold toggles: a click on an
                // inner invoker is its own action and must not also trigger the header tap.
                if (node is ButtonBase)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsPointerWithin(FrameworkElement element, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            var point = e.GetCurrentPoint(element).Position;
            return point.X >= 0 && point.Y >= 0 && point.X < element.ActualWidth && point.Y < element.ActualHeight;
        }

        private void OnActivityToggleGotFocus(object sender, RoutedEventArgs e) =>
            SetActivityChevronVisible(sender, true);

        private void OnActivityToggleLostFocus(object sender, RoutedEventArgs e) =>
            SetActivityChevronVisible(sender, false);

        private static void SetActivityChevronVisible(object sender, bool visible)
        {
            if (sender is not ToggleButton toggle || toggle.Content is not DependencyObject content)
            {
                return;
            }

            // One glyph per toggle header, and it is the only icon in there.
            FontIcon? chevron = EnumerateDescendants(content).OfType<FontIcon>().FirstOrDefault();
            if (chevron is not null)
            {
                chevron.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        /// <summary>
        /// Sends one turn. Returns false when no run was started (a run is still in
        /// hand, or the caller declined Full Access), so a queued turn can be put
        /// back instead of being lost.
        /// </summary>
        private async Task<bool> SendAgentTurnAsync(
            string text,
            CancellationToken cancellationToken,
            CreateRunProviderSelection providerSelection,
            ChatSubmissionPresenter.RunSubmissionSnapshot? expectedSubmission = null,
            bool allowSessionRecovery = true,
            List<ImageAttachmentItem>? attachments = null,
            string? displayUserText = null,
            IReadOnlyList<SessionReferencePresentationSpan>? sessionReferences = null,
            bool addUserMessage = true,
            Action? onAccepted = null,
            string? fallbackOfRunId = null,
            Action<string>? onSessionRecovered = null)
        {
            if (allowSessionRecovery)
            {
                _agentSessionRecovery.Reset();
            }

            if (_agentController is null)
            {
                throw new InvalidOperationException("Agent controller is unavailable.");
            }

            if (_sessionHistoryPresenter.IsRewindInProgress)
            {
                ShowAgentInlineStatus("Wait for the history rewind to finish before sending.");
                return false;
            }

            if (IsControllerRunPending())
            {
                ShowAgentInlineStatus("Coding Agent is already running. Please complete or stop the current turn first.");
                return false;
            }

            await EnsureAgentSessionAsync(cancellationToken, expectedSubmission?.SessionGeneration);
            // The submission owns the view only while the same session generation
            // is open. Claim that ownership before touching session-scoped view
            // state, and check it again after the dialogs/preset round trip below,
            // which can span a navigation.
            string? submittedSessionId = expectedSubmission?.SessionId ?? _activeSessionId;
            long submittedSessionGeneration = _sessionOpenGeneration;
            EnsureSubmissionOwnsView(expectedSubmission, submittedSessionId, cancellationToken);

            // Empty means "no project chosen": the Host allocates a Ru-owned scratch workspace
            // and returns its canonical path with the created run.
            string workspace = AgentWorkspaceSelection.Resolve(_requestedWorkspace, _defaultAgentWorkspace) ?? string.Empty;

            SetAgentWorkspace(workspace, _requestedWorkspaceIsScratch && _requestedWorkspace is not null);
            UpdateChatHeaderWorkspace();
            // The exact folder this run is created for, so the trust prompt can name it.
            _requestedWorkspaceBySession[submittedSessionId] = workspace;

            try
            {
                AgentPermissionPreset preset = Presets.Preset;
                if (preset == AgentPermissionPreset.FullAccess && !await ConfirmFullAccessAsync())
                {
                    _fullAccessConfirmation.Clear();
                    Presets.DeclineFullAccess();
                    UpdateAgentInlineState();
                    return false;
                }

                if (preset != AgentPermissionPreset.FullAccess)
                {
                    _fullAccessConfirmation.Clear();
                }

                // The confirmed choice wins over a change made while the dialog was open.
                Presets.Choose(preset);
                long presetVersion = await EnsureAgentPresetAsync(preset, cancellationToken);
                // The preset choice is stored server-side per session: the run
                // request carries the same wire value so the stored selection and
                // the run agree, but the stored selection stays authoritative.
                string wirePreset = SessionPresetViewModel.WireName(preset);
                // The Host accepts only data URLs; an image whose normalized bytes are
                // gone is refused here instead of failing the whole create call later.
                if (!ChatComposerViewModel.TryBuildImagePayloads(attachments, out var imagePayloads))
                {
                    ShowAgentInlineStatus("An attached image is no longer available in this composer. Remove it and attach the file again.");
                    return false;
                }

                cancellationToken.ThrowIfCancellationRequested();
                submittedSessionId = expectedSubmission?.SessionId ?? _activeSessionId;
                submittedSessionGeneration = _sessionOpenGeneration;
                EnsureSubmissionOwnsView(expectedSubmission, submittedSessionId, cancellationToken);
                // A model fallback names only the failed run: the Host picks the model and
                // repeats that run's own prompt and images (ADR 0066).
                var request = fallbackOfRunId is null
                    ? new CreateAgentRunRequest(
                        submittedSessionId,
                        workspace,
                        text,
                        wirePreset,
                        presetVersion,
                        Guid.NewGuid().ToString("N"),
                        imagePayloads,
                        providerSelection)
                    : new CreateAgentRunRequest(
                        submittedSessionId,
                        workspace,
                        string.Empty,
                        wirePreset,
                        presetVersion,
                        Guid.NewGuid().ToString("N"),
                        FallbackOfRunId: fallbackOfRunId);

                _activeWorkspaceId = null;

                bool accepted = await _agentController.CreateAndRunAsync(
                    request,
                    cancellationToken,
                    () => BeginAcceptedAgentTurn(
                        submittedSessionId,
                        text,
                        attachments,
                        displayUserText,
                        sessionReferences,
                        addUserMessage,
                        onAccepted));
                if (!string.Equals(_activeSessionId, submittedSessionId, StringComparison.Ordinal))
                {
                    return accepted;
                }

                if (!accepted)
                {
                    ShowAgentInlineStatus("Coding Agent is still creating another run. This message and its attachments are still in the composer.");
                    return false;
                }

                _activeWorkspaceId = _agentController.CurrentRun?.WorkspaceId;

                // Adopt the Host's canonical workspace: for a scratch run this is the path the
                // Host allocated, so later turns, the header and the trust prompt all name it.
                var createdWorkspace = _agentController.CurrentRun?.WorkspacePath;
                if (!string.IsNullOrWhiteSpace(createdWorkspace))
                {
                    SetAgentWorkspace(createdWorkspace,
                        string.Equals(_agentController.CurrentRun?.WorkspaceKind, "scratch", StringComparison.Ordinal));
                    _requestedWorkspaceBySession[submittedSessionId!] = createdWorkspace;
                    UpdateChatHeaderWorkspace();
                }
            }
            catch (AgentApiException error)
            {
                var retrySubmission = expectedSubmission;
                bool? recovered = await AgentSessionRecovery.TryRecoverAsync(
                    error,
                    allowSessionRecovery,
                    submittedSessionId,
                    () => !cancellationToken.IsCancellationRequested
                        && string.Equals(_activeSessionId, submittedSessionId, StringComparison.Ordinal)
                        && _sessionOpenGeneration == submittedSessionGeneration,
                    () => submittedSessionId is not null && _agentSessionRecovery.TryBegin(submittedSessionId),
                    async () =>
                    {
                        // Preserve the completion gate while replacing the stale
                        // session and retrying this same logical turn once.
                        AbandonActiveAgentReply(removeUserMessage: true);
                        string recoveredSessionId = await RecoverAgentSessionAsync(
                            cancellationToken,
                            submittedSessionId!,
                            submittedSessionGeneration);
                        onSessionRecovered?.Invoke(recoveredSessionId);
                        if (expectedSubmission is not null)
                        {
                            retrySubmission = expectedSubmission with
                            {
                                SessionId = recoveredSessionId,
                                SessionGeneration = _sessionOpenGeneration,
                            };
                        }
                    },
                    () => SendAgentTurnAsync(
                        text,
                        cancellationToken,
                        providerSelection,
                        retrySubmission,
                        allowSessionRecovery: false,
                        attachments: attachments,
                        displayUserText: displayUserText,
                        onAccepted: onAccepted,
                        onSessionRecovered: onSessionRecovered));
                if (recovered is bool accepted)
                {
                    return accepted;
                }

                throw;
            }

            if (IsTerminalStatus(_agentController.CurrentRun?.Status))
            {
                await CompleteActiveAgentTurnAsync(cancellationToken);
            }
            else
            {
                StartAgentMonitor();
            }
            UpdateAgentInlineState();
            return true;
        }

        /// <summary>
        /// Throws when the submission no longer owns the open session, so a stale
        /// send cannot mutate session-scoped view state or start a run after the
        /// user navigated to another chat.
        /// </summary>
        private void EnsureSubmissionOwnsView(
            ChatSubmissionPresenter.RunSubmissionSnapshot? expectedSubmission,
            string? submittedSessionId,
            CancellationToken cancellationToken)
        {
            if (!string.Equals(_activeSessionId, submittedSessionId, StringComparison.Ordinal)
                || (expectedSubmission is not null
                    && !ChatSubmissionPresenter.OwnsAdmission(
                        expectedSubmission,
                        () => _activeSessionId,
                        () => _sessionOpenGeneration)))
            {
                throw new OperationCanceledException(cancellationToken);
            }
        }

        private static Task<byte[]?> ReadBoundedBytesAsync(System.IO.Stream stream, int maximumBytes) =>
            Services.ChatAttachmentPolicy.ReadBoundedBytesAsync(stream, maximumBytes);

        private static bool IsImageFile(string name) => Services.ChatAttachmentPolicy.IsImageFile(name);

        private static bool IsTextOrCodeFile(string name) => Services.ChatAttachmentPolicy.IsTextOrCodeFile(name);

        private static bool IsTerminalStatus(string? status) => ChatSessionPresentation.IsTerminalStatus(status);

        /// <param name="errorBubble">
        /// The failed send's red reply, when there is one: the reason replaces its generic
        /// line instead of adding a second message under it.
        /// </param>
        private void ShowAgentError(Exception exception, ChatMessageItem? errorBubble = null)
        {
            string status = exception switch
            {
                AgentApiException api => AgentFailurePresentation.RenderStartFailure(api.ErrorCode, api.Message, api.BlockingRunId, api.BlockingRunStatus),
                // A dialog collision is not a start failure: the gate absorbs it,
                // and if one ever slips through, say what to do instead of
                // reporting the run as broken.
                _ when ContentDialogGate.IsDialogConflict(exception) =>
                    "A dialog could not open because another one is still open. Close it and try again.",
                _ => $"Coding Agent could not start: {exception.Message}"
            };

            // A send that failed because no provider is configured is the first
            // failure a new user meets. Saying which provider is missing a key, and
            // offering the screen that fixes it, turns a dead end into one click.
            if (ProviderSetupGuidance.IsMissingKey(ModelSelection.CurrentSettings, ModelSelection.Backend))
            {
                status = ProviderSetupGuidance.MissingKeyMessage(ModelSelection.CurrentSettings, ModelSelection.Backend);
                ShowProviderSetupCard(status, errorBubble);
                AgentStopButton.Visibility = Visibility.Collapsed;
                ApprovalPanel.Hide();
                QuestionPanel.Hide();
                return;
            }

            if (errorBubble is not null) ExplainErrorBubble(errorBubble, status);
            else ShowAgentInlineStatus(status);
            AgentStopButton.Visibility = Visibility.Collapsed;
            ApprovalPanel.Hide();
            QuestionPanel.Hide();
        }

        /// <summary>Puts a failure's reason in the red reply in place of its generic line.</summary>
        private void ExplainErrorBubble(ChatMessageItem errorBubble, string status)
        {
            if (string.IsNullOrWhiteSpace(status)) return;
            errorBubble.Content = status;
            UpdateLiveTailText(errorBubble);
            ScrollChatToBottom();
        }

        /// <summary>
        /// Puts the provider-setup message in the transcript with a button that
        /// opens the screen where a key is added.
        /// </summary>
        private void ShowProviderSetupCard(string content, ChatMessageItem? errorBubble = null)
        {
            if (errorBubble is not null)
            {
                // The failed send's red reply becomes the card rather than a second message.
                errorBubble.ActionLabel = AgentFailurePresentation.OpenProviderSettingsLabel;
                errorBubble.ActionKind = AgentFailurePresentation.OpenProviderSettingsAction;
                ExplainErrorBubble(errorBubble, content);
                return;
            }

            Messages.Add(new ChatMessageItem
            {
                Role = "assistant",
                Content = content,
                IsError = true,
                ActionLabel = AgentFailurePresentation.OpenProviderSettingsLabel,
                ActionKind = AgentFailurePresentation.OpenProviderSettingsAction,
            });
            ScrollChatToBottom();
        }

        /// <summary>
        /// Raised when an error message offers to open provider settings. The window
        /// owns the settings surface, so it performs the navigation.
        /// </summary>
        public event EventHandler? ProviderSettingsRequested;
    }
}
