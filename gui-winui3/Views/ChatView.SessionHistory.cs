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
using Windows.Storage.Streams;
using System.IO;

namespace RuApp.Views
{
    public sealed partial class ChatView
    {
        private bool _isSessionHistoryLoading;
        /// <summary>
        /// Applies the conversation typography to a message row once its template has
        /// been realised.
        /// </summary>
        /// <remarks>
        /// Set from code rather than bound in markup. A binding inside a data template
        /// cannot reach the typography by name: x:Bind is compiled before the resource
        /// exists, and a classic Binding with a StaticResource source asks the template
        /// to resolve an application resource while it is being parsed. The singleton is
        /// directly reachable here, which removes that lookup entirely.
        ///
        /// Both MarkdownBlock and TextBlock raise a change callback when FontSize is
        /// set, so a message already on screen re-renders when the size changes.
        /// </remarks>
        private void ApplyTranscriptTypography(DependencyObject root)
        {
            var typography = TranscriptTypography.Instance;

            foreach (var element in EnumerateDescendants(root))
            {
                switch (element)
                {
                    case MarkdownBlock reply:
                        reply.FontSize = typography.MessageFontSize;
                        break;
                    case TextBlock { Name: "AgentActivityText" or "ThinkingLabel" or "EditPreviewLabel" or "ThinkingPreviewLine" or "ThinkingPreviewSeparator" } activity:
                        activity.FontSize = typography.ActivityFontSize;
                        break;
                }
            }
        }

        private static IEnumerable<DependencyObject> EnumerateDescendants(DependencyObject root)
        {
            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int index = 0; index < count; index++)
            {
                var child = VisualTreeHelper.GetChild(root, index);
                yield return child;
                foreach (var descendant in EnumerateDescendants(child))
                {
                    yield return descendant;
                }
            }
        }

        /// <summary>
        /// Re-applies the shared conversation typography to the composer and every
        /// realised message row, for a size change made while the transcript is on
        /// screen.
        /// </summary>
        private void RefreshTranscriptTypography()
        {
            if (ChatInputTextBox is not null)
            {
                ChatInputTextBox.FontSize = TranscriptTypography.Instance.MessageFontSize;
            }

            if (ChatListView is null)
            {
                return;
            }

            foreach (object entry in ChatListView.Items)
            {
                if (ChatListView.ContainerFromItem(entry) is DependencyObject container)
                {
                    ApplyTranscriptTypography(container);
                }
            }
        }

        private void OnTranscriptTypographyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(TranscriptTypography.MessageFontSize)
                or nameof(TranscriptTypography.ActivityFontSize))
            {
                RefreshTranscriptTypography();
            }
        }

        private void OnMessageActionClick(object sender, RoutedEventArgs e)        {
            if (sender is not FrameworkElement element
                || element.Tag is not string action
                || !string.Equals(
                    action,
                    AgentFailurePresentation.OpenProviderSettingsAction,
                    StringComparison.Ordinal))
            {
                return;
            }

            ProviderSettingsRequested?.Invoke(this, EventArgs.Empty);
        }

        private bool HasRenderedAgentReply() =>
            _activeAgentReplyReceived
            || (_activeAgentAssistantMessage is { Content: { } content }
                && !string.IsNullOrWhiteSpace(content));

        private void StartAgentMonitor()
        {
            if (_agentController is not { } controller) return;
            _ = _sessionPresentation.StartMonitoring(
                controller, CompleteActiveAgentTurnAsync, UpdateAgentInlineState,
                exception => ShowAgentInlineStatus($"Could not refresh the Coding Agent run: {exception.Message}"));
        }

        private async Task<string?> ReloadSessionHistoryAsync(CancellationToken cancellationToken, bool preserveLiveTurn = true)
        {
            if (_apiService is null)
            {
                return null;
            }

            var sessionId = _activeSessionId;
            var sessionGeneration = _sessionOpenGeneration;
            var assistant = _activeAgentAssistantMessage;
            var runId = _activeAgentRunId;
            // The reload compares and carries over the streamed text, so show all of it first.
            FlushPendingReplyText();
            bool OwnsReload() => !_scrollingDisposed && !cancellationToken.IsCancellationRequested
                && sessionGeneration == _sessionOpenGeneration
                && string.Equals(sessionId, _activeSessionId, StringComparison.Ordinal)
                && string.Equals(runId, _activeAgentRunId, StringComparison.Ordinal)
                && ReferenceEquals(assistant, _activeAgentAssistantMessage);
            string? streamedReply = _activeAgentAssistantMessage is { Content: { } content }
                ? StripDisplayMarkers(content)
                : null;
            var pages = await FetchLoadedHistoryPagesAsync(sessionId, sessionGeneration, cancellationToken);
            if (pages is null || !OwnsReload())
            {
                return null;
            }
            var history = FlattenHistoryPages(pages);
            if (HasSessionReferences(history))
            {
                await EnsureSessionReferenceTitlesAsync(cancellationToken);
                if (!OwnsReload()) return null;
            }

            // Adoption can seed the bubble with an intermediate model step.
            // Once the final reply for that run is persisted, replay it instead
            // of treating the seed as freshly streamed text.
            if (!_activeAgentReplyReceived
                && runId is not null
                && _agentController?.CurrentRun is { } currentRun
                && string.Equals(currentRun.RunId, runId, StringComparison.Ordinal)
                && IsTerminalStatus(currentRun.Status)
                && history.Any(row => row.Role is "ai" or "assistant"
                    && string.Equals(row.SourceRunId, runId, StringComparison.Ordinal)
                    && !string.IsNullOrWhiteSpace(row.Content)))
            {
                preserveLiveTurn = false;
            }

            // Streamed text that lost a frame no longer ends with the persisted reply: rebuild
            // this turn from durable history, as reopening the chat would, instead of keeping it.
            if (preserveLiveTurn
                && runId is not null
                && _agentController?.CurrentRun is { } finishedRun
                && string.Equals(finishedRun.RunId, runId, StringComparison.Ordinal)
                && IsTerminalStatus(finishedRun.Status)
                && history.LastOrDefault(row => row.Role is "ai" or "assistant"
                    && string.Equals(row.SourceRunId, runId, StringComparison.Ordinal)
                    && !string.IsNullOrWhiteSpace(row.Content)) is { } persisted
                && ChatHistoryReloadPolicy.StreamedReplyDiverges(streamedReply, persisted.Content))
            {
                GuiDiagnosticWriter.AppendTraceLine("[ChatView] Streamed reply diverged from the persisted reply; replaying history.");
                preserveLiveTurn = false;
            }

            var projectedHistory = SessionHistoryProjection.Project(history.Select(row => (row.Role, row.Content)));
            var normalizedHistory = projectedHistory
                .Select(row => (row.Role, row.Content))
                .ToList();
            string? latestAssistant = projectedHistory
                .LastOrDefault(row => string.Equals(row.Role, "assistant", StringComparison.Ordinal))
                ?.Content ?? string.Empty;
            bool preserveStreamedReply = preserveLiveTurn && ChatHistoryReloadPolicy.ShouldPreserveStreamedReply(
                normalizedHistory,
                streamedReply);

            // Durable replay: messages carry source_run_id, while a fresh
            // load would drop every tool row. Rebuild settled rows from each terminal
            // run's durable events; the live turn keeps its in-memory rows below.
            var replayedRuns = _apiService is { } replayApi
                ? await AgentActivityReplayLoader.LoadAsync(
                    sessionId, replayApi.ListSessionRunIdsAsync, replayApi.ListRunActivitiesAsync, cancellationToken)
                : Array.Empty<SessionRunReplay>();
            if (!OwnsReload()) return null;

            bool appliedHistory = false;
            void Apply()
            {
                if (!TryApplyHistoryPages(pages, sessionId, sessionGeneration)) return;
                appliedHistory = true;
                _historyReplay = replayedRuns;
                UpdateLoadEarlierHistoryButton();
                _suppressContextUsageUpdate = true;
                // History holds no notices: merge persisted rows by position without them.
                DetachChatNotices();
                try
                {
                    if (preserveStreamedReply
                        && _activeAgentAssistantMessage is { } streamedMessage)
                    {
                        if (!Messages.Contains(streamedMessage))
                        {
                            Messages.Add(streamedMessage);
                        }

                        streamedMessage.Content = streamedReply ?? string.Empty;
                        int assistantIndex = Messages.IndexOf(streamedMessage);
                        var user = assistantIndex > 0 && Messages[assistantIndex - 1].Role == "user"
                            ? Messages[assistantIndex - 1] : null;
                        SessionTranscriptBuilder.BindPersistedLiveTurn(history, runId, user, streamedMessage);
                        streamedMessage.IsStreaming = false;
                        streamedMessage.Usage = _activeAgentUsage;
                        UpdateLiveTailText(streamedMessage);
                        ScrollChatToBottom();
                        UpdateViewMode();
                        return;
                    }

                    var restored = SessionTranscriptBuilder.Build(
                        history,
                        replayedRuns,
                        sessionId,
                        completeHistory: IsCompleteHistory(pages),
                        referenceTitles: ReferenceTitles);
                    if (preserveLiveTurn && runId is not null && AgentActivities.Count > 0)
                    {
                        var current = restored.LastOrDefault(item => item.Role == "assistant"
                            && string.Equals(item.SourceRunId, runId, StringComparison.Ordinal));
                        if (current is null)
                        {
                            current = new ChatMessageItem { Role = "assistant", SourceRunId = runId };
                            restored.Add(current);
                        }
                        if (!string.IsNullOrEmpty(streamedReply)) current.Content = streamedReply;
                        current.Usage = _activeAgentUsage;
                        current.AgentActivities = new ObservableCollection<AgentActivityItem>(AgentActivities);
                        current.ActivitySplitOffsets = TakeSplitOffsetSnapshot(AgentActivities);
                        RebuildMessageSegments(current);
                    }
                    _sidePanelEditsDirty = true;

                    // Merged, not reset: a Reset dropped every container and painted the
                    // top of the transcript before the scroll position came back, so the
                    // chat blinked at the end of every reply. Unchanged rows keep their
                    // containers and the reader keeps their place.
                    bool wasFollowing = _transcriptScroll.Following;
                    var merge = TranscriptReconciler.Apply(
                        Messages, restored, preserveLiveTurn ? assistant : null, runId);
                    if (merge.KeptLiveReply) UpdateLiveTailText(assistant);
                    // A kept row must not keep sharing the run's live collection, which
                    // the next turn clears.
                    DetachAgentActivitiesFromMessages();
                    UpdateTodoPanel(_agentActivityFeed.RegisterReplayedMessages(Messages));
                    RefreshSidePanelEdits();
                    HydrateReplayedImages();

                    if (history.Count > 0 && wasFollowing)
                    {
                        RunAfterLayout(ScrollChatToBottom);
                    }

                    UpdateViewMode();
                }
                finally
                {
                    RestoreChatNotices();
                    _suppressContextUsageUpdate = false;
                    UpdateContextUsage();
                }
            }

            bool didApply = await Services.OwnedUiUpdate.ApplyAsync(
                DispatcherQueue.HasThreadAccess ? null : action => DispatcherQueue.TryEnqueue(() => action()),
                OwnsReload,
                Apply);

            return didApply && appliedHistory
                ? (preserveStreamedReply ? streamedReply : latestAssistant)
                : null;
        }

        private async Task<Microsoft.UI.Xaml.Media.Imaging.BitmapImage?> FullSizePreviewAsync(ImageAttachmentItem item)
        {
            // A reopened image keeps only its thumbnail; the full image is read again here.
            var stored = string.IsNullOrEmpty(item.Base64Data) ? await ReadRemoteImageBytesAsync(item) : null;
            if (string.IsNullOrEmpty(item.Base64Data) && stored is null) return null;
            try
            {
                var bitmap = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage();
                using var bytes = new MemoryStream(stored ?? Convert.FromBase64String(item.Base64Data!), writable: false);
                using var stream = bytes.AsRandomAccessStream();
                await bitmap.SetSourceAsync(stream);
                return bitmap;
            }
            catch (Exception error) when (error is FormatException or System.Runtime.InteropServices.COMException or ArgumentException)
            {
                return null;
            }
        }

        /// <summary>
        /// Shows one image at full size in the app's single-dialog slot: frameless, fitting
        /// the window, with only a close X in the top-right corner.
        /// </summary>
        private async Task ShowImageDialogAsync(string title, ImageSource image)
        {
            if (XamlRoot is not { } xamlRoot) return;
            var window = xamlRoot.Size;
            var dialogWidth = Math.Max(320, window.Width);
            var dialogHeight = Math.Max(240, window.Height);
            var viewWidth = Math.Max(1, dialogWidth - 48);
            var viewHeight = Math.Max(1, dialogHeight - 56);
            var iconBrush = (Brush)Application.Current.Resources["RuInkBrush"];
            var preview = new Image
            {
                Source = image,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                MaxWidth = viewWidth,
                MaxHeight = viewHeight,
            };
            AutomationProperties.SetName(preview, title);
            var close = new Button
            {
                Content = new FontIcon
                {
                    Glyph = "\uE711",
                    FontSize = AppearanceResources.ScaleFont(12),
                    Foreground = iconBrush,
                },
                Style = (Style)Application.Current.Resources["RuQuietButtonStyle"],
                Background = (Brush)Application.Current.Resources["RuSurfaceBrush"],
                Foreground = iconBrush,
                Padding = new Thickness(4),
                Width = 32,
                Height = 32,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
            };
            AutomationProperties.SetName(close, "Close image preview");
            var content = new Grid
            {
                Width = viewWidth,
                Height = viewHeight,
            };
            content.Children.Add(preview);
            content.Children.Add(close);
            var dialog = new ContentDialog
            {
                Content = content,
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                BorderThickness = new Thickness(0),
                XamlRoot = xamlRoot,
            };
            dialog.Resources["ContentDialogMaxWidth"] = dialogWidth;
            dialog.Resources["ContentDialogMaxHeight"] = dialogHeight;
            close.Click += (_, _) => dialog.Hide();
            dialog.Opened += (_, _) => close.Focus(FocusState.Programmatic);
            dialog.PreviewKeyDown += (_, e) =>
            {
                if (e.Key != Windows.System.VirtualKey.Escape) return;
                dialog.Hide();
                e.Handled = true;
            };
            await ContentDialogGate.ShowAsync(dialog);
        }

        private async void OnImageAttachmentClick(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.Tag is ImageAttachmentItem item && item.PreviewImage is not null && XamlRoot is not null)
            {
                string? sessionId = _activeSessionId;
                long generation = _sessionOpenGeneration;
                try
                {
                    // Chips hold a small thumbnail; the dialog decodes the stored bytes at full
                    // size for as long as it is open. That read can span a session switch, so
                    // only the conversation the chip belonged to may show the preview.
                    var image = await FullSizePreviewAsync(item) ?? item.PreviewImage;
                    if (!string.Equals(_activeSessionId, sessionId, StringComparison.Ordinal)
                        || _sessionOpenGeneration != generation)
                    {
                        return;
                    }

                    await ShowImageDialogAsync(
                        string.IsNullOrWhiteSpace(item.FileName) ? "Attached image" : item.FileName,
                        image);
                }
                catch (Exception ex)
                {
                    // WinUI throws when a dialog opens while another one is
                    // still up; an async void handler would take the dispatcher
                    // down with it.
                    GuiDiagnosticWriter.AppendTraceLine($"[ChatView] Image preview dialog failed: {ex.Message}");
                    ShowAgentInlineStatus("Could not open the image preview.");
                }
            }
        }

        /// <summary>
        /// Opens the viewer on the image behind a tool row's card. The card holds only a
        /// thumbnail, so the viewer reads the stored bytes itself; it can step through the
        /// other images of the same message.
        /// </summary>
        private async void OnToolImageOpenClick(object? sender, AgentActivityItem item)
        {
            var runId = item.OwnerRunId ?? _agentController?.CurrentRun?.RunId;
            if (item.ImagePayloadId is not { Length: > 0 } || string.IsNullOrEmpty(runId) || XamlRoot is not { } xamlRoot)
            {
                ShowAgentInlineStatus("Could not open the screenshot.");
                return;
            }

            try
            {
                var entries = new List<ToolImageViewerEntry>();
                var start = 0;
                foreach (var sibling in ToolImageSiblings(item))
                {
                    if (ReferenceEquals(sibling, item))
                    {
                        start = entries.Count;
                    }

                    entries.Add(new ToolImageViewerEntry(
                        AgentActivityItem.FormatToolImageLabel(sibling.Kind, sibling.ToolDisplay),
                        sibling.OwnerRunId ?? runId,
                        sibling.ImagePayloadId!));
                }

                var viewer = new ToolImageViewerDialog(
                    xamlRoot,
                    entries,
                    start,
                    (entry, cancellationToken) => ToolImageLoader.ReadFullAsync(entry.RunId, entry.PayloadId, cancellationToken),
                    line => GuiDiagnosticWriter.AppendTraceLine(line));
                await viewer.OpenAsync();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                GuiDiagnosticWriter.AppendTraceLine($"[ChatView] Tool image preview failed: {ex.GetType().Name}");
                ShowAgentInlineStatus("Could not open the screenshot.");
            }
        }

        /// <summary>
        /// The images the viewer can step through: every image row of the message the row
        /// belongs to, in feed order. A row that is not found stands alone.
        /// </summary>
        private IEnumerable<AgentActivityItem> ToolImageSiblings(AgentActivityItem item)
        {
            foreach (var message in Messages)
            {
                if (message.AgentActivities is { } activities && activities.Contains(item))
                {
                    return activities
                        .Where(row => row.ShowToolImageCard && row.ImagePayloadId is { Length: > 0 } && row.IsVisibleInFeed)
                        .ToList();
                }
            }

            return new[] { item };
        }

        /// <summary>A failed card asked to read its image again: fresh retry budget, same loader.</summary>
        private void OnToolImageRetryClick(object? sender, AgentActivityItem item)
        {
            item.ResetToolImageFailure();
            EnsureToolImageAsync(item);
        }

        // The composer view model owns unsent text and attachments per session.
        private void RestoreComposerDraft(string sessionId)
        {
            Composer.RestoreDraft(sessionId);
            // A restored draft can hold inline references before the title listing was
            // loaded (an open without transcript references does not load it eagerly).
            EnsureSessionReferenceLookup();
            foreach (var attachment in Composer.Attachments)
            {
                attachment.EnsurePreviewFromBase64();
            }
        }

        // OnComposerTextReplaced lives in ChatView.SessionReferences.cs with the inline reference
        // spans it must not treat as an ordinary edit.

        private async Task DetachAgentForSessionSwitchAsync()
        {
            var sessionId = _activeSessionId;
            var generation = _sessionOpenGeneration;
            bool OwnsView() => !_scrollingDisposed && sessionId == _activeSessionId
                && generation == _sessionOpenGeneration;
            try { await (_agentController?.StopForSessionSwitchAsync() ?? Task.CompletedTask); }
            catch (InvalidOperationException)
            {
                if (OwnsView())
                    ShowAgentInlineStatus("The pending run could not be identified. Stop it before switching sessions.");
                throw;
            }
            if (!OwnsView()) return;
            SuspendAgentFeedUpdates();
            AbandonActiveAgentReply(preservePresentation: true);
            UpdateSendButtonMode(isAgentRunning: false);
        }

        private async Task StopActiveAgentAsync()
        {
            // The Stop face also represents a send that has not reached the controller.
            Task? submissionSettled = _submissionSettled?.Task;
            var controller = _agentController;
            string sessionId = _activeSessionId;
            long sessionGeneration = _sessionOpenGeneration;
            bool OwnsStop() => ReferenceEquals(controller, _agentController)
                && string.Equals(sessionId, _activeSessionId, StringComparison.Ordinal)
                && sessionGeneration == _sessionOpenGeneration;
            CancelPreparingSubmission();
            await RunAgentActionAsync(
                async () =>
                {
                    if (controller is null || !OwnsStop()) return;
                    await controller.CancelAsync();
                    if (submissionSettled is not null)
                    {
                        await submissionSettled;
                        // The first cancel may have raced before CreateRun returned.
                        // Reconcile only the unknown create owned by this session;
                        // this avoids cancelling a later run after navigation.
                        if (OwnsStop() && controller.HasPendingCreateOutcomeUnknown)
                        {
                            await controller.CancelAsync();
                        }
                    }
                },
                "Stopping Coding Agent…");
            if (!OwnsStop()) return;
            // Stopping is an interrupt: queued turns stay put until the user asks for
            // them, instead of a new run starting underneath the click that meant stop.
            if (!Composer.Queue.IsEmpty)
            {
                Composer.Queue.HoldAfterStop();
            }
            AbandonActiveAgentReply();
            UpdateSendButtonMode(isAgentRunning: false);
            // A message the stopped run never read stays with the chat and its next turn reads it.
            RestoreWaitingSteerCopies();
            ShowRetainedSteerNotice();
        }

        private async void OnAgentStopClick(object sender, RoutedEventArgs e)
        {
            await StopActiveAgentAsync();
        }

        private async void OnApprovalDecisionRequested(object? sender, Controls.AgentApprovalDecidedEventArgs e)
        {
            if (_agentController is not { } controller) return;
            string? runId = controller.CurrentRun?.RunId;
            if (runId is null) return;
            await _sessionHistoryPresenter.RunApprovalAsync(
                e.Approved,
                e.Scope,
                operation => operation switch
                {
                    AgentApprovalOperation.Deny => controller.DenyAsync(),
                    AgentApprovalOperation.AllowSessionDirectory => controller.ApproveSessionDirectoryAsync(),
                    AgentApprovalOperation.AllowAlways => controller.ApproveAlwaysAsync(),
                    _ => controller.ApproveAsync(),
                },
                () => !_scrollingDisposed && ReferenceEquals(controller, _agentController)
                    && string.Equals(controller.CurrentRun?.RunId, runId, StringComparison.Ordinal),
                ShowAgentInlineStatus,
                UpdateAgentInlineState,
                StartAgentMonitor,
                exception => ShowAgentError(exception),
                ClearComposerStatus);
        }

        private async void OnQuestionAnswerRequested(object? sender, Controls.AgentQuestionAnsweredEventArgs e)
        {
            if (_agentController is not { } controller) return;
            string? runId = controller.CurrentRun?.RunId;
            if (runId is null) return;
            // The controller owns the resolve route and clears its question card
            // only after a successful POST. The presenter owns the interaction lifecycle.
            await _sessionHistoryPresenter.RunInputAsync(
                e.Answer,
                answer => controller.SubmitInputAsync(answer),
                () => !_scrollingDisposed && ReferenceEquals(controller, _agentController)
                    && string.Equals(controller.CurrentRun?.RunId, runId, StringComparison.Ordinal),
                ShowAgentInlineStatus,
                UpdateAgentInlineState,
                StartAgentMonitor,
                exception => ShowAgentError(exception),
                ClearComposerStatus);
        }

        private async Task RunAgentActionAsync(Func<Task> action, string status)
        {
            if (_agentController is null || !_sessionHistoryPresenter.TryBeginAction()) return;
            ShowAgentInlineStatus(status);
            UpdateAgentInlineState();
            try
            {
                await action();
                StartAgentMonitor();
            }
            catch (Exception exception)
            {
                ShowAgentError(exception);
            }
            finally
            {
                _sessionHistoryPresenter.EndAction();
                ClearComposerStatus();
            }
        }

        /// <summary>Overrides the workspace for the next runs; null restores the app root default.</summary>
        public void SetRequestedWorkspace(string? workspacePath, bool isScratch = false)
        {
            _requestedWorkspace = string.IsNullOrWhiteSpace(workspacePath) ? null : workspacePath.Trim();
            _requestedWorkspaceIsScratch = isScratch && _requestedWorkspace is not null;
        }

        /// <summary>
        /// True when the open composer draft fits the bounded draft store if the chat is
        /// left; otherwise the retention limit is shown and the switch must be refused.
        /// </summary>
        public bool CanRetainComposerDraftForSwitch() => RetainComposerDraft(checkOnly: true);

        /// <summary>
        /// Opens a session and reports whether the switch was accepted. False means the
        /// composer draft could not be retained or a newer open superseded this one, so
        /// the current session and requested workspace stay as they were.
        /// </summary>
        public async Task<bool> OpenSessionAsync(
            string sessionId,
            string title,
            bool isNewSession = false,
            SessionWorkspaceRequest? workspace = null)
        {
            // Navigation supersedes a send that is still preparing a session or preset.
            // Cancel before detach/open yields so its late result cannot start in this view.
            CancelPreparingSubmission();
            // Visible to the catch below: a superseded load must not paint its
            // failure into the session that replaced it.
            long generation = -1;
            try
            {
                if (_apiService == null) return false;
                var openedSession = await _sessionPresentation.OpenAsync(
                    sessionId,
                    () => RetainComposerDraft(checkOnly: true),
                    DetachAgentForSessionSwitchAsync,
                    () => RetainComposerDraft(checkOnly: false));
                if (openedSession is not { } open) return false;
                // The switch is accepted: only now may the requested workspace move
                // to the incoming session. A refused switch leaves it on the chat shown.
                if (workspace is not null) SetRequestedWorkspace(workspace.Path, workspace.IsScratch);
                generation = open.Generation;
                _isSessionHistoryLoading = true;
                // The outgoing transcript stays on screen until the next one replaces
                // it. Edits projection waits for that commit instead of walking rows
                // that are about to be thrown away.
                DeferSidePanelEdits();
                var openToken = open.Cancellation;
                _historyOpenCancellation = openToken;
                _isLoadingEarlierHistory = false;
                _historyPageCursor.Reset(sessionId, generation);
                _historyReplay = Array.Empty<SessionRunReplay>();
                DeferSidePanelLayout();
                UpdateLoadEarlierHistoryButton();
                _activeSessionTitle = string.IsNullOrWhiteSpace(title) ? "New Chat" : title;
                UpdateChatHeaderTitle();
                var resolvedWorkspace = AgentWorkspaceSelection.Resolve(_requestedWorkspace, _defaultAgentWorkspace);
                SetAgentWorkspace(
                    resolvedWorkspace ?? (isNewSession ? string.Empty : _agentWorkspace),
                    resolvedWorkspace is not null
                        ? _requestedWorkspace is not null && _requestedWorkspaceIsScratch
                        : !isNewSession && _agentWorkspaceIsScratch);
                ResetAgentState(preserveTranscript: true);
                _sidePanelRunRunning = null;
                // The outgoing rows stay on screen until the history arrives; laying
                // the incoming session's side panel out over them would reflow them
                // to its width first, so the switch would paint twice.
                UpdateSidePanel(false);
                // A preset belongs to the session it was set for. The send path
                // pushes the composer's preset onto whichever session is open,
                // so carrying Full Access across would silently elevate a
                // session the user never chose it for. Plan and Standard are
                // preferences and may follow the user; an elevation may not.
                if (Presets.NarrowForOpening(sessionId))
                {
                    UpdateAgentInlineState();
                }

                RestoreComposerDraft(sessionId);
                SessionOpened?.Invoke(this, new SessionOpenedEventArgs(sessionId, title));
                // Bulk load: one reset notification for the whole transcript
                // instead of one add notification per row.
                var opened = new List<ChatMessageItem>();
                if (isNewSession)
                {
                    if (!IsCurrentOpen(generation)) return false;
                    // The create response already proves this session is empty. Paint
                    // it in this dispatcher turn instead of replaying history/usage I/O.
                    PresentNewSession();
                    return true;
                }
                // Every await below is a chance for another switch to take over. Opening a
                // session out of order used to paint its history under the newer session's
                // title, and the backend's active session (activation is a POST) could end
                // up on a different session than the one on screen.
                // History, the run listing and activation are independent reads: start them
                // together so opening a session costs one round trip of wall time instead of
                // a serial chain. Activation stays the first await and still gates the switch.
                var historyTask = _apiService.GetSessionHistoryPageAsync(
                    sessionId,
                    cancellationToken: openToken);
                var runsTask = _apiService.ListSessionRunIdsAsync(sessionId, openToken);
                if (!await _apiService.ActivateSessionAsync(sessionId, openToken))
                    throw new InvalidOperationException("Session activation is unavailable.");
                if (!IsCurrentOpen(generation)) return false;
                var historyPage = await historyTask;
                if (!IsCurrentOpen(generation)) return false;
                if (historyPage is null
                    || !_historyPageCursor.TrySetNewest(historyPage, sessionId, generation))
                    throw new InvalidOperationException("Session history is unavailable.");
                var history = historyPage.Messages;
                var runs = await runsTask;
                if (!IsCurrentOpen(generation)) return false;
                // Reference titles are only needed when a persisted prompt carries
                // @session mentions; an ordinary chat no longer reads the session listing
                // on first open. The composer resolves its own inline references separately.
                var referenceTitlesTask = HasSessionReferences(history)
                    ? EnsureSessionReferenceTitlesAsync(openToken)
                    : Task.CompletedTask;
                // Durable replay: messages carry source_run_id, while a session
                // opened fresh would show a transcript of prose with every tool row missing.
                // Rebuild the settled rows from each terminal run's durable events. This is
                // what makes the activity feed survive leaving the session or closing the app;
                // without it the rows exist only as transient frames and are gone the moment
                // the live connection ends.
                var replayedRuns = await AgentActivityReplayLoader.LoadAsync(
                    sessionId, runs, _apiService.ListRunActivitiesAsync, openToken);
                await referenceTitlesTask;
                if (!IsCurrentOpen(generation)) return false;
                _historyReplay = replayedRuns;
                _sidePanelTasksRunId = replayedRuns.LastOrDefault()?.RunId;
                UpdateAgentInlineState();
                _ = RefreshAgentTasksAsync();

                if (history != null)
                {
                    opened = SessionTranscriptBuilder.Build(
                        history,
                        replayedRuns,
                        sessionId,
                        completeHistory: historyPage.StartIndex == 0
                            && historyPage.RawMessageCount == historyPage.TotalMessages,
                        referenceTitles: ReferenceTitles);
                    // No await between clearing the old feed and replacing its rows:
                    // the outgoing transcript remains intact throughout history I/O.
                    ClearAgentActivities();
                    _sidePanelEditsDirty = true;
                    ClearTodoPanel();
                    UpdateTodoPanel(_agentActivityFeed.RegisterReplayedMessages(opened));
                    JumpToLatestForNewTurn();
                    ForgetChatNotices();
                    Messages.ReplaceAll(opened);
                    HydrateReplayedImages();
                    EndSidePanelEditsDeferral();
                    EndSidePanelLayoutDeferral();
                    RefreshSidePanelEdits();

                    if (history.Count > 0)
                    {
                        PositionOpenedTranscript();
                    }
                }
                UpdateLoadEarlierHistoryButton();

                // A message no run has read is still with the session, and the latest step's
                // usage, preset and advisor are independent best-effort reads: start them
                // together so the transcript becomes interactive after one tail round trip.
                // Adoption stays last because a stale terminal replay can rebuild the
                // transcript these reads settle. The run listing is reused from the replay
                // above instead of being read again by usage and adoption.
                var steersTask = RestoreRetainedSteersAsync(sessionId, generation, openToken);
                var usageTask = runs is null
                    ? Task.FromResult<AgentModelUsage?>(null)
                    : _apiService.GetLatestSessionUsageAsync(runs, openToken);
                var presetTask = AdoptStoredSessionPresetAsync(sessionId, openToken);
                var advisorTask = AdoptSessionAdvisorAsync(sessionId, openToken);
                await Task.WhenAll(steersTask, usageTask, presetTask, advisorTask);
                if (!IsCurrentOpen(generation)) return false;

                // Restore the latest step's report and optional request breakdown,
                // not cumulative session billing. The forced repaint below adopts
                // its originating run's context capacity.
                var restoredUsage = await usageTask;
                if (restoredUsage is not null)
                {
                    _activeAgentUsage = restoredUsage;
                    for (int index = Messages.Count - 1; index >= 0; index--)
                    {
                        var item = Messages[index];
                        if (string.Equals(item.Role, "assistant", StringComparison.Ordinal)
                            && item.Usage is null)
                        {
                            item.Usage = restoredUsage;
                            break;
                        }
                    }
                }

                // A run that outlived the host is invisible until it is adopted:
                // re-arm its prompt and Stop for this session's newest non-terminal run.
                // Bounded and fail-soft; a read failure never fails the open.
                await TryAdoptSessionRunAsync(sessionId, openToken, generation, runs);
                return true;
            }
            catch (OperationCanceledException)
            {
                // A newer open superseded this load: its token cancelled the I/O
                // on purpose, and the newer session owns the screen.
                return false;
            }
            catch (Exception ex)
            {
                GuiDiagnosticWriter.AppendTraceLine($"Error in OpenSessionAsync: {ex.Message}");
                // A superseded load must not paint its failure into the session
                // that replaced it.
                if (!IsCurrentOpen(generation))
                {
                    return false;
                }

                ClearAgentActivities();
                ClearTodoPanel();
                ForgetChatNotices();
                Messages.ReplaceAll(new[] { new ChatMessageItem
                {
                    Role = "assistant",
                    Content = "**SESSION LOAD ERROR:** Could not load chat session. Please check backend and try again.",
                    IsError = true
                } });
                // The switch itself was accepted even though loading its history failed.
                return true;
            }
            finally
            {
                if (IsCurrentOpen(generation))
                {
                    _isSessionHistoryLoading = false;
                    // Error and new-session paths settle here. The incoming panel layout
                    // ends before the rows are projected so the Changes list is measured
                    // against the transcript that stays on screen.
                    EndSidePanelEditsDeferral();
                    EndSidePanelLayoutDeferral();
                    RefreshSidePanelEdits();
                    UpdateContextUsage(force: true);
                }
            }
        }

        /// <summary>Commits the known-empty transcript and its layout without history I/O.</summary>
        private void PresentNewSession()
        {
            // A new chat starts without an advisor (ADR 0047).
            ModelSelection.ShowSessionAdvisor(null, null);
            ClearAgentActivities();
            ClearTodoPanel();
            JumpToLatestForNewTurn();
            ForgetChatNotices();
            Messages.ReplaceAll(Array.Empty<ChatMessageItem>());
            EndSidePanelEditsDeferral();
            EndSidePanelLayoutDeferral();
            RefreshSidePanelEdits();
        }

        /// <summary>
        /// Adopts the stored permission preset of the session being opened, so
        /// the Settings dropdown and the next send agree with the durable
        /// choice instead of the previous session's. Best effort and bounded:
        /// any read failure, an outdated response, or a missing selection
        /// leaves the current choice untouched — never a surprise swap.
        /// </summary>
        private async Task AdoptStoredSessionPresetAsync(string sessionId, CancellationToken cancellationToken)
        {
            if (await Presets.AdoptStoredAsync(sessionId, () => _activeSessionId, cancellationToken) is not { } preset)
            {
                return;
            }

            UpdateAgentInlineState();
            SessionPresetAdopted?.Invoke(this, new SessionPresetAdoptedEventArgs(sessionId, preset));
        }

        /// <summary>
        /// Adopts the session's newest non-terminal run when the controller is not
        /// already tracking a run for it. After a host restart a waiting run must
        /// still offer its prompt and Cancel; adoption re-arms exactly that run. Best
        /// effort and bounded: any read failure leaves the open as it would have been.
        /// </summary>
        private async Task TryAdoptSessionRunAsync(
            string sessionId,
            CancellationToken cancellationToken,
            long generation,
            IReadOnlyList<ApiService.SessionRunRef>? knownRuns = null)
        {
            var controller = _agentController;
            if (controller is null
                || _apiService is null
                || string.IsNullOrWhiteSpace(sessionId)
                || !string.Equals(sessionId, _activeSessionId, StringComparison.Ordinal))
            {
                return;
            }

            // A live run in hand for this session already owns the command surface;
            // the open path must not replace it with an older parked one.
            if (controller.CurrentRun is { } tracked
                && string.Equals(tracked.SessionId, sessionId, StringComparison.Ordinal)
                && !IsTerminalStatus(tracked.Status))
            {
                return;
            }

            try
            {
                // The open path already read this session's runs for replay and usage. Reuse
                // that listing while its newest run is live (no newer run can have appeared
                // in the meantime); a terminal or missing listing is read again so a run
                // another client started while the session was opening is still adopted.
                var runs = knownRuns is { Count: > 0 } known && !known[^1].IsTerminal
                    ? known
                    : await _apiService.ListSessionRunIdsAsync(sessionId, cancellationToken);
                if (runs is not { Count: > 0 }
                    || !IsCurrentOpen(generation)
                    || cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                // The reader reverses the wire's newest-first order, so the newest
                // run is the tail.
                var newest = runs[^1];
                if (newest.IsTerminal)
                {
                    // The painted replay may still show this run's Started Thinking/tool
                    // rows from before it ended. No adoption follows for a terminal run,
                    // so rebuild the open transcript from fresh durable history/replay.
                    if (TerminalReplayRefreshPolicy.IsNeeded(_historyReplay, runs)
                        && IsCurrentOpen(generation)
                        && !cancellationToken.IsCancellationRequested)
                    {
                        await ReloadSessionHistoryAsync(cancellationToken, preserveLiveTurn: false);
                    }
                    return;
                }

                var run = await _apiService.GetRunAsync(newest.RunId, cancellationToken);
                if (run is null
                    || IsTerminalStatus(run.Status)
                    || !string.Equals(run.SessionId, sessionId, StringComparison.Ordinal))
                {
                    if (run is not null
                        && IsTerminalStatus(run.Status)
                        && string.Equals(run.SessionId, sessionId, StringComparison.Ordinal)
                        && TerminalReplayRefreshPolicy.IsNeeded(_historyReplay, runs, run.RunId)
                        && IsCurrentOpen(generation)
                        && !cancellationToken.IsCancellationRequested)
                    {
                        await ReloadSessionHistoryAsync(cancellationToken, preserveLiveTurn: false);
                    }
                    return;
                }

                // The open may have been superseded while the run read was in flight:
                // latching the old session's run here would follow a run the new
                // session never asked for, and its reference would keep the new
                // session from adopting its own.
                if (!IsCurrentOpen(generation) || cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                var adopted = await controller.AdoptRunAsync(run, cancellationToken);
                if (!adopted
                    || !IsCurrentOpen(generation)
                    || cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                // A waiting_input run's question arrived before the adoption cursor,
                // so re-arm the card from the run's durable event log; otherwise the
                // run waits with nothing to answer.
                if (string.Equals(run.Status, "waiting_input", StringComparison.Ordinal))
                {
                    var pendingInput = await _apiService.GetPendingRunInputAsync(run.RunId, cancellationToken);
                    if (pendingInput is not null
                        && IsCurrentOpen(generation)
                        && !cancellationToken.IsCancellationRequested)
                    {
                        controller.RestorePendingInput(
                            pendingInput.InputId,
                            pendingInput.Question,
                            pendingInput.Options);
                    }
                }

                // The run needs the monitor so its terminal frame settles the transcript.
                StartAgentMonitor();

                // A live run's own steer list is the truth about the waiting copies this
                // reopen kept: it says which ones the run already read (history replay draws
                // those) and leaves the pending ones, which the run may still read.
                await ReconcileAdoptedRunSteersAsync(sessionId, run.RunId, generation, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                GuiDiagnosticWriter.AppendTraceLine($"[ChatView] Could not adopt the session run: {ex.Message}");
            }
        }

        /// <summary>
        /// True while the attempt that started as <paramref name="generation"/> is still the
        /// one whose session is open. A superseded attempt must not touch the transcript.
        /// </summary>
        private bool IsCurrentOpen(long generation) => _sessionPresentation.IsCurrent(generation);

        private void ActivateSession(string sessionId) => _sessionPresentation.Activate(sessionId);

        private bool RetainComposerDraft(bool checkOnly) =>
            Composer.RetainDraft(_activeSessionId, ChatInputTextBox?.Text ?? string.Empty, checkOnly);

        private static double HorizontalInsetFor(double width) =>
            width < NarrowWidthThreshold
                ? NarrowHorizontalInset
                : width < MediumWidthThreshold
                    ? MediumHorizontalInset
                    : WideHorizontalInset;

        private void ApplyInputWidth(bool refreshSidePanelState = true, bool deferTranscriptLayout = false)
        {
            if (RootGrid == null || RootGrid.ActualWidth <= 0) return;
            if (!deferTranscriptLayout) CancelDeferredTranscriptReflow();
            TodoPanelScroll.MaxHeight = AgentTodoPanelPresentation.Create(_latestTodos, RootGrid.ActualHeight).ListHeight;
            // A long draft wraps and grows with the window before it scrolls.
            ChatInputTextBox.MaxHeight = ComposerInputHeightPolicy.MaxHeightFor(RootGrid.ActualHeight);

            // A caller that just laid the side panel out (a visibility change) already
            // refreshed its state and reserve; repeating the whole panel pass here is
            // the same work twice in one click.
            if (refreshSidePanelState) UpdateSidePanelLayout();

            ApplyComposerWidth();

            // The transcript scroll host stays full-width so its scrollbar docks
            // at the window edge; each message root centers its own reading column.
            // A heavy root resize keeps each column at its old width during the
            // gesture (only the side-panel reserve offset moves) and settles once
            // the size stops changing.
            if (deferTranscriptLayout) PositionRealizedMessageColumnsForReserve();
            else LayoutRealizedMessageColumns();
            UpdateConversationWidthLayerBounds(ConversationWidthState.Instance.ContentWidth);
            UpdateMessageRailVisibility();
        }

        /// <summary>
        /// Widths that follow the conversation column: hero, input container and
        /// border. Split out so a width drag preview can apply only these
        /// instead of the whole input layout on every pointer report.
        /// </summary>
        private void ApplyComposerWidth()
        {
            if (RootGrid is null) return;
            double horizontalInset = HorizontalInsetFor(RootGrid.ActualWidth);
            double availableWidth = Math.Max(
                MinAvailableInputWidth,
                RootGrid.ActualWidth - horizontalInset - _sidePanelReserveWidth);
            double targetWidth = Math.Min(ConversationWidthState.Instance.ComposerWidth, availableWidth);

            if (WelcomeHeroPanel != null)
            {
                WelcomeHeroPanel.Width = targetWidth;
            }

            if (InputContainer != null)
            {
                InputContainer.Width = targetWidth;
                InputContainer.Margin = new Thickness(16, 0, 16 + _sidePanelReserveWidth, 0);
            }

            ApplyMainSubagentMargin();

            if (InputBorder != null)
            {
                InputBorder.Width = targetWidth;
            }
        }

        private void OnMessageColumnLoaded(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement column)
            {
                // The row's template is realised by now, so its text elements exist and
                // can take the conversation size.
                ApplyTranscriptTypography(column);
                if (column.FindName("UserTextBlock") is MarkdownBlock userText)
                {
                    userText.SessionReferenceOpened -= OnBubbleSessionReferenceOpened;
                    userText.SessionReferenceOpened += OnBubbleSessionReferenceOpened;
                }
                if (column.DataContext is ChatMessageItem pending) StartPendingReveal(pending);
                // A subagent's conversation fills the column its own view caps at the shared
                // reading width; the main transcript's slot and reserve do not apply.
                if (column.DataContext is ChatMessageItem { IsObserved: true })
                {
                    column.HorizontalAlignment = HorizontalAlignment.Stretch;
                    return;
                }
                LayoutMessageColumn(column);
            }
        }

        private void OnBubbleSessionReferenceOpened(string sessionId) => SessionReferenceOpenRequested?.Invoke(sessionId);

        /// <summary>
        /// Sizes the message column before its first arrange. Loaded fires after the
        /// row already measured itself against its content, so a fresh row flashes
        /// narrow and then jumps wide once Loaded sets the width. Sizing here keeps
        /// every painted frame at its final width; Loaded stays as the fallback.
        /// </summary>
        private void OnChatContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            if (args.InRecycleQueue)
            {
                return;
            }

            // A row a send just added fades and lifts in once; the flag clears so a later
            // realization (scroll, recycle, reconcile) stays still. Composition only.
            if (args.Item is ChatMessageItem { ArrivesLive: true } arriving)
            {
                arriving.ArrivesLive = false;
                if (args.ItemContainer is FrameworkElement container)
                {
                    Services.UiMotion.Enter(container);
                }
            }

            if (FindMessageColumn(args.ItemContainer) is { } column)
            {
                LayoutMessageColumn(column);
                return;
            }

            args.RegisterUpdateCallback((_, callbackArgs) =>
            {
                if (FindMessageColumn(callbackArgs.ItemContainer) is { } lateColumn)
                {
                    LayoutMessageColumn(lateColumn);
                }
            });
        }

        private static FrameworkElement? FindMessageColumn(SelectorItem? container) =>
            (container?.ContentTemplateRoot as FrameworkElement)?.FindName("MessageColumn") as FrameworkElement;

        private void LayoutMessageColumn(FrameworkElement column)
        {
            // Rows realized after a drag preview skipped them sync here, so the
            // template bindings (bubble and activity MaxWidth) start current.
            if (column.DataContext is ChatMessageItem message)
            {
                message.ContentWidth = ConversationWidthState.Instance.ContentWidth;
            }

            if (ChatListView is null || ChatListView.ActualWidth <= 0)
            {
                return;
            }

            // Same slot the width handles are placed against (ConversationColumnBounds).
            double viewport = ConversationColumnBounds.SlotWidth(
                ChatListView.ActualWidth, ChatListView.Padding.Left, ChatListView.Padding.Right, _sidePanelReserveWidth);
            column.Width = Math.Min(ConversationWidthState.Instance.ContentWidth, viewport);
            column.Margin = new Thickness(0, 0, _sidePanelReserveWidth, 0);
        }

        /// <summary>
        /// Sizes the rows the list has realized, never the whole history: a row realized
        /// later takes the current width in <see cref="LayoutMessageColumn"/>. While a width
        /// drag is live (<paramref name="onScreenOnly"/>) only the rows in the viewport are
        /// laid out; the realized rows above and below follow once, when the drag ends, so a
        /// long session neither reflows off-screen text every frame nor jumps the scroll bar.
        /// </summary>
        private void LayoutRealizedMessageColumns(bool onScreenOnly = false)
        {
            if (ChatListView?.ItemsPanelRoot is not ItemsStackPanel panel || Messages.Count == 0)
            {
                return;
            }

            if (onScreenOnly && panel.FirstVisibleIndex >= 0 && panel.LastVisibleIndex >= panel.FirstVisibleIndex)
            {
                for (var i = panel.FirstVisibleIndex; i <= panel.LastVisibleIndex; i++)
                {
                    if (ChatListView.ContainerFromIndex(i) is ListViewItem container) LayoutContainerColumn(container);
                }

                return;
            }

            foreach (var child in panel.Children)
            {
                if (child is ListViewItem container) LayoutContainerColumn(container);
            }
        }

        private void LayoutContainerColumn(ListViewItem container)
        {
            if (container.ContentTemplateRoot is FrameworkElement root
                && root.FindName("MessageColumn") is FrameworkElement column)
            {
                LayoutMessageColumn(column);
            }
        }

        /// <summary>
        /// Keeps realized columns clear of the side panel without changing their width, so
        /// the text is not re-measured again until the deferred transcript layout runs.
        /// An unchanged reserve touches nothing.
        /// </summary>
        private void PositionRealizedMessageColumnsForReserve()
        {
            if (ChatListView?.ItemsPanelRoot is not ItemsStackPanel panel) return;
            foreach (var child in panel.Children)
            {
                if (child is not ListViewItem container
                    || container.ContentTemplateRoot is not FrameworkElement root
                    || root.FindName("MessageColumn") is not FrameworkElement column
                    || column.DataContext is ChatMessageItem { IsObserved: true }
                    || Math.Abs(column.Margin.Right - _sidePanelReserveWidth) < 0.5)
                {
                    continue;
                }

                column.Margin = new Thickness(0, 0, _sidePanelReserveWidth, 0);
            }
        }
        private void OnCopyMessageContentClick(object sender, RoutedEventArgs e) => TryCopyMessage(sender);

        private static bool TryCopyMessage(object sender)
        {
            if (sender is not FrameworkElement { Tag: ChatMessageItem msg } || string.IsNullOrEmpty(msg.Content))
            {
                return false;
            }

            try
            {
                var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
                package.SetText(msg.Content);
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
                return true;
            }
            catch (Exception ex)
            {
                GuiDiagnosticWriter.AppendTraceLine($"[ChatView] Error copying content: {ex.Message}");
                return false;
            }
        }

        private async void OnRewindToMessageClick(object sender, RoutedEventArgs e)
        {
            if (_apiService is not { } api || sender is not FrameworkElement { Tag: ChatMessageItem { IsObserved: false } message }) return;
            var sessionId = _activeSessionId;
            var generation = _sessionOpenGeneration;
            bool OwnsSession() => !_scrollingDisposed && generation == _sessionOpenGeneration
                && sessionId == _activeSessionId && ReferenceEquals(api, _apiService);
            bool rowBelongs = Messages.Contains(message) && message.SessionId == sessionId;

            // The files the rewound turns changed can go back too (ADR 0059): ask first, but only
            // when the rewind could start at all; the presenter reports every other refusal.
            var restoreFiles = false;
            RewindFileReport? restored = null;
            if (SessionHistoryPresenter.EvaluateRewind(_isSessionHistoryLoading,
                    _sessionHistoryPresenter.IsRewindInProgress || _sessionHistoryPresenter.IsActionPending,
                    IsActiveAgentRunPending(), message.SourceMessageIndex is >= 0, rowBelongs) == RewindEligibility.Allowed)
            {
                var preview = await api.PreviewRewindAsync(sessionId, message.SourceMessageIndex!.Value);
                if (!OwnsSession()) return;
                if (preview is null)
                {
                    ShowAgentInlineStatus("Could not check which files this rewind would restore. Try again.");
                    return;
                }

                if (preview.NeedsChoice)
                {
                    var choice = await ConfirmRewindFilesAsync(preview);
                    if (choice is null || !OwnsSession()) return;
                    restoreFiles = choice.Value;
                }
            }

            var rewound = await _sessionHistoryPresenter.RewindAsync(
                sessionId,
                message.SourceMessageIndex,
                _isSessionHistoryLoading,
                IsActiveAgentRunPending(),
                rowBelongs,
                OwnsSession,
                restoreFiles
                    ? async (id, index) => (restored = await api.RewindSessionWithFilesAsync(id, index)) is not null
                    : api.RewindSessionAsync,
                async () => await ReloadSessionHistoryAsync(CancellationToken.None, preserveLiveTurn: false) is not null,
                _sessionHistoryPresenter.IsActionPending,
                () => ShowAgentInlineStatus("Finish or stop the current turn before rewinding."),
                () => ShowAgentInlineStatus("This row has no saved message to rewind to. Reopen the session to refresh history."),
                () => ShowAgentInlineStatus("Could not rewind the session. Try again."),
                ex => GuiDiagnosticWriter.AppendTraceLine($"[ChatView] Error rewinding session: {ex.Message}"));
            if (rewound && OwnsSession() && restored?.ResultSummary() is { } summary) ShowAgentInlineStatus(summary);
        }

        /// <summary>
        /// Lists what a rewind would do to the files and asks whether to restore them. Returns
        /// true for chat and files, false for chat only, and null when the user cancels.
        /// </summary>
        private async Task<bool?> ConfirmRewindFilesAsync(RewindFileReport preview)
        {
            if (XamlRoot is not { } xamlRoot) return null;
            var body = new StackPanel { Spacing = 8, MaxWidth = 520 };
            body.Children.Add(new TextBlock
            {
                Text = preview.CanRestore
                    ? "Messages after this one will be removed. Files the agent changed after it can go back to how they were:"
                    : "Messages after this one will be removed. None of the files the agent changed after it can be restored:",
                TextWrapping = TextWrapping.Wrap,
            });
            var list = new StackPanel { Spacing = 2 };
            foreach (var line in preview.PreviewLines())
            {
                list.Children.Add(new TextBlock
                {
                    Text = line,
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = AppearanceResources.ScaleFont(12),
                });
            }

            body.Children.Add(new ScrollViewer { Content = list, MaxHeight = 240 });
            body.Children.Add(new TextBlock
            {
                Text = "Changes made by terminal or git commands are not undone.",
                TextWrapping = TextWrapping.Wrap,
                FontSize = AppearanceResources.ScaleFont(12),
                Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["RuMutedBrush"],
            });
            var dialog = new ContentDialog
            {
                Title = "Rewind to here",
                Content = body,
                PrimaryButtonText = preview.CanRestore ? "Rewind chat and files" : string.Empty,
                SecondaryButtonText = "Rewind chat only",
                CloseButtonText = "Cancel",
                DefaultButton = preview.CanRestore ? ContentDialogButton.Primary : ContentDialogButton.Secondary,
                XamlRoot = xamlRoot,
            };
            return await ContentDialogGate.ShowAsync(dialog) switch
            {
                ContentDialogResult.Primary => true,
                ContentDialogResult.Secondary => false,
                _ => null,
            };
        }

        public void Dispose()
        {
            StopTodoMotion();
            ClearChangeNavigation();
            SidePanel.SubagentsChanged -= OnSubagentsChanged;
            DisposeMainSubagentView();
        SidePanel.DisposeSubagents();
            ModelSelection.PickerProjectionReady -= OnModelSelectionPickerReady;
            ModelSelection.SelectionChanged -= OnModelSelectionChanged;
            ModelSelection.Dispose();
            RunPanel.PropertyChanged -= OnRunPanelPropertyChanged;
            RunPanel.ApprovalArrived -= OnRunPanelApprovalArrived;
            RunPanel.QuestionArrived -= OnRunPanelQuestionArrived;
            RunPanel.TrustPromptRequested -= OnRunPanelTrustPromptRequested;
            RunPanel.LocalStatusShown -= OnRunPanelLocalStatusShown;
            RunPanel.LocalStatusCleared -= OnRunPanelLocalStatusCleared;
            TrustPanel.DecisionRequested -= OnTrustPanelDecisionRequested;
            DismissWorkspaceTrustCard();
            StopTaskRefreshTimer();
            DisposeMessageRail();
            DisposeChatHeader();
            SidePanel?.CancelVisibilityAnimations();
            _taskRefreshCancellation?.Cancel();
            _taskRefreshCancellation?.Dispose();
            _taskRefreshCancellation = null;
            // Thumbnail reads are view-scoped: stop waiting on any image payload now.
            _toolImageViewLifetime?.Cancel();
            _toolImageViewLifetime?.Dispose();
            _toolImageViewLifetime = null;
            DisposeChatScrolling();
            SidePanel?.ShutdownTerminal();
            SidePanel?.ShutdownPreview();
            Services.SandboxRenderer.Shared.Shutdown();
            _sessionPresentation.Dispose();
            if (_contextMeterTimer is not null)
            {
                _contextMeterTimer.Tick -= OnContextMeterTimerTick;
                _contextMeterTimer.Stop();
                _contextMeterTimer = null;
            }
            StopDeferredTranscriptReflow();
            _contextMeterScheduled = false;
            TranscriptTypography.Instance.PropertyChanged -= OnTranscriptTypographyChanged;
            AgentActivityDisplayPreferences.Instance.PropertyChanged -= OnActivityDisplayPreferenceChanged;
            Composer.Queue.Items.CollectionChanged -= OnQueuedTurnsChanged;
            Composer.TextReplaced -= OnComposerTextReplaced;
            Composer.ReferencesChanged -= OnComposerReferencesChanged;
            if (_composerReferenceScrollViewer is not null)
            {
                _composerReferenceScrollViewer.ViewChanged -= OnComposerReferenceScrollChanged;
                _composerReferenceScrollViewer = null;
            }
            Messages.CollectionChanged -= OnMessagesChanged;
            RootGrid.SizeChanged -= OnRootGridSizeChanged;
            ChatListView.ContainerContentChanging -= OnChatContainerContentChanging;
            this.Loaded -= OnChatViewLoaded;
            if (_providerCatalogController != null)
            {
                var catalog = _providerCatalogController;
                bool owns = _ownsProviderCatalogController;
                _providerCatalogController = null;
                if (owns)
                {
                    // Never block the UI thread on async disposal: every await
                    // inside the controller uses ConfigureAwait(false), so the
                    // task completes independently and a fault is only logged.
                    GuiDiagnosticWriter.DisposeInBackground(catalog, "[ChatView] Catalog");
                }
            }
            if (_groupedCatalogs != null)
            {
                var grouped = _groupedCatalogs;
                bool ownsGrouped = _ownsGroupedCatalogs;
                _groupedCatalogs = null;
                if (ownsGrouped)
                {
                    GuiDiagnosticWriter.DisposeInBackground(grouped, "[ChatView] Grouped catalog");
                }
            }
            if (_agentController is not null)
            {
                _agentController.PropertyChanged -= OnAgentControllerChanged;
                _agentController.ActivityReceived -= OnAgentActivityReceived;
                _agentController.SummaryReceived -= OnAgentSummaryReceived;
                _agentController.AssistantDeltaReceived -= OnAgentAssistantDeltaReceived;
                _agentController.ToolOutputReceived -= OnAgentToolOutputReceived;
                _agentController.UsageReceived -= OnAgentUsageReceived;
                _agentController.ContextStepStarted -= OnAgentContextStepStarted;
                _agentController.ModelStepCompleted -= OnAgentModelStepCompleted;
                _agentController.ContextCompacted -= OnAgentContextCompacted;
                _agentController.ContextEstimateReceived -= OnContextEstimateReceived;
                _agentController.SubagentsChanged -= OnAgentSubagentsChanged;
                _agentController.RunAdopted -= OnAgentRunAdopted;
                _agentController.ReasoningPreviewReceived -= OnAgentReasoningPreviewReceived;
            }
            StopAllTextSweeps();
            DetachWaveTimer();
            DetachContextHoverTimer();
            ClearAgentActivities();
            if (_activityFlushTimer != null)
            {
                _activityFlushTimer.Stop();
                _activityFlushTimer.Tick -= OnActivityFlushTick;
                _activityFlushTimer = null;
            }
        }

        private void DetachWaveTimer()
        {
            StopAllTextSweeps();
            if (_waveTimer != null)
            {
                _waveTimer.Tick -= OnWaveTimerTick;
                _waveTimer = null;
            }
        }

        private void DetachContextHoverTimer()
        {
            if (AttachImageButton is not null)
            {
                AttachImageButton.PointerEntered -= OnAttachImagePointerEntered;
                AttachImageButton.PointerExited -= OnAttachImagePointerExited;
            }
            if (ContextMeterButton is not null)
            {
                ContextMeterButton.PointerEntered -= OnContextMeterPointerEntered;
                ContextMeterButton.PointerExited -= OnContextMeterPointerExited;
            }
            if (_contextHoverTimer is not null)
            {
                _contextHoverTimer.Tick -= OnContextHoverTimerTick;
                _contextHoverTimer.Stop();
                _contextHoverTimer = null;
            }
        }
    }
}
