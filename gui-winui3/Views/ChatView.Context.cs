using System;
using System.Linq;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RuApp.Models;
using RuApp.Services;

namespace RuApp.Views
{
    public sealed partial class ChatView
    {
        private bool _suppressContextUsageUpdate;

        private void OnAgentContextStepStarted(object? sender, AgentModelStepStartedEventArgs step)
        {
            if (!DispatcherQueue.HasThreadAccess)
            {
                DispatcherQueue.TryEnqueue(() => OnAgentContextStepStarted(sender, step));
                return;
            }
            if (_agentController?.CurrentRun is not { } run
                || run.RunId != step.RunId || run.SessionId != _activeSessionId || run.SessionId != step.SessionId) return;
            _retainedContextMeter.ScopeToRun(run, _activeSessionId);
            _retainedContextMeter.ObserveModelStep(step.RunId, step.SessionId, step.Sequence, step.ModelStepId);
        }

        public void UpdateContextUsage(bool force = false)
        {
            if (_suppressContextUsageUpdate) return;
            // Ahead of the throttle: a model switch or a run ending must not be dropped.
            RefreshQuotaCard();
            // This walks the whole transcript, so running it on every streamed
            // snapshot turns chat history length into per-frame UI cost and
            // starves the activity feed. A one-second-old meter is plenty fresh.
            // Session open refills the transcript inside this window after
            // clearing it, so it repaints by force once history lands.
            long now = Environment.TickCount64;
            if (!force && now - _lastContextUsageTick < ContextUsageMinIntervalMs)
            {
                return;
            }

            _lastContextUsageTick = now;
            var retainedRun = _agentController?.CurrentRun;
            if (retainedRun is null || retainedRun.SessionId != _activeSessionId)
                retainedRun = _activeAgentUsage?.ContextSnapshotRun is { } saved && saved.SessionId == _activeSessionId ? saved : null;
            bool isRetainedRun = retainedRun is not null
                && string.Equals(retainedRun.SessionId, _activeSessionId, StringComparison.Ordinal);
            _retainedContextMeter.ScopeToRun(isRetainedRun ? retainedRun : null, _activeSessionId);
            if (retainedRun is not null && ReferenceEquals(retainedRun, _activeAgentUsage?.ContextSnapshotRun))
                _retainedContextMeter.RestoreUsage(retainedRun.RunId, retainedRun.SessionId, retainedRun.ProviderProtocol, _activeAgentUsage!);
            int? retainedContextWindow = RetainedRunPresentation.PublishedContextWindow(retainedRun, _activeSessionId);
            int? selectedCatalogWindow = ModelSelection.ContextLength();
            int? meterContextWindow = RetainedRunPresentation.MeterContextWindow(
                isRetainedRun, retainedContextWindow, selectedCatalogWindow);
            int maxTokens = meterContextWindow ?? 0;
            string displayLimit = ModelContextSpecs.FormatPublishedContext(meterContextWindow) ?? string.Empty;
            if (isRetainedRun)
            {
                RetainedRunIdentityText.Text = RetainedRunPresentation.Identity(retainedRun!);
                RetainedRunToolTip.IsEnabled = true;
            }
            else
            {
                RetainedRunIdentityText.Text = string.Empty;
                RetainedRunToolTip.IsEnabled = false;
            }

            // Include draft input so the meter moves while typing, not only after send.
            string draftText = string.Empty;
            try
            {
                draftText = ChatInputTextBox?.Text ?? string.Empty;
            }
            catch
            {
                // Input box may not be ready during init; estimate stays history-only.
            }

            var measured = _retainedContextMeter.Measure(
                // Notices are the app's own messages; the model never receives them.
                Messages.Where(message => !ChatNotices.IsNotice(message)).Select(message => (
                    (string?)message.Content,
                    message.Attachments?.Count(attachment => attachment.IsImage) ?? 0,
                    message.Attachments?.Where(attachment => !attachment.IsImage)
                        .Sum(attachment => attachment.TextContent?.Length ?? 0) ?? 0)).ToList(),
                draftText,
                Composer.ImageCount,
                Composer.Attachments.Where(attachment => !attachment.IsImage)
                    .Sum(attachment => attachment.TextContent?.Length ?? 0),
                replyTailCharacters: FinishedReplyTailCharacters(),
                baselineModel: isRetainedRun ? retainedRun!.ProviderModel : ModelSelection.DisplayModel);


            int estimatedTokens = measured.UsedTokens;
            if (!measured.HasKnownHistoryBoundary) { maxTokens = 0; displayLimit = string.Empty; }
            var meter = AgentContextMeterPolicy.Evaluate(maxTokens, displayLimit, estimatedTokens, 0);
            int usedTokens = meter.UsedTokens;
            int draftEstimate = ModelContextSpecs.EstimateTokens(draftText.Length
                + Composer.Attachments.Where(item => !item.IsImage).Sum(item => item.TextContent?.Length ?? 0), Composer.ImageCount);
            var reading = ContextPanelPresenter.Project(
                _retainedContextMeter.ContextTokens,
                draftEstimate,
                measured.EstimatedTokens,
                measured.HasKnownHistoryBoundary,
                requestFailed: string.Equals(retainedRun?.Status, "failed", StringComparison.OrdinalIgnoreCase),
                hasReportedUsage: _retainedContextMeter.HasReportedUsage,
                baselineTokens: measured.BaselineTokens);
            PaintContextBreakdown(reading, usedTokens, meter.MaximumTokens, measured.BaselineTokens);
            AutomationProperties.SetHelpText(ContextMeterButton,
                (isRetainedRun ? RetainedRunIdentityText.Text + ". " : string.Empty)
                + (reading.NextRequestOnly
                    ? $"Context estimated for the next request ~{ModelContextSpecs.FormatTokens(usedTokens)} tokens"
                    : $"Context used ~{ModelContextSpecs.FormatTokens(usedTokens)} tokens")
                + ContextCompactionNote(meter.MaximumTokens) + ". "
                + $"System prompt {reading.System}; Tool definitions {reading.Tools}; Messages {reading.Messages}. "
                + reading.Note);

            if (meter.HasBudget)
            {
                double percentage = meter.Percentage;

                ContextProgressRing.Value = percentage;

                var brush = meter.Severity switch
                {
                    AgentContextMeterSeverity.Danger =>
                        (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["RuDangerBrush"],
                    AgentContextMeterSeverity.Warning =>
                        (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["RuWarningBrush"],
                    _ => (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["RuAccentBrush"],
                };

                ContextProgressRing.Foreground = brush;

                ContextUsedLabel.Text = reading.NextRequestOnly
                    ? $"~{ModelContextSpecs.FormatTokens(usedTokens)} / {meter.DisplayLimit} (est.)"
                    : $"~{ModelContextSpecs.FormatTokens(usedTokens)} / {meter.DisplayLimit}";
                ContextPercentLabel.Text = percentage.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)
                    + (reading.NextRequestOnly ? "% est." : "% used");
                ContextPercentLabel.Foreground = meter.Severity == AgentContextMeterSeverity.Normal
                    ? (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["RuInkBrush"]
                    : brush;
            }
            else
            {
                ContextProgressRing.Value = 0;
                ContextUsedLabel.Text = $"~{ModelContextSpecs.FormatTokens(usedTokens)} tokens";
                ContextPercentLabel.Text = "Context unknown";
                ContextPercentLabel.Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["RuMutedBrush"];
            }
        }

        /// <summary>
        /// Where the run compacts, as a share of the window the meter shows, when the Host
        /// published the point for the current run. Compaction can also start earlier, when
        /// the retained history window fills, so this names the token trigger only.
        /// </summary>
        private string ContextCompactionNote(int maximumTokens)
        {
            if (maximumTokens <= 0 || _retainedContextMeter.CompactionTriggerTokens is not > 0) return string.Empty;
            double share = Math.Min(100, 100.0 * _retainedContextMeter.CompactionTriggerTokens.Value / maximumTokens);
            return " · compacts near " + share.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "%";
        }

        /// <summary>
        /// Visible characters of the finished reply the latest provider reading does not contain:
        /// the last message when it is an assistant reply and no turn is running. While a turn
        /// runs, the next step's estimate is about to measure everything, so there is no tail.
        /// </summary>
        private int FinishedReplyTailCharacters()
        {
            if (_agentController?.IsBusy == true || Messages.Count == 0) return 0;
            var last = Messages[^1];
            return string.Equals(last.Role, "assistant", StringComparison.Ordinal) ? last.Content?.Length ?? 0 : 0;
        }

        /// <summary>
        /// The window reading shown beside a session's usage total, for the session open in
        /// the chat only. Any other session has no current window, so it gets null.
        /// </summary>
        public string? ContextReadingFor(string sessionId)
        {
            if (!string.Equals(sessionId, _activeSessionId, StringComparison.Ordinal)) return null;
            var text = ContextUsedLabel.Text;
            return string.IsNullOrWhiteSpace(text) || text.StartsWith("~0 tokens", StringComparison.Ordinal) ? null : text;
        }

        private void PaintContextBreakdown(ContextPanelReading reading, int usedTokens, int maximumTokens, int baselineTokens)
        {
            ContextSystemLabel.Text = reading.System;
            ContextToolsLabel.Text = reading.Tools;
            ContextMessagesLabel.Text = reading.Messages;
            ContextBaseLabel.Text = baselineTokens > 0 ? "~" + ModelContextSpecs.FormatTokens(baselineTokens) : "—";
            ContextBaseRow.Visibility = !reading.HasBreakdown && baselineTokens > 0 ? Visibility.Visible : Visibility.Collapsed;
            ContextSystemRow.Visibility = reading.HasBreakdown ? Visibility.Visible : Visibility.Collapsed;
            ContextToolsRow.Visibility = reading.HasBreakdown ? Visibility.Visible : Visibility.Collapsed;
            ContextMessagesRow.Visibility = Visibility.Visible;
            ContextMessagesCaption.Text = reading.HasBreakdown ? "Msg" : "Messages";
            ContextSegments.Visibility = reading.HasBreakdown ? Visibility.Visible : Visibility.Collapsed;
            ContextBreakdownFill.Background = (Brush)Application.Current.Resources["RuMutedBrush"];
            ContextBreakdownFill.Visibility = maximumTokens > 0 && usedTokens > 0 ? Visibility.Visible : Visibility.Collapsed;
            ContextBreakdownBar.ColumnDefinitions[0].Width = new GridLength(Math.Clamp((double)usedTokens, 0, Math.Max(0, maximumTokens)), GridUnitType.Star);
            ContextBreakdownBar.ColumnDefinitions[1].Width = new GridLength(Math.Max(0L, (long)maximumTokens - usedTokens), GridUnitType.Star);
            ContextSegments.ColumnDefinitions[0].Width = new GridLength(reading.SystemWeight, GridUnitType.Star);
            ContextSegments.ColumnDefinitions[1].Width = new GridLength(reading.ToolWeight, GridUnitType.Star);
            ContextSegments.ColumnDefinitions[2].Width = new GridLength(reading.MessageWeight, GridUnitType.Star);
        }

        private void OnContextEstimateReceived(object? sender, AgentContextEstimateEventArgs args)
        {
            if (!DispatcherQueue.HasThreadAccess)
            {
                DispatcherQueue.TryEnqueue(() => OnContextEstimateReceived(sender, args));
                return;
            }
            if (_agentController?.CurrentRun is not { } run || run.RunId != args.RunId || run.SessionId != _activeSessionId) return;
            _retainedContextMeter.ScopeToRun(run, _activeSessionId);
            if (_retainedContextMeter.ObserveEstimate(args.RunId, args.SessionId, args.Estimate)) UpdateContextUsage(force: true);
        }

        private void OnChatInputTyping(object sender, TextChangedEventArgs e)
        {
            // A programmatic restore or inline reference edit saves its own coherent text + spans.
            if (!_replacingComposerText && !_applyingReferenceEdit)
            {
                Composer.EditDraft(_activeSessionId, ChatInputTextBox.Text);
            }
            ScheduleContextMeterUpdate();
        }

        private DispatcherQueueTimer? _contextMeterTimer;
        private bool _contextMeterScheduled;
        private long _lastContextUsageTick;
        private const long ContextUsageMinIntervalMs = 1000;

        private void ScheduleContextMeterUpdate()
        {
            if (_suppressContextUsageUpdate)
            {
                return;
            }

            if (_contextMeterTimer is null)
            {
                _contextMeterTimer = DispatcherQueue.CreateTimer();
                _contextMeterTimer.Interval = Services.UiTiming.ContextMeterDebounce;
                _contextMeterTimer.Tick += OnContextMeterTimerTick;
            }

            if (_contextMeterScheduled)
            {
                return;
            }

            _contextMeterScheduled = true;
            _contextMeterTimer.Start();
        }

        private void OnContextMeterTimerTick(object? sender, object e)
        {
            _contextMeterTimer?.Stop();
            _contextMeterScheduled = false;
            UpdateContextUsage();
        }
    }
}
