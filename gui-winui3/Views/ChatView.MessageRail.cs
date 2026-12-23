using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RuApp.Controls;
using RuApp.Models;
using RuApp.Services;

namespace RuApp.Views
{
    /// <summary>
    /// The message rail in the transcript gutter: ticks for a rolling window of
    /// the newest loaded messages, a hover preview, and a click that jumps to
    /// the message. Scrolling slides the window; wheel input over the rail
    /// scrolls the transcript.
    /// </summary>
    public sealed partial class ChatView
    {
        // Leaves the jumped-to message's first line clear of the viewport edge.
        private const double MessageRailJumpInset = 12;

        private bool _messageRailRefreshQueued;
        private ScrollViewer? _messageRailScroller;

        private void InitializeMessageRail()
        {
            Messages.CollectionChanged += OnMessageRailMessagesChanged;
            MessageRail.MessageInvoked += OnMessageRailInvoked;
            MessageRail.WheelScrolled += OnMessageRailWheelScrolled;
            ChatContentGrid.SizeChanged += OnMessageRailHostSizeChanged;
            ChatListView.LayoutUpdated += OnMessageRailLayoutUpdated;
            AppearanceState.Instance.Changed += OnMessageRailAppearanceChanged;
            Loaded += OnMessageRailLoaded;
        }

        private void OnMessageRailAppearanceChanged(object? sender, EventArgs e)
        {
            if (_scrollingDisposed) return;
            if (DispatcherQueue.HasThreadAccess) UpdateMessageRailVisibility();
            else DispatcherQueue.TryEnqueue(UpdateMessageRailVisibility);
        }

        private void OnMessageRailLoaded(object sender, RoutedEventArgs e) => QueueMessageRailRefresh();

        private void OnMessageRailHostSizeChanged(object sender, SizeChangedEventArgs e) => UpdateMessageRailVisibility();

        // A ReplaceAll raises one Reset and history paging prepends a batch;
        // either way the ticks are rebuilt once, after the dispatcher settles.
        private void OnMessageRailMessagesChanged(object? sender, NotifyCollectionChangedEventArgs e) => QueueMessageRailRefresh();

        private void QueueMessageRailRefresh()
        {
            if (_messageRailRefreshQueued) return;
            _messageRailRefreshQueued = true;
            if (!DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, RefreshMessageRail))
                _messageRailRefreshQueued = false;
        }

        private void RefreshMessageRail()
        {
            _messageRailRefreshQueued = false;
            if (_scrollingDisposed) return;
            EnsureMessageRailScrollWired();

            var entries = new List<MessageRailEntry>(Messages.Count);
            foreach (var message in Messages)
            {
                var item = message;
                entries.Add(new MessageRailEntry(
                    () => MessageRailPolicy.Preview(item.Content, item.Role == "user"),
                    item.HasSentTime ? $"{item.RoleLabel} · {item.SentTimeLabel}" : item.RoleLabel));
            }

            MessageRail.SetEntries(entries);
            UpdateMessageRailVisibility();
            UpdateMessageRailCurrent();
        }

        private void UpdateMessageRailVisibility()
            // The side card or panel takes its reserve from the column's right, which
            // moves the column left: the gutter is what remains without that reserve.
            => MessageRail.Visibility = AppearanceState.Instance.Current.ShowMessageRail
                && MessageRailPolicy.HasRoom(
                    ChatContentGrid.ActualWidth - _sidePanelReserveWidth, ConversationWidthState.Instance.ContentWidth, MessageRail.MessageCount)
                ? Visibility.Visible
                : Visibility.Collapsed;

        private void EnsureMessageRailScrollWired()
        {
            if (_messageRailScroller is not null || ChatScrollViewer is not { } scroller) return;
            _messageRailScroller = scroller;
            scroller.ViewChanged += OnMessageRailViewChanged;
        }

        private void OnMessageRailViewChanged(object? sender, ScrollViewerViewChangedEventArgs e) => UpdateMessageRailCurrent();

        private void OnMessageRailLayoutUpdated(object? sender, object e)
        {
            if (_scrollingDisposed || MessageRail.Visibility != Visibility.Visible) return;
            EnsureMessageRailScrollWired();
            UpdateMessageRailCurrent();
        }

        private void UpdateMessageRailCurrent()
        {
            if (_scrollingDisposed) return;
            if (Messages.Count == 0 || ChatListView.ItemsPanelRoot is not ItemsStackPanel panel)
            {
                MessageRail.SetViewport(MessageRailSelection.Empty);
                return;
            }
            var selection = MessageRailPolicy.SelectViewport(Messages.Count, panel.FirstVisibleIndex, panel.LastVisibleIndex,
                _messageRailScroller?.VerticalOffset ?? double.NaN, _messageRailScroller?.ScrollableHeight ?? double.NaN);
            MessageRail.SetViewport(selection);
        }

        /// <summary>
        /// A wheel over the tick window scrolls the transcript instead of being
        /// swallowed by the rail overlay. The target is clamped to the transcript
        /// and the same follow rules as a wheel over the list apply.
        /// </summary>
        private void OnMessageRailWheelScrolled(object? sender, int wheelDelta)
        {
            if (_scrollingDisposed || ChatScrollViewer is not { } scroller) return;
            var offset = scroller.VerticalOffset;
            var target = MessageRailPolicy.WheelOffset(offset, scroller.ScrollableHeight, wheelDelta);
            if (Math.Abs(target - offset) < 0.5) return;
            StopFollowingTranscript();
            scroller.ChangeView(null, target, null, disableAnimation: true);
        }

        /// <summary>
        /// Jumps to a message's first line. The click lands outside the list,
        /// so it stops following explicitly; otherwise the follow anchor would
        /// pull the view straight back to the newest reply. Reaching the
        /// bottom this way resumes following through the normal view change.
        /// </summary>
        private void OnMessageRailInvoked(object? sender, int index)
        {
            if (index < 0 || index >= Messages.Count) return;
            StopFollowingTranscript();
            var anchor = new TranscriptAnchor(index, MessageRailJumpInset);
            void Settle() => RestoreTranscriptAnchor(anchor, ChatScrollViewer?.VerticalOffset ?? 0);
            Settle();
            // Rows realized by the jump replace estimated heights; settle once more.
            RunAfterLayout(Settle);
        }

        private void DisposeMessageRail()
        {
            Messages.CollectionChanged -= OnMessageRailMessagesChanged;
            MessageRail.MessageInvoked -= OnMessageRailInvoked;
            MessageRail.WheelScrolled -= OnMessageRailWheelScrolled;
            ChatContentGrid.SizeChanged -= OnMessageRailHostSizeChanged;
            ChatListView.LayoutUpdated -= OnMessageRailLayoutUpdated;
            Loaded -= OnMessageRailLoaded;
            if (_messageRailScroller is not null) _messageRailScroller.ViewChanged -= OnMessageRailViewChanged;
            _messageRailScroller = null;
        }
    }
}
