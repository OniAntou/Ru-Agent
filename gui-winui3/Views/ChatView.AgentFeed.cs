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
        private void OnAgentControllerChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (DispatcherQueue.HasThreadAccess)
            {
                UpdateAgentInlineState();
                if (e.PropertyName == nameof(AgentRunController.CurrentRun))
                {
                    UpdateContextUsage(force: true);
                }
                return;
            }

            DispatcherQueue.TryEnqueue(() =>
            {
                UpdateAgentInlineState();
                if (e.PropertyName == nameof(AgentRunController.CurrentRun))
                {
                    UpdateContextUsage(force: true);
                }
            });
        }

        private readonly List<PendingRunActivity> _pendingAgentActivities = new();
        private DispatcherQueueTimer? _activityFlushTimer;
        private DispatcherQueueTimer? _replyTextApplyTimer;
        private readonly Services.ReplyTextPacing _replyPacing = new();
        private AgentTurnTiming? _activeTurnTiming;

        private void OnAgentActivityReceived(object? sender, AgentRunActivityEventArgs activity)
        {
            if (DispatcherQueue.HasThreadAccess)
            {
                EnqueueAgentActivity(activity.Activity, activity.RunId, activity.OwnershipGeneration);
                return;
            }

            if (!DispatcherQueue.TryEnqueue(() => EnqueueAgentActivity(activity.Activity, activity.RunId, activity.OwnershipGeneration)))
            {
                GuiDiagnosticWriter.AppendTraceLine("[ChatView] Dropped activity frame: dispatcher queue rejected enqueue.");
            }
        }

        private void EnqueueAgentActivity(AgentActivityModel activity, string? runId = null, long ownershipGeneration = 0)
        {
            if (runId is not null
                && _agentController?.IsCurrentFeedOwner(runId, ownershipGeneration) != true)
            {
                return;
            }

            // An activity frame may arrive while the turn is armed but the
            // controller has not flipped busy yet (the Thinking Started frame
            // is published before the first model call completes): arm the
            // assistant anchor now so the first frames are never dropped.
            EnsureAgentActivityAnchor();
            _pendingAgentActivities.Add(new PendingRunActivity(activity, runId, ownershipGeneration));
            if (_pendingAgentActivities.Count == 1 && _activityFlushTimer?.IsRunning != true)
            {
                // Lone frame: render on the next dispatcher turn instead of
                // waiting out the batch window. Burst traffic still falls
                // through to the timer below and renders as one batch.
                if (DispatcherQueue.TryEnqueue(FlushAgentActivities))
                {
                    return;
                }
            }

            if (_activityFlushTimer is null)
            {
                _activityFlushTimer = DispatcherQueue.CreateTimer();
                _activityFlushTimer.Interval = Services.UiTiming.ActivityFlushBatch;
                _activityFlushTimer.Tick += OnActivityFlushTick;
            }

            if (!_activityFlushTimer.IsRunning)
            {
                _activityFlushTimer.Start();
            }
        }

        private void OnActivityFlushTick(Microsoft.UI.Dispatching.DispatcherQueueTimer? timer, object? _)
        {
            FlushAgentActivities();
        }

        private void FlushAgentActivities()
        {
            _activityFlushTimer?.Stop();
            if (_pendingAgentActivities.Count == 0)
            {
                return;
            }

            // Drain to a snapshot so re-entrant activity events during Apply
            // cannot mutate the collection mid-flush.
            var batch = _pendingAgentActivities.ToArray();
            _pendingAgentActivities.Clear();
            foreach (var activity in batch)
            {
                if (OwnsPendingActivity(activity))
                {
                    ApplyAgentActivity(activity.Activity);
                }
            }

            AgentActivityGrouper.Reconcile(AgentActivities);
            RefreshSidePanelEdits();
            ScrollChatToBottom();
        }

        /// <summary>
        /// The activity flush timer can lose the race with the run's terminal
        /// transition, and frames are ignored once the controller is idle: the
        /// last frame of a run would be dropped and a running row (for example
        /// "Thinking") would keep its progress affordance forever. Drain the
        /// queue without the idle gate, then settle anything still running.
        /// </summary>
        private void SettleAgentActivitiesAfterRun()
        {
            if (_pendingAgentActivities.Count > 0)
            {
                var queued = _pendingAgentActivities.ToArray();
                _pendingAgentActivities.Clear();
                foreach (var activity in queued)
                {
                    if (OwnsPendingActivity(activity))
                    {
                        ApplyAgentActivity(activity.Activity, allowWhenIdle: true);
                    }
                }
            }

            AgentActivityGrouper.SettleRunningRows(AgentActivities);
            AgentActivityGrouper.Reconcile(AgentActivities);
        }

        private void ApplyAgentActivity(AgentActivityModel activity, bool allowWhenIdle = false)
        {
            if (activity.Kind == RuAgent.Protocol.Harness.AgentActivityKind.Edit) _sidePanelEditsDirty = true;
            if ((!allowWhenIdle && !HasRunInHand())
                || string.IsNullOrWhiteSpace(activity.ActivityId))
            {
                return;
            }

            // A steer is the user's message, never a row of the run's work (ADR 0056). One
            // this window sent is already on screen; one sent elsewhere appears now.
            if (activity.Kind == RuAgent.Protocol.Harness.AgentActivityKind.Steer)
            {
                OnSteerDelivered(activity.ActivityId, activity.Detail);
                return;
            }

            var update = _agentActivityFeed.Apply(activity, AgentActivities);
            if (update is null)
            {
                return;
            }

            var item = update.Value.Item;
            // The run whose payloads hold the row's stored reasoning, read when it is opened.
            item.OwnerRunId ??= _agentController?.CurrentRun?.RunId;
            if (!update.Value.Added)
            {
                // Every frame is applied as it arrives. A completion used to be held
                // for a minimum window to hide the flicker of a short row, which read
                // as the feed standing still and then jumping: the row kept its
                // running affordance while the tool had already finished.
                if (update.Value.Changed)
                {
                    TrackTerminalOutputRow(item);
                }
            }
            else
            {
                // Arrival order is the harness's order, and the harness emits one
                // Thinking activity per model step keyed by that step's id, published
                // when the step starts — before any of the step's tools. So a Thinking
                // row can only ever arrive after a tool row when it belongs to a *later*
                // step, and it belongs at the bottom.
                //
                // It used to be walked backwards to just below the previous Thinking row
                // "so a settled Thinking row stays above the tool rows that followed it".
                // Nothing could benefit from that: the step's own row is always inserted
                // first, so the walk-back never fired for the case it was written for. It
                // only fired for a new step, where it put that step's failure above the
                // previous step's work — a run failing on step 2 read as though it had
                // failed before the tool it ran.
                FreezeTextSegmentForActivity(item);
                TrackTerminalOutputRow(item);
            }

            if (update.Value.TodoPanelItems is { } todoPanelItems)
            {
                UpdateTodoPanel(todoPanelItems);
            }
        }

        /// <summary>
        /// Remembers which terminal row is the one the output stream belongs to.
        /// </summary>
        /// <remarks>
        /// One command runs at a time, so the row still in the Started state is the row the
        /// next output chunk belongs to; a row that settled stops accepting chunks and keeps
        /// what it already captured.
        /// </remarks>
        private AgentActivityItem? _runningTerminalItem;

        private void TrackTerminalOutputRow(AgentActivityItem item)
        {
            if (item.Kind != RuAgent.Protocol.Harness.AgentActivityKind.Terminal)
            {
                return;
            }

            if (item.IsRunning)
            {
                _runningTerminalItem = item;
            }
            else if (ReferenceEquals(_runningTerminalItem, item))
            {
                _runningTerminalItem = null;
            }
        }

        /// <summary>
        /// Reattaches the live output stream to the running terminal row an adopted replay
        /// carries; replay rows never pass through TrackTerminalOutputRow.
        /// </summary>
        private void RestoreRunningTerminalItem() =>
            _runningTerminalItem = AgentActivityFeedPresenter.RunningTerminalRow(AgentActivities);

        /// <summary>
        /// Arms the live assistant bubble for activity-only progress while the
        /// turn is still being sent: SendCurrentMessageAsync holds
        /// _isSendingUserTurn across the whole create-run await, so the first
        /// SSE frames (Thinking Started) land before the controller flips busy
        /// or the first text delta arrives. A no-op once the anchor exists.
        /// </summary>
        private void EnsureAgentActivityAnchor()
        {
            if (_activeAgentAssistantMessage is not null || !_isSendingUserTurn)
            {
                return;
            }

            _activeAgentAssistantMessage = new ChatMessageItem
            {
                Role = "assistant",
                Content = string.Empty,
                IsStreaming = true,
                SessionId = _activeSessionId,
            };
            _activeAgentAssistantMessage.AgentActivities = AgentActivities;
            _segmentFrozenLength = 0;
            Messages.Add(_activeAgentAssistantMessage);
        }

        /// <summary>
        /// Freezes the prose that arrived before a new activity into a settled
        /// text segment, so the feed stays chronological: narration above, the
        /// tool row below it, fresh prose in a new live tail. Only touches the
        /// active message while it still shares the live activity collection.
        /// </summary>
        private void FreezeTextSegmentForActivity(AgentActivityItem item)
        {
            var message = _activeAgentAssistantMessage;
            if (message is null || !ReferenceEquals(message.AgentActivities, AgentActivities))
            {
                return;
            }

            _replyRenderScheduler.ApplyPending();
            FlushPendingReplyText();
            var splitAt = AgentLiveSegmentBuilder.Freeze(message, item, _segmentFrozenLength);
            _activitySplitOffsetById[item.ActivityId] = splitAt;
            _segmentFrozenLength = splitAt;
        }

        private void UpdateLiveTailText(ChatMessageItem? message)
        {
            if (message?.Segments is { Count: > 0 } segments
                && segments[^1] is TextSegment tail)
            {
                var content = message.Content ?? string.Empty;
                var frozen = Math.Min(_segmentFrozenLength, content.Length);
                tail.Text = content.Substring(frozen);
            }
        }

        private List<ActivitySplitOffset> TakeSplitOffsetSnapshot(IEnumerable<AgentActivityItem> items)
        {
            var snapshot = new List<ActivitySplitOffset>();
            foreach (var item in items)
            {
                if (item != null && _activitySplitOffsetById.TryGetValue(item.ActivityId, out var offset))
                {
                    snapshot.Add(new ActivitySplitOffset(item.ActivityId, offset));
                }
            }

            return snapshot;
        }

        private static void SyncSegmentErrorState(ChatMessageItem message)
        {
            if (message.Segments is null)
            {
                return;
            }

            foreach (var segment in message.Segments)
            {
                if (segment is TextSegment text)
                {
                    text.IsError = message.IsError;
                }
            }
        }

        private static void RebuildMessageSegments(ChatMessageItem message)
        {
            if (message.AgentActivities is { Count: > 0 } activities
                && message.ActivitySplitOffsets != null
                && !string.IsNullOrEmpty(message.Content))
            {
                message.Segments = new ObservableCollection<AssistantSegment>(
                    ActivitySegmenter.BuildSettled(message.Content, activities, message.ActivitySplitOffsets));
                SyncSegmentErrorState(message);
            }
            else
            {
                message.Segments = null;
            }
        }

        private void OnAgentSummaryReceived(object? sender, AgentRunSummaryEventArgs summary)
        {
            if (DispatcherQueue.HasThreadAccess)
            {
                if (_agentController?.IsCurrentFeedOwner(summary.RunId, summary.OwnershipGeneration) == true)
                {
                    ApplyAgentRunSummary(summary.Summary);
                }
                return;
            }

            DispatcherQueue.TryEnqueue(() =>
            {
                if (_agentController?.IsCurrentFeedOwner(summary.RunId, summary.OwnershipGeneration) == true)
                {
                    ApplyAgentRunSummary(summary.Summary);
                }
            });
        }

        private void ApplyAgentRunSummary(AgentRunSummaryModel summary)
        {
            if (!AgentRunActivityPolicy.Evaluate(SnapshotRunActivity()).IsSessionBusy)
            {
                return;
            }

            var item = new AgentRunSummaryItem(summary);
            if (item.IsFailure && HasRenderedAgentReply())
            {
                // A transient assistant reply may already be visible when the
                // history/outbox finalization reports a late failure. The reply
                // is the user-visible result of this turn; do not add noise
                // after it.
                return;
            }

            // The terminal summary adds nothing to the transcript. The feed already
            // said what happened: a run that fails on a model step leaves a settled
            // row reading "Failed: <reason>" in the same list as the work that
            // preceded it. The card repeated that as a separate red block under the
            // transcript, and repeated it again after a reload.
            //
            // Two copies of one fact is worse than one: the second arrives lower on
            // the screen than the work it explains, so it reads as a new event rather
            // than as the verdict on the rows above it. Success and cancelled runs
            // already added nothing here, so a failure no longer needs a card either —
            // the two outcomes are now treated alike, which they always were in the
            // run's own accounting.
        }

        private void OnAgentAssistantDeltaReceived(object? sender, AgentAssistantDeltaModel delta)
        {
            if (!DispatcherQueue.HasThreadAccess)
            {
                DispatcherQueue.TryEnqueue(() => OnAgentAssistantDeltaReceived(sender, delta));
                return;
            }

            AgentRunModel? run = _agentController?.CurrentRun;
            if (run is null || !HasRunInHand())
            {
                return;
            }

            ChatMessageItem? activeAssistantMessage;
            string? activeRunId;
            lock (_accumulatorLock)
            {
                activeAssistantMessage = _activeAgentAssistantMessage;
                activeRunId = _activeAgentRunId;
            }
            if (activeAssistantMessage is null)
            {
                EnsureAgentActivityAnchor();
                lock (_accumulatorLock)
                {
                    activeAssistantMessage = _activeAgentAssistantMessage;
                }
                if (activeAssistantMessage is null)
                {
                    return;
                }
            }

            activeRunId ??= run.RunId;
            activeAssistantMessage.SourceRunId ??= activeRunId;
            lock (_accumulatorLock)
            {
                _activeAgentRunId = activeRunId;
                _replyAccumulator.Rebind(_activeSessionId, activeRunId);
            }
            if (!string.Equals(activeRunId, run.RunId, StringComparison.Ordinal))
            {
                return;
            }

            // Activities are batched separately from text rendering. Drain the
            // earlier activity frames before accepting text from a later step.
            FlushAgentActivities();
            bool accepted = delta.IsReset
                ? _replyAccumulator.TryReset(run.RunId, delta.ModelStepId, delta.TransientSequence)
                : _replyAccumulator.TryAppend(run.RunId, delta.ModelStepId, delta.TransientSequence, delta.Text);
            if (!accepted) return;

            _activeAgentReplyReceived = true;
            if (!delta.IsReset && !string.IsNullOrWhiteSpace(delta.Text))
                _activeTurnTiming?.MarkFirstDelta();
            _replyRenderScheduler.Schedule();
        }

        /// <summary>
        /// One absolute line of the running thinking row. A frame for a row this feed has
        /// not seen yet first drains the batched activity frames; if its start frame was
        /// missed altogether (a run reopened while the model was already thinking), the
        /// first preview recovers the row so the line and its progress affordance show
        /// before the step completes. A reset clears the line.
        /// </summary>
        private sealed record PendingThinkingPreview(AgentReasoningPreviewModel Model, string? RunId, string? SessionId);
        private readonly Dictionary<string, PendingThinkingPreview> _pendingThinkingPreviews = new(StringComparer.Ordinal);
        private bool _thinkingPreviewDrainQueued;

        /// <remarks>
        /// Frames are coalesced: only the newest line per row is kept and they are applied in
        /// one dispatcher turn, so a burst of paragraphs costs one layout pass, not one each.
        /// </remarks>
        private void OnAgentReasoningPreviewReceived(object? sender, AgentReasoningPreviewModel model)
        {
            var run = _agentController?.CurrentRun;
            var pending = new PendingThinkingPreview(model, run?.RunId, run?.SessionId);
            lock (_pendingThinkingPreviews)
            {
                _pendingThinkingPreviews[model.ActivityId] = pending;
                if (_thinkingPreviewDrainQueued) return;
                _thinkingPreviewDrainQueued = true;
            }

            if (!DispatcherQueue.TryEnqueue(DrainThinkingPreviews))
            {
                lock (_pendingThinkingPreviews) _thinkingPreviewDrainQueued = false;
            }
        }

        private void DrainThinkingPreviews()
        {
            PendingThinkingPreview[] frames;
            lock (_pendingThinkingPreviews)
            {
                frames = _pendingThinkingPreviews.Values.ToArray();
                _pendingThinkingPreviews.Clear();
                _thinkingPreviewDrainQueued = false;
            }

            if (_agentController?.CurrentRun is not { } currentRun || !HasRunInHand()) return;
            foreach (var pending in frames)
            {
                var model = pending.Model;
                var text = model.IsReset ? string.Empty : model.Text;
                if (_agentActivityFeed.ApplyThinkingPreview(model.ActivityId, text)) continue;
                // The frame can arrive in the same turn as the batched activity frame that
                // creates its row: drain those once, then apply the line.
                FlushAgentActivities();
                if (_agentActivityFeed.ApplyThinkingPreview(model.ActivityId, text)) continue;

                // Adopting a run replays its in-progress Thinking row and the Host keeps
                // that replay ahead of previews. This fallback covers a missed start
                // frame (for example a race on an older Host): the preview names the
                // exact row identity, so the real completion frame updates this row.
                // A reset carries no line and never creates a row; nor may a preview
                // queued for an earlier run or session recover one here.
                var run = _agentController?.CurrentRun;
                if (model.IsReset
                    || run is null
                    || !string.Equals(pending.RunId, run.RunId, StringComparison.Ordinal)
                    || !string.Equals(pending.SessionId, _activeSessionId, StringComparison.Ordinal)
                    || !ReferenceEquals(run, currentRun)
                    || AgentActivityFeedPresenter.ThinkingFromPreview(model, run, _activeSessionId) is not { } recovered)
                {
                    continue;
                }

                // Apply directly on this dispatcher turn: the run/session stamp above
                // already proved ownership, so the recovered row needs no null-run queue
                // bypass. The same effects as a flushed live frame keep the feed ordered.
                EnsureAgentActivityAnchor();
                ApplyAgentActivity(recovered);
                AgentActivityGrouper.Reconcile(AgentActivities);
                RefreshSidePanelEdits();
                ScrollChatToBottom();
                _agentActivityFeed.ApplyThinkingPreview(model.ActivityId, text);
            }
        }

        private void OnAgentUsageReceived(object? sender, AgentUsageReceivedEventArgs usage)
        {
            if (!DispatcherQueue.HasThreadAccess)
            {
                DispatcherQueue.TryEnqueue(() => OnAgentUsageReceived(sender, usage));
                return;
            }

            if (_agentController?.CurrentRun is not { } run
                || !string.Equals(run.RunId, usage.RunId, StringComparison.Ordinal)
                || !string.Equals(run.SessionId, usage.SessionId, StringComparison.Ordinal))
            {
                return;
            }

            _retainedContextMeter.ObserveUsage(
                usage.RunId,
                usage.SessionId,
                usage.Sequence,
                run.ProviderProtocol,
                usage.Usage,
                usage.ModelStepId);

            _activeAgentUsage = usage.Usage;
            if (_activeAgentAssistantMessage is not null)
            {
                _activeAgentAssistantMessage.Usage = usage.Usage;
            }
            else
            {
                // The turn already completed and history was reloaded before the
                // usage payload arrived. Patch the last assistant bubble that was
                // rendered without usage so the footer does not go missing.
                for (int index = Messages.Count - 1; index >= 0; index--)
                {
                    var item = Messages[index];
                    if (string.Equals(item.Role, "assistant", StringComparison.Ordinal)
                        && item.Usage is null)
                    {
                        item.Usage = usage.Usage;
                        break;
                    }
                }
            }
            UpdateContextUsage();
        }

        private void OnAgentModelStepCompleted(object? sender, AgentModelStepCompletedEventArgs completed)
        {
            if (!DispatcherQueue.HasThreadAccess)
            {
                DispatcherQueue.TryEnqueue(() => OnAgentModelStepCompleted(sender, completed));
                return;
            }

            if (completed.ModelStepId is not { Length: > 0 } stepId
                || _agentController?.CurrentRun is not { } run
                || !string.Equals(run.RunId, completed.RunId, StringComparison.Ordinal)
                || !string.Equals(run.SessionId, _activeSessionId, StringComparison.Ordinal)
                || !HasRunInHand())
            {
                return;
            }

            // The durable completion outlives the transient activity frame that normally
            // settles the row. Settle only a still-running row, so replayed/settled
            // duration, reasoning and detail are never erased.
            if (_agentActivityFeed.SettleThinking(
                    AgentActivityIdentity.FromSource(stepId), AgentActivities))
            {
                AgentActivityGrouper.Reconcile(AgentActivities);
                ScrollChatToBottom();
            }
        }

        private bool OwnsPendingActivity(PendingRunActivity activity) =>
            activity.RunId is null
            || _agentController?.IsCurrentFeedOwner(activity.RunId, activity.OwnershipGeneration) == true;

        private sealed record PendingRunActivity(AgentActivityModel Activity, string? RunId, long OwnershipGeneration);

        private void OnAgentContextCompacted(object? sender, AgentRunContextCompactedEventArgs compacted)
        {
            if (!DispatcherQueue.HasThreadAccess)
            {
                DispatcherQueue.TryEnqueue(() => OnAgentContextCompacted(sender, compacted));
                return;
            }

            if (_agentController?.CurrentRun is not { } run
                || !string.Equals(run.RunId, compacted.RunId, StringComparison.Ordinal)
                || !string.Equals(run.SessionId, compacted.SessionId, StringComparison.Ordinal)
                || !string.Equals(run.SessionId, _activeSessionId, StringComparison.Ordinal))
            {
                return;
            }

            if (compacted.Sequence is not { } sequence)
            {
                return;
            }

            EnqueueAgentActivity(
                AgentRunEvidenceActivityMapper.Compaction(compacted.RunId, sequence),
                compacted.RunId,
                compacted.OwnershipGeneration);
            _retainedContextMeter.ScopeToRun(run, _activeSessionId);
            _retainedContextMeter.ObserveCompaction(run.RunId, run.SessionId, sequence, Messages.Count);
            UpdateContextUsage(force: true);
        }

        private void OnAgentRunAdopted(object? sender, AgentRunAdoptedEventArgs adopted)
        {
            if (!DispatcherQueue.HasThreadAccess)
            {
                DispatcherQueue.TryEnqueue(() => OnAgentRunAdopted(sender, adopted));
                return;
            }

            if (!string.Equals(adopted.Run.SessionId, _activeSessionId, StringComparison.Ordinal)
                || _agentController?.CurrentRun is not { } currentRun
                || !string.Equals(currentRun.RunId, adopted.Run.RunId, StringComparison.Ordinal)
                || IsTerminalStatus(currentRun.Status))
            {
                return;
            }

            bool alreadyAdopted = string.Equals(_activeAgentRunId, adopted.Run.RunId, StringComparison.Ordinal)
                && _activeAgentAssistantMessage is { IsStreaming: true } current
                && string.Equals(current.SourceRunId, adopted.Run.RunId, StringComparison.Ordinal);
            if (!alreadyAdopted)
            {
                // A dispatcher callback from an earlier ownership generation must
                // not later apply text into the newly adopted run's bubble.
                _replyRenderScheduler.Invalidate();
            }

            // The adopted bubble's text seeds the accumulator, so none of it may still be pacing.
            FlushPendingReplyText();
            _activeAgentRunId = adopted.Run.RunId;
            _activeAgentAssistantMessage = ActiveRunTranscriptProjection.Adopt(
                Messages,
                AgentActivities,
                adopted.Run.SessionId,
                adopted.Run.RunId,
                DateTimeOffset.TryParse(adopted.Run.CreatedAt, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.RoundtripKind, out var runCreated)
                    ? runCreated.LocalDateTime
                    : null);
            if (!alreadyAdopted)
            {
                RestoreRunningTerminalItem();
                // Replayed segments carry no live tail: attach an empty one after the
                // replayed prose/activity rows so deltas for the current step render.
                AgentLiveSegmentBuilder.EnsureLiveTail(_activeAgentAssistantMessage);
                // The adopted bubble's text seeds the accumulator, so it is the whole base.
                _replyTextBase = 0;
                _segmentFrozenLength = _activeAgentAssistantMessage.Content?.Length ?? 0;
                lock (_accumulatorLock)
                {
                    _replyAccumulator.Begin(
                        adopted.Run.SessionId,
                        adopted.Run.RunId,
                        _activeAgentAssistantMessage.Content);
                }
            }

            _retainedContextMeter.ScopeToRun(adopted.Run, _activeSessionId);
            _retainedContextMeter.MarkHistoryBoundaryUnknown(
                adopted.Run.RunId,
                adopted.Run.SessionId,
                adopted.Run.LastSequence);
            UpdateContextUsage(force: true);
        }

        private void ApplyReplySnapshot(AgentReplySnapshot snapshot)
        {
            if (_activeAgentAssistantMessage == null
                || !string.Equals(snapshot.SessionId, _activeSessionId, StringComparison.Ordinal)
                || !string.Equals(snapshot.RunId, _activeAgentRunId, StringComparison.Ordinal))
            {
                return;
            }

            if (!Messages.Contains(_activeAgentAssistantMessage))
            {
                Messages.Add(_activeAgentAssistantMessage);
            }

            _activeAgentAssistantMessage.IsStreaming = true;

            // Non-text deltas still schedule a render: skip the layout + scroll
            // pass when the text did not actually grow.
            if (snapshot.ResetOffset is not null
                || !string.Equals(_activeAgentAssistantMessage.Content, snapshot.Text, StringComparison.Ordinal))
            {
                // Text renders retain unchanged Markdown blocks; ReplyTextPacing paces
                // the changed tail (see there).
                if (snapshot.ResetOffset is not null)
                {
                    ApplyReplyText(_activeAgentAssistantMessage, snapshot.Text, snapshot.ResetOffset);
                }
                else
                {
                    long delay = _replyPacing.Defer(
                        _activeAgentAssistantMessage,
                        snapshot.Text,
                        Environment.TickCount64,
                        (long)Services.UiTiming.StreamTextRefresh.TotalMilliseconds);
                    if (delay == 0) StepPendingReplyText();
                    else SchedulePendingReplyText(delay);
                }
            }

            UpdateContextUsage();
        }

        /// <summary>
        /// Applies one streaming text render: the model content, the live tail
        /// slice and the follow scroll move together so the cadence never splits
        /// them.
        /// </summary>
        private void ApplyReplyText(ChatMessageItem message, string text, int? resetOffset = null)
        {
            // After a steer the run's reply continues in a new bubble: drop the part the
            // bubbles above it already show.
            if (_replyTextBase > 0 && ReferenceEquals(message, _activeAgentAssistantMessage))
            {
                text = text.Length > _replyTextBase ? text[_replyTextBase..] : string.Empty;
                if (resetOffset is { } shifted) resetOffset = Math.Max(0, shifted - _replyTextBase);
            }

            _replyTextApplyTimer?.Stop();
            _replyPacing.MarkApplied(Environment.TickCount64);
            if (resetOffset is { } offset)
            {
                _segmentFrozenLength = AgentLiveSegmentBuilder.Reset(message, offset, _segmentFrozenLength);
                foreach (var id in _activitySplitOffsetById.Keys.ToArray())
                    _activitySplitOffsetById[id] = Math.Min(_activitySplitOffsetById[id], offset);
            }
            message.Content = text;
            UpdateLiveTailText(message);
            ScrollChatToBottom();
            if (!string.IsNullOrWhiteSpace(text) && _activeTurnTiming is { } timing)
            {
                _activeTurnTiming = null;
                timing.MarkFirstText();
            }
        }

        private void SchedulePendingReplyText(long delayMilliseconds)
        {
            if (_replyTextApplyTimer is null)
            {
                _replyTextApplyTimer = DispatcherQueue.CreateTimer();
                _replyTextApplyTimer.IsRepeating = false;
                _replyTextApplyTimer.Tick += OnReplyTextApplyTick;
            }

            _replyTextApplyTimer.Stop();
            _replyTextApplyTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, delayMilliseconds));
            _replyTextApplyTimer.Start();
        }

        private void OnReplyTextApplyTick(DispatcherQueueTimer sender, object args)
        {
            sender.Stop();
            StepPendingReplyText();
        }

        /// <summary>Shows the next paced slice and schedules the rest, or flushes when pacing cannot continue.</summary>
        private void StepPendingReplyText()
        {
            if (_replyPacing.NextSlice(_activeAgentAssistantMessage, _replyTextBase, Services.UiTiming.AnimationsEnabled)
                is not { } slice)
            {
                FlushPendingReplyText();
                return;
            }

            ApplyReplyText(slice.Message, slice.Text);
            _replyPacing.Keep(slice.Message, slice.Target);
            SchedulePendingReplyText((long)Services.UiTiming.StreamTextRefresh.TotalMilliseconds);
        }

        private void FlushPendingReplyText()
        {
            _replyTextApplyTimer?.Stop();
            if (_replyPacing.TakeFlush(_activeAgentAssistantMessage) is { } owed)
                ApplyReplyText(owed.Message, owed.Target);
        }

        private void SuspendAgentFeedUpdates()
        {
            StopAllTextSweeps();
            _activeTurnTiming = null;
            _runningTerminalItem = null;
            _activityFlushTimer?.Stop();
            _replyTextApplyTimer?.Stop();
            _replyPacing.Clear();
            _pendingAgentActivities.Clear();
            lock (_pendingThinkingPreviews)
            {
                _pendingThinkingPreviews.Clear();
                _thinkingPreviewDrainQueued = false;
            }
        }

        private void ClearAgentActivities()
        {
            _sidePanelEditsDirty = true;
            SuspendAgentFeedUpdates();
            _agentActivityFeed.Clear();
            _activitySplitOffsetById.Clear();
            _segmentFrozenLength = 0;
            _replyTextBase = 0;
            _liveSteerActivityIds.Clear();
            AgentActivities.Clear();
            _runningTerminalItem = null;
            _agentBusySeen = false;
        }

        private void DetachAgentActivitiesFromMessages()
        {
            foreach (var message in Messages)
            {
                if (ReferenceEquals(message.AgentActivities, AgentActivities))
                {
                    message.AgentActivities = null;
                    message.Segments = null;
                }
            }
        }

        private void StartNewAgentActivityRun()
        {
            foreach (var message in Messages)
            {
                if (ReferenceEquals(message.AgentActivities, AgentActivities))
                {
                    message.AgentActivities = AgentActivities.Count > 0
                        ? new ObservableCollection<AgentActivityItem>(AgentActivities)
                        : null;
                    message.ActivitySplitOffsets = message.AgentActivities != null
                        ? TakeSplitOffsetSnapshot(message.AgentActivities)
                        : null;
                }
            }
            ClearAgentActivities();
            _runningTerminalItem = null;
        }

        // ── Terminal output ────────────────────────────────────
        // Streamed command output lands only in the running terminal row's
        // expandable detail; there is no separate docked output panel.
        private void OnAgentToolOutputReceived(object? sender, AgentToolOutputModel output)
        {
            if (DispatcherQueue.HasThreadAccess)
            {
                ApplyAgentToolOutput(output);
                return;
            }

            DispatcherQueue.TryEnqueue(() => ApplyAgentToolOutput(output));
        }

        private void ApplyAgentToolOutput(AgentToolOutputModel output)
        {
            if (!AgentRunActivityPolicy.Evaluate(SnapshotRunActivity()).IsSessionBusy)
            {
                return;
            }

            if (output.IsReset)
            {
                // A retried execution replaces the superseded attempt's text:
                // drop what it streamed before the retry's output arrives.
                _runningTerminalItem?.ResetTerminalOutput();
                return;
            }

            // The row for the command being run shows the stream in its expandable
            // detail. A row that nobody is running anymore keeps what it already received.
            _runningTerminalItem?.AppendTerminalOutput(output.Text);
        }

        // ── Activity text wave animation ──────────────────────────────
        private readonly Dictionary<TextBlock, AgentActivityItem> _activeWaveTextBlocks = new();
        private readonly Dictionary<TextBlock, CompositionTextShimmer> _compositionShimmers = new();
        // Verb labels mid-way through their settle fade (see ApplyActivityTextStyle).
        private readonly HashSet<TextBlock> _settlingLabels = new();
        private DispatcherQueueTimer? _waveTimer;
        private readonly System.Diagnostics.Stopwatch _waveStopwatch = new();

        private void OnActivityItemLoaded(object sender, RoutedEventArgs e)
        {
            if (sender is not Grid grid) return;
            grid.DataContextChanged -= OnActivityItemDataContextChanged;
            grid.DataContextChanged += OnActivityItemDataContextChanged;
            AttachActivityItem(grid);
        }

        private void OnActivityItemDataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
        {
            if (sender is Grid grid)
            {
                AttachActivityItem(grid);
            }
        }

        private void OnActivityItemUnloaded(object sender, RoutedEventArgs e)
        {
            if (sender is not Grid grid) return;
            grid.DataContextChanged -= OnActivityItemDataContextChanged;
            // A thumbnail read that has not started yet is no longer worth issuing; one that
            // is already in flight finishes (bounded at two) and is cached for the next visit.
            if (grid.DataContext is AgentActivityItem item) _toolImageLoader?.CancelPending(item);
            DetachActivityItem(grid);
        }

        /// <summary>
        /// The template element carrying the row's label, by row shape.
        /// </summary>
        /// <remarks>
        /// The sweep and the running-to-settled style updates target this one
        /// element. It used to be found by grid column, which broke silently
        /// when the header was restructured (waiting pill removed, labels moved
        /// into toggles): no column held a label anymore, the lookup returned
        /// null, and every Thinking row went static with no error anywhere.
        /// Names are pinned by contract test, so the template and this lookup
        /// cannot drift apart again without a test going red.
        /// </remarks>
        internal static string ActivityLabelElementName(AgentActivityItem item) =>
            item.IsFeedGrouped ? "FeedGroupLabel"
            : item.HasThinkingDetail ? "ThinkingLabel"
            : item.ShowRowDetailToggle ? "EditPreviewLabel"
            : "AgentActivityText";

        /// <summary>
        /// The named line a running thinking row shows its live reasoning preview in. It
        /// lives in the plain header (a running thinking row has no fold yet) and shares
        /// the label's sweep, so it is found by name like the label.
        /// </summary>
        internal const string ThinkingPreviewElementName = "ThinkingPreviewLine";

        private void AttachActivityItem(Grid grid)
        {
            DetachActivityItem(grid);
            ApplyTranscriptTypography(grid);

            if (grid.DataContext is not AgentActivityItem item)
                return;

            // Loading/recycling a visual row is not a new agent event. Replaying
            // entrance fades here makes settled history flash on every revisit, so
            // only a row the live feed delivered moments ago enters with motion.
            grid.Opacity = 1;
            grid.RenderTransform = null;
            if (item.TryTakeEntrance(Environment.TickCount64))
                Services.UiMotion.Enter(grid);

            TextBlock? displayText = grid.FindName(ActivityLabelElementName(item)) as TextBlock;
            if (displayText == null) return;

            ApplyActivityTextStyle(displayText, item);
            ApplyActivityLiveSetting(grid, item);
            if (item.IsRunning && grid.FindName(ThinkingPreviewElementName) is TextBlock thinkingPreview)
            {
                UseFixedScaleSweep(thinkingPreview);
                StartTextSweep(thinkingPreview, item, fixedSpan: true);
            }
            var wasRunning = item.IsRunning;

            LoadFullThinkingIfOpened(item);
            EnsureToolImageAsync(item);
            PropertyChangedEventHandler handler = null!;
            handler = (s, args) =>
            {
                // An opened block reads the whole reasoning; so does a settle that names it while open.
                if (args.PropertyName is nameof(AgentActivityItem.IsThinkingExpanded) or nameof(AgentActivityItem.ReasoningPayloadId)
                    && s is AgentActivityItem opened)
                {
                    LoadFullThinkingIfOpened(opened);
                    return;
                }

                // The completion frame that names the stored image can arrive after the
                // row was realized: start the thumbnail read when it does.
                if (args.PropertyName == nameof(AgentActivityItem.ImagePayloadId)
                    && s is AgentActivityItem imaged)
                {
                    EnsureToolImageAsync(imaged);
                    return;
                }

                // A new paragraph line fades in instead of replacing the last one in a frame.
                if (args.PropertyName == nameof(AgentActivityItem.ThinkingPreview)
                    && s is AgentActivityItem { HasThinkingPreview: true }
                    && grid.FindName(ThinkingPreviewElementName) is TextBlock line)
                {
                    FadeInThinkingLine(line);
                    return;
                }

                if (string.IsNullOrEmpty(args.PropertyName) ||
                    args.PropertyName == nameof(AgentActivityItem.State) ||
                    args.PropertyName == nameof(AgentActivityItem.IsRunning) ||
                    args.PropertyName == nameof(AgentActivityItem.IsCompleted) ||
                    args.PropertyName == nameof(AgentActivityItem.IsFailed) ||
                    args.PropertyName == nameof(AgentActivityItem.IsWaiting) ||
                    args.PropertyName == nameof(AgentActivityItem.HasThinkingDetail) ||
                    args.PropertyName == nameof(AgentActivityItem.ShowRowDetailToggle))
                {
                    DispatcherQueue?.TryEnqueue(() =>
                    {
                        if (s is AgentActivityItem ai && ReferenceEquals(grid.DataContext, ai)
                            && grid.Tag is ValueTuple<PropertyChangedEventHandler, TextBlock, AgentActivityItem> attachment
                            && attachment.Item1 == handler)
                        {
                            var currentLabel = grid.FindName(ActivityLabelElementName(ai)) as TextBlock;
                            if (currentLabel is null) return;
                            if (!ReferenceEquals(displayText, currentLabel))
                            {
                                StopTextSweep(displayText);
                                displayText = currentLabel;
                                grid.Tag = (handler, displayText, ai);
                            }
                            ApplyActivityTextStyle(displayText, ai, settledInView: wasRunning && !ai.IsRunning);
                            wasRunning = ai.IsRunning;
                            ApplyActivityLiveSetting(grid, ai);
                        }
                    });
                }
            };
            item.PropertyChanged += handler;
            grid.Tag = (handler, displayText, item);
        }

        /// <summary>
        /// A waiting row must not whisper: it announces assertively while every
        /// other row stays polite.
        /// </summary>
        private static void ApplyActivityLiveSetting(Grid grid, AgentActivityItem item) =>
            AutomationProperties.SetLiveSetting(
                grid,
                item.IsWaiting
                    ? Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Assertive
                    : Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);

        private void DetachActivityItem(Grid grid)
        {
            if (grid.Tag is ValueTuple<PropertyChangedEventHandler, TextBlock, AgentActivityItem> tuple)
            {
                tuple.Item3.PropertyChanged -= tuple.Item1;
                StopTextSweep(tuple.Item2);
            }
            if (grid.FindName(ThinkingPreviewElementName) is TextBlock thinkingPreview)
            {
                StopTextSweep(thinkingPreview);
            }
            grid.Tag = null;
        }

        // ── Tool image cards ──────────────────────────────────────────
        /// <summary>Decoded thumbnails and their reads live for the view's lifetime.</summary>
        private ToolImagePreviewLoader? _toolImageLoader;

        /// <summary>Cancelled with the view so a closing transcript stops reading images.</summary>
        private CancellationTokenSource? _toolImageViewLifetime;

        private ToolImagePreviewLoader ToolImageLoader => _toolImageLoader ??= new ToolImagePreviewLoader(
            (runId, payloadId, cancellationToken) => _apiService is { } api
                ? api.ReadPayloadBytesAsync(runId, payloadId, cancellationToken)
                : Task.FromResult<byte[]?>(null),
            line => GuiDiagnosticWriter.AppendTraceLine(line));

        /// <summary>
        /// Starts the thumbnail read for a realized row that names a stored image. Only
        /// realized rows ask, so opening a long chat does not read every image in it.
        /// </summary>
        private void EnsureToolImageAsync(AgentActivityItem item)
        {
            if (_apiService is null || !item.ShowToolImageCard || item.IsToolImageFailed || item.IsToolImageLoading
                || item.ToolImagePreview is not null)
            {
                return;
            }

            if ((item.OwnerRunId ?? _agentController?.CurrentRun?.RunId) is not { Length: > 0 } runId)
            {
                return;
            }

            _toolImageViewLifetime ??= new CancellationTokenSource();
            _ = LoadToolImageAsync(ToolImageLoader, item, runId, _toolImageViewLifetime.Token);
        }

        /// <summary>A card read is best-effort; a fault must not take the transcript down.</summary>
        private static async Task LoadToolImageAsync(
            ToolImagePreviewLoader loader, AgentActivityItem item, string runId, CancellationToken cancellationToken)
        {
            try
            {
                await loader.EnsureAsync(item, runId, cancellationToken);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                GuiDiagnosticWriter.AppendTraceLine($"[ChatView] Tool image load failed: {error.GetType().Name}");
            }
        }

        /// <summary>
        /// Copies one terminal row's output. The panel text is already bounded
        /// by the row, so no extra truncation is applied here.
        /// </summary>
        private void OnCopyTerminalOutputClick(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement element
                && element.Tag is string text
                && !string.IsNullOrEmpty(text))
            {
                try
                {
                    var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
                    package.SetText(text);
                    Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
                }
                catch (Exception ex)
                {
                    // A clipboard write can fail when another process holds it open,
                    // and an exception out of a click handler takes the app with it.
                    GuiDiagnosticWriter.AppendTraceLine($"[ChatView] Copy terminal output failed: {ex.Message}");
                }
            }
        }

        /// <param name="settledInView">
        /// The row just stopped running while shown: its verb fades from ink to its settled
        /// tone instead of snapping, then takes the shared theme brush back so a later theme
        /// change still reaches it.
        /// </param>
        private void ApplyActivityTextStyle(TextBlock textBlock, AgentActivityItem item, bool settledInView = false)
        {
            // Applied here rather than bound in markup. A binding inside a DataTemplate has
            // to resolve the resource while the template is being parsed, and this one is
            // registered from code, which is what made the app die on the first message.
            textBlock.FontSize = Services.TranscriptTypography.Instance.ActivityFontSize;

            if (item.IsRunning)
            {
                StartTextSweep(textBlock, item);
            }
            else
            {
                StopTextSweep(textBlock);
                var targetBrush = (SolidColorBrush)Application.Current.Resources[
                    Services.ActivityRowTone.BrushKeyFor(item.IsFailed, item.IsWaiting)];

                if (settledInView && Services.UiTiming.AnimationsEnabled
                    && Application.Current.Resources[Services.ActivityRowTone.Ink] is SolidColorBrush ink)
                {
                    // The sweep left a gradient behind; start the fade from plain ink.
                    textBlock.Foreground = ink;
                    Services.UiMotion.FadeBrush(textBlock, TextBlock.ForegroundProperty, targetBrush,
                        Controls.ActivityRowGlyph.SettlePopMilliseconds);
                    _settlingLabels.Add(textBlock);
                    var restore = DispatcherQueue.CreateTimer();
                    restore.IsRepeating = false;
                    restore.Interval = TimeSpan.FromMilliseconds(Controls.ActivityRowGlyph.SettlePopMilliseconds + 40);
                    restore.Tick += (_, _) =>
                    {
                        _settlingLabels.Remove(textBlock);
                        if (!item.IsRunning && ReferenceEquals(textBlock.DataContext, item))
                            textBlock.Foreground = (SolidColorBrush)Application.Current.Resources[
                                Services.ActivityRowTone.BrushKeyFor(item.IsFailed, item.IsWaiting)];
                    };
                    restore.Start();
                }
                // One settle raises several property changes, each restyling the label;
                // the later ones must not snap the colour the fade is still moving.
                else if (!_settlingLabels.Contains(textBlock))
                {
                    textBlock.Foreground = targetBrush;
                }
                // Waiting rows need user action: italic sets them apart without
                // spending a color that would fail AA on the light theme.
                textBlock.FontStyle = item.IsWaiting
                    ? Windows.UI.Text.FontStyle.Italic
                    : Windows.UI.Text.FontStyle.Normal;
            }
        }

        private void StartTextSweep(TextBlock textBlock, AgentActivityItem item, bool fixedSpan = false)
        {
            // Reduced motion: a static ink tint instead of the 25fps wave. Settled rows are
            // muted (ActivityRowTone), so a running row must not be muted too, or the
            // reader cannot tell which step is still working.
            if (!Services.UiTiming.AnimationsEnabled)
            {
                StopTextSweep(textBlock);
                if (Application.Current?.Resources.TryGetValue(Services.ActivityRowTone.Ink, out var ink) == true
                    && ink is Brush inkBrush)
                {
                    textBlock.Foreground = inkBrush;
                }

                return;
            }

            // Prototype: activity-row labels use the Composition gradient-mask shimmer.
            // The thinking preview keeps its fixed-span legacy brush, and any setup
            // failure falls back to the legacy timer path.
            if (!fixedSpan && StartCompositionSweep(textBlock))
            {
                return;
            }

            _activeWaveTextBlocks[textBlock] = item;

            if (_waveTimer == null)
            {
                _waveTimer = DispatcherQueue.CreateTimer();
                _waveTimer.Interval = Services.UiTiming.WaveFrame; // 25 FPS
                _waveTimer.Tick += OnWaveTimerTick;
            }

            if (!_waveTimer.IsRunning)
            {
                _waveStopwatch.Restart();
                _waveTimer.Start();
            }

            UpdateWaveTextBlock(textBlock, 0.0, ResolveWaveBaseColor());
        }

        private bool StartCompositionSweep(TextBlock textBlock)
        {
            if (_compositionShimmers.ContainsKey(textBlock)) return true;
            if (!CompositionTextShimmer.TryStart(textBlock, out var shimmer) || shimmer is null) return false;
            if (_activeWaveTextBlocks.Remove(textBlock) && _activeWaveTextBlocks.Count == 0)
            {
                _waveTimer?.Stop();
                _waveStopwatch.Reset();
            }
            _compositionShimmers[textBlock] = shimmer;
            return true;
        }
        private static Windows.UI.Color ResolveWaveBaseColor()
        {
            var mutedBrush = Application.Current.Resources["RuMutedBrush"] as SolidColorBrush;
            return mutedBrush?.Color ?? Windows.UI.Color.FromArgb(255, 157, 163, 174);
        }

        /// <summary>The width a thinking line's shimmer travels, whatever the line's own length.</summary>
        internal const double ThinkingSweepSpan = 360;

        /// <summary>
        /// Gives the thinking line a shimmer measured in pixels, not in its own width. The
        /// shared sweep maps across the text block, so each new paragraph line of another
        /// length moved the beam and changed its speed: the line looked like it stuttered.
        /// </summary>
        private static void UseFixedScaleSweep(TextBlock line)
        {
            if (line.Tag is LinearGradientBrush { MappingMode: BrushMappingMode.Absolute }) return;
            var baseColor = ResolveWaveBaseColor();
            var brush = new LinearGradientBrush
            {
                MappingMode = BrushMappingMode.Absolute,
                StartPoint = new Point(0, 0),
                EndPoint = new Point(ThinkingSweepSpan, 0),
            };
            foreach (var offset in new[] { 0.0, 0.25, 0.5, 0.75, 1.0 })
                brush.GradientStops.Add(new GradientStop { Color = baseColor, Offset = offset });
            line.Tag = brush;
        }

        /// <summary>A short fade for a new thinking line; instant with animations off.</summary>
        internal const double ThinkingLineFadeFrom = 0.25;

        private static void FadeInThinkingLine(TextBlock line)
        {
            if (!Services.UiTiming.AnimationsEnabled) return;
            line.Opacity = ThinkingLineFadeFrom;
            Services.UiMotion.FadeOpacity(line, 1);
        }

        private void StopTextSweep(TextBlock textBlock)
        {
            if (_compositionShimmers.Remove(textBlock, out var shimmer))
            {
                shimmer.Dispose();
            }
            if (_activeWaveTextBlocks.Remove(textBlock))
            {
                if (_activeWaveTextBlocks.Count == 0)
                {
                    _waveTimer?.Stop();
                    _waveStopwatch.Reset();
                }
            }
        }

        private void StopAllTextSweeps()
        {
            foreach (var shimmer in _compositionShimmers.Values)
            {
                shimmer.Dispose();
            }
            _compositionShimmers.Clear();
            _activeWaveTextBlocks.Clear();
            _waveTimer?.Stop();
            _waveStopwatch.Reset();
        }

        private void OnWaveTimerTick(DispatcherQueueTimer sender, object args)
        {
            if (_activeWaveTextBlocks.Count == 0)
            {
                sender.Stop();
                _waveStopwatch.Reset();
                return;
            }

            double elapsed = _waveStopwatch.Elapsed.TotalSeconds;
            double phase = (elapsed / Services.UiTiming.ActivityWavePeriodSeconds) % 1.0;

            // One resource lookup per tick, not per block: theme stays live
            // because the color is re-resolved on every tick.
            var baseColor = ResolveWaveBaseColor();

            List<TextBlock>? deadBlocks = null;
            foreach (var kvp in _activeWaveTextBlocks)
            {
                var tb = kvp.Key;
                var owner = kvp.Value;
                if (tb.XamlRoot == null
                    || !owner.IsRunning
                    || !owner.IsVisibleInFeed)
                {
                    deadBlocks ??= new List<TextBlock>();
                    deadBlocks.Add(tb);
                    continue;
                }
                UpdateWaveTextBlock(tb, phase, baseColor);
            }

            if (deadBlocks != null)
            {
                foreach (var dead in deadBlocks)
                {
                    _activeWaveTextBlocks.Remove(dead);
                }
                if (_activeWaveTextBlocks.Count == 0)
                {
                    sender.Stop();
                    _waveStopwatch.Reset();
                }
            }
        }

        private static void UpdateWaveTextBlock(TextBlock tb, double phase, Windows.UI.Color baseColor)
        {
            // Subtle Cyan-Violet Aurora beam center (-0.35 to 1.35)
            double center = -0.35 + 1.70 * phase;

            // Cache brush per TextBlock to avoid allocation churn
            if (tb.Tag is not LinearGradientBrush brush)
            {
                brush = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0.5),
                    EndPoint = new Point(1, 0.5),
                    GradientStops =
                    {
                        new GradientStop { Color = baseColor, Offset = 0.00 },
                        new GradientStop { Color = baseColor, Offset = 0.25 },
                        new GradientStop { Color = baseColor, Offset = 0.50 },
                        new GradientStop { Color = baseColor, Offset = 0.75 },
                        new GradientStop { Color = baseColor, Offset = 1.00 },
                    }
                };
                tb.Tag = brush;
            }

            // Mutate stops in place
            var stops = brush.GradientStops;
            stops[0].Color = SampleAuroraColor(0.00, center, baseColor);
            stops[1].Color = SampleAuroraColor(0.25, center, baseColor);
            stops[2].Color = SampleAuroraColor(0.50, center, baseColor);
            stops[3].Color = SampleAuroraColor(0.75, center, baseColor);
            stops[4].Color = SampleAuroraColor(1.00, center, baseColor);

            tb.Foreground = brush;
        }

        private static Windows.UI.Color SampleAuroraColor(double u, double center, Windows.UI.Color baseColor) =>
            Services.AgentActivityPalette.SampleAuroraColor(u, center, baseColor);

        private static Windows.UI.Color LerpColor(Windows.UI.Color from, Windows.UI.Color to, double progress) =>
            Services.AgentActivityPalette.LerpColor(from, to, progress);
    }
}
