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
    /// the message. Scrolling the transcript slides the window; a wheel over the
    /// ticks browses the rail's own window without moving the transcript.
    /// </summary>
    public sealed partial class ChatView
    {
        // Leaves the jumped-to message's first line clear of the viewport edge.
        private const double MessageRailJumpInset = 12;

        private bool _messageRailRefreshQueued;
        private bool _messageRailViewportQueued;
        private bool _messageRailLayoutWired;
        private ScrollViewer? _messageRailScroller;

        private void InitializeMessageRail()
        {
            Messages.CollectionChanged += OnMessageRailMessagesChanged;
            MessageRail.MessageInvoked += OnMessageRailInvoked;
            ChatContentGrid.SizeChanged += OnMessageRailHostSizeChanged;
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
        {
            // The side card or panel takes its reserve from the column's right, which
            // moves the column left: the gutter is what remains without that reserve.
            bool visible = AppearanceState.Instance.Current.ShowMessageRail
                && MessageRailPolicy.HasRoom(
                    ChatContentGrid.ActualWidth - _sidePanelReserveWidth,
                    ConversationWidthState.Instance.ContentWidth,
                    MessageRail.MessageCount);
            MessageRail.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            SetMessageRailLayoutSubscription(visible);
        }

        private void SetMessageRailLayoutSubscription(bool wanted)
        {
            bool shouldWire = wanted && !_scrollingDisposed;
            if (_messageRailLayoutWired == shouldWire) return;
            _messageRailLayoutWired = shouldWire;
            if (shouldWire) ChatListView.LayoutUpdated += OnMessageRailLayoutUpdated;
            else ChatListView.LayoutUpdated -= OnMessageRailLayoutUpdated;
        }

        private void EnsureMessageRailScrollWired()
        {
            if (_messageRailScroller is not null || ChatScrollViewer is not { } scroller) return;
            _messageRailScroller = scroller;
            scroller.ViewChanged += OnMessageRailViewChanged;
        }

        private void OnMessageRailViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
        {
            // Any transcript scroll takes the rail back from manual browsing to the
            // reader's viewport, even when the visible row range itself is unchanged.
            MessageRail.FollowViewport();
            UpdateMessageRailCurrent();
        }

        private void OnMessageRailLayoutUpdated(object? sender, object e)
        {
            if (_scrollingDisposed || !_messageRailLayoutWired || _messageRailViewportQueued
                || MessageRail.Visibility != Visibility.Visible) return;
            _messageRailViewportQueued = true;
            if (!DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
                {
                    _messageRailViewportQueued = false;
                    if (_scrollingDisposed || !_messageRailLayoutWired
                        || MessageRail.Visibility != Visibility.Visible) return;
                    EnsureMessageRailScrollWired();
                    UpdateMessageRailCurrent();
                }))
            {
                _messageRailViewportQueued = false;
            }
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
        /// Jumps to a message's first line. The click lands outside the list,
        /// so it stops following explicitly; otherwise the follow anchor would
        /// pull the view straight back to the newest reply. Reaching the
        /// bottom this way resumes following through the normal view change.
        /// </summary>
        private void OnMessageRailInvoked(object? sender, int index)
        {
            if (index < 0 || index >= Messages.Count) return;
            StopFollowingTranscript();
            void Settle() => _transcriptScroll.JumpToAnchor(index, MessageRailJumpInset, ChatScrollViewer?.VerticalOffset ?? 0);
            Settle();
            // Rows realized by the jump replace estimated heights; settle once more.
            RunAfterLayout(Settle);
        }

        private void DisposeMessageRail()
        {
            Messages.CollectionChanged -= OnMessageRailMessagesChanged;
            MessageRail.MessageInvoked -= OnMessageRailInvoked;
            ChatContentGrid.SizeChanged -= OnMessageRailHostSizeChanged;
            if (_messageRailLayoutWired)
            {
                ChatListView.LayoutUpdated -= OnMessageRailLayoutUpdated;
                _messageRailLayoutWired = false;
            }
            Loaded -= OnMessageRailLoaded;
            if (_messageRailScroller is not null) _messageRailScroller.ViewChanged -= OnMessageRailViewChanged;
            _messageRailScroller = null;
        }
    }
}
