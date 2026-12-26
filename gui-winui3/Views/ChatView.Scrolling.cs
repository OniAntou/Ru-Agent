using System;
using System.Collections.Generic;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using RuApp.Services;

namespace RuApp.Views
{
    public sealed partial class ChatView
    {
        private bool _newMessagesPillWired;
        private bool _scrollingDisposed;
        private long _scrollInteractionGeneration;
        private long _transcriptRevision;

        private TranscriptScrollController _transcriptScroll = null!;
        private bool _transcriptPinned = true;
        private int _programmaticScrollDepth;
        private FrameworkElement? _selectionCandidate;
        private FrameworkElement? _selectionElement;

        private ScrollViewer? _chatScrollViewer;

        /// <summary>
        /// The ListView's own scroll host. The transcript ListView virtualizes,
        /// so scrolling, offsets and follow state all come from this host.
        /// Resolved lazily because the template part only exists after render.
        /// </summary>
        private ScrollViewer? ChatScrollViewer
        {
            get
            {
                if (_chatScrollViewer is null && ChatListView is not null)
                {
                    _chatScrollViewer = FindDescendantScrollViewer(ChatListView);
                }

                return _chatScrollViewer;
            }
        }

        private static ScrollViewer? FindDescendantScrollViewer(DependencyObject root)
        {
            var queue = new Queue<DependencyObject>();
            queue.Enqueue(root);
            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                if (current is ScrollViewer viewer)
                {
                    return viewer;
                }

                for (var index = 0; index < VisualTreeHelper.GetChildrenCount(current); index++)
                {
                    queue.Enqueue(VisualTreeHelper.GetChild(current, index));
                }
            }

            return null;
        }

        private void InitializeChatScrolling()
        {
            _transcriptScroll = new TranscriptScrollController(new ChatTranscriptScrollHost(this), new CompositionTranscriptFrameSource());
            ChatListView.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(OnTranscriptWheel), true);
            // Observing pointer presses keeps selection state; a click (Copy, opening an
            // activity row) must never stop following by itself.
            ChatListView.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnTranscriptPointerPressed), true);
            ChatListView.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(OnTranscriptPointerReleased), true);
            ChatListView.AddHandler(UIElement.PointerCanceledEvent, new PointerEventHandler(OnTranscriptPointerCanceled), true);
            ChatListView.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(OnTranscriptScrollKey), true);
        }

        private void ScrollChatToBottom()
        {
            if (_scrollingDisposed) return;
            if (_transcriptScroll.FollowContent()) return;
            ShowNewMessagesPill();
        }

        /// <summary>
        /// Runs an action after the pending layout pass. A bulk ReplaceAll drops
        /// the virtualized panel before it measures, so offsets read synchronously
        /// right after it still belong to the old content: scrolling on those
        /// numbers lands mid-transcript, or parks a fresh open at its oldest
        /// message while the reader watches the top.
        /// </summary>
        private void RunAfterLayout(Action action)
        {
            ArgumentNullException.ThrowIfNull(action);
            var generation = _sessionOpenGeneration;
            var interaction = _scrollInteractionGeneration;
            var revision = _transcriptRevision;
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            {
                try
                {
                    if (_scrollingDisposed || generation != _sessionOpenGeneration
                        || interaction != _scrollInteractionGeneration || revision != _transcriptRevision) return;
                    // Dispatcher priority alone does not flush XAML layout. Do this
                    // only for bulk restores, never on each streaming delta.
                    ChatListView.UpdateLayout();
                    EnsureNewMessagesPillWired();
                    if (interaction != _scrollInteractionGeneration || generation != _sessionOpenGeneration
                        || revision != _transcriptRevision || _scrollingDisposed) return;
                    action();
                }
                catch (Exception ex)
                {
                    GuiDiagnosticWriter.AppendTraceLine($"[ChatView] Deferred layout action failed: {ex.Message}");
                }
            });
        }

        /// <summary>
        /// Lands a freshly opened session on its latest message. Runs after
        /// layout: the ReplaceAll above reset the panel, so only post-layout
        /// numbers point at the real bottom.
        /// </summary>
        private void ScrollToLatestAfterLayout()
        {
            if (Messages.Count == 0) return;
            _transcriptScroll.JumpToLatest();
        }

        private void PositionOpenedTranscript()
        {
            // Finish reset/realization in the same dispatcher turn as replacement,
            // so the first painted frame cannot expose the previous offset or top.
            ChatListView.UpdateLayout();
            EnsureNewMessagesPillWired();
            ScrollToLatestAfterLayout();
        }

        private void EnsureNewMessagesPillWired()
        {
            var scroller = ChatScrollViewer;
            if (scroller is null)
            {
                return;
            }

            ApplyTranscriptPin(_transcriptPinned);
            if (_newMessagesPillWired)
            {
                return;
            }

            _newMessagesPillWired = true;
            scroller.ViewChanged += OnChatScrollViewChanged;
        }

        private void OnChatScrollViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
        {
            if (_scrollingDisposed || _programmaticScrollDepth > 0)
            {
                return;
            }

            var scroller = sender as ScrollViewer ?? ChatScrollViewer;
            if (scroller is null)
            {
                return;
            }

            bool restoredFollow = _transcriptScroll.ObserveViewChanged(
                e.IsIntermediate, scroller.VerticalOffset, scroller.ScrollableHeight);
            if (restoredFollow)
            {
                HideNewMessagesPill();
            }
        }

        private void OnTranscriptWheel(object sender, PointerRoutedEventArgs e)
        {
            if (_scrollingDisposed) return;
            if (ChatScrollPolicy.StopsFollowOnWheelDelta(e.GetCurrentPoint(ChatListView).Properties.MouseWheelDelta))
            {
                StopFollowingTranscript();
            }
        }

        private void OnTranscriptPointerPressed(object sender, PointerRoutedEventArgs e)
        {
            if (_scrollingDisposed) return;
            _selectionCandidate = FindSelectableText(e.OriginalSource as DependencyObject);
            if (_selectionElement is { } previous && !HasSelectedText(previous))
            {
                _selectionElement = null;
            }
        }

        private void OnTranscriptPointerReleased(object sender, PointerRoutedEventArgs e)
        {
            if (_scrollingDisposed) return;
            var candidate = _selectionCandidate;
            _selectionCandidate = null;
            if (candidate is not null && HasSelectedText(candidate))
            {
                _selectionElement = candidate;
            }
        }

        private void OnTranscriptPointerCanceled(object sender, PointerRoutedEventArgs e)
        {
            _selectionCandidate = null;
        }

        private void StopFollowingTranscript()
        {
            if (_scrollingDisposed) return;
            _transcriptScroll.StopFollowing();
            _scrollInteractionGeneration++;
        }

        private void OnTranscriptScrollKey(object sender, KeyRoutedEventArgs e)
        {
            if (ChatScrollPolicy.StopsFollowOnKey(e.Key))
            {
                StopFollowingTranscript();
            }
        }

        private void DisposeChatScrolling()
        {
            if (_scrollingDisposed) return;
            _scrollingDisposed = true;
            AppearanceState.Instance.Changed -= OnMessageRailAppearanceChanged;
            AppearanceState.Instance.Changed -= OnComposerReferenceAppearanceChanged;
            _transcriptScroll.Dispose();
            if (_chatScrollViewer is not null) _chatScrollViewer.ViewChanged -= OnChatScrollViewChanged;
            ChatListView.RemoveHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(OnTranscriptWheel));
            ChatListView.RemoveHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnTranscriptPointerPressed));
            ChatListView.RemoveHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(OnTranscriptPointerReleased));
            ChatListView.RemoveHandler(UIElement.PointerCanceledEvent, new PointerEventHandler(OnTranscriptPointerCanceled));
            ChatListView.RemoveHandler(UIElement.KeyDownEvent, new KeyEventHandler(OnTranscriptScrollKey));
            _selectionCandidate = null;
            _selectionElement = null;
            _newMessagesPillWired = false;
        }

        private void ShowNewMessagesPill()
        {
            if (_scrollingDisposed || _transcriptScroll.Following || NewMessagesPill is null)
            {
                return;
            }

            if (NewMessagesPill.Visibility == Visibility.Visible)
            {
                return;
            }

            NewMessagesPill.Visibility = Visibility.Visible;
            PlayNewMessagesPillEntrance();
        }

        private void HideNewMessagesPill()
        {
            if (NewMessagesPill is not null)
            {
                NewMessagesPill.Visibility = Visibility.Collapsed;
            }
        }

        /// <summary>The pill rises into place once; hiding stays instant.</summary>
        private void PlayNewMessagesPillEntrance()
        {
            if (NewMessagesPillSlide is null)
            {
                return;
            }

            if (!Services.UiTiming.AnimationsEnabled)
            {
                NewMessagesPill.Opacity = 1;
                NewMessagesPillSlide.Y = 0;
                return;
            }

            NewMessagesPill.Opacity = 0;
            NewMessagesPillSlide.Y = 8;

            var fade = new DoubleAnimation
            {
                To = 1,
                Duration = TimeSpan.FromMilliseconds(150),
                EasingFunction = new ExponentialEase { EasingMode = EasingMode.EaseOut },
            };
            Storyboard.SetTarget(fade, NewMessagesPill);
            Storyboard.SetTargetProperty(fade, "Opacity");

            var rise = new DoubleAnimation
            {
                To = 0,
                Duration = TimeSpan.FromMilliseconds(150),
                EasingFunction = new ExponentialEase { EasingMode = EasingMode.EaseOut },
            };
            Storyboard.SetTarget(rise, NewMessagesPillSlide);
            Storyboard.SetTargetProperty(rise, "Y");

            var storyboard = new Storyboard();
            storyboard.Children.Add(fade);
            storyboard.Children.Add(rise);
            storyboard.Begin();
        }

        private void OnNewMessagesPillClick(object sender, RoutedEventArgs e)
        {
            if (_scrollingDisposed) return;
            JumpToLatestForNewTurn();
            RunAfterLayout(ScrollToLatestAfterLayout);
            ChatInputTextBox?.Focus(FocusState.Programmatic);
        }

        private void JumpToLatestForNewTurn()
        {
            if (_scrollingDisposed) return;
            _scrollInteractionGeneration++;
            _transcriptScroll.ResumeFollowing();
            HideNewMessagesPill();
        }

        private bool TryGetTranscriptMetrics(out TranscriptScrollMetrics metrics)
        {
            metrics = default;
            if (ChatContentGrid.Visibility != Visibility.Visible || Messages.Count == 0)
            {
                return false;
            }
            if (ChatScrollViewer is not { } scroller || scroller.ViewportHeight <= 0)
            {
                return false;
            }

            metrics = new TranscriptScrollMetrics(
                scroller.VerticalOffset, scroller.ScrollableHeight, scroller.ViewportHeight);
            return true;
        }

        private void ChangeTranscriptOffset(double offset)
        {
            if (ChatScrollViewer is not { } scroller) return;
            double target = Math.Clamp(offset, 0, Math.Max(0, scroller.ScrollableHeight));
            RunProgrammaticScroll(() => scroller.ChangeView(null, target, null, disableAnimation: true));
        }

        private void ApplyTranscriptPin(bool pinned)
        {
            _transcriptPinned = pinned;
            if (ChatListView?.ItemsPanelRoot is not ItemsStackPanel panel) return;
            var mode = pinned
                ? ItemsUpdatingScrollMode.KeepLastItemInView
                : ItemsUpdatingScrollMode.KeepScrollOffset;
            if (panel.ItemsUpdatingScrollMode != mode)
            {
                panel.ItemsUpdatingScrollMode = mode;
            }
        }

        private bool TryCaptureTranscriptAnchor(out TranscriptAnchor anchor)
        {
            anchor = default;
            if (ChatListView.ItemsPanelRoot is not ItemsStackPanel panel || ChatScrollViewer is not { } scroller)
                return false;
            var index = panel.FirstVisibleIndex;
            if (index < 0 || ChatListView.ContainerFromIndex(index) is not FrameworkElement row)
                return false;
            if (!VisualTransforms.TryTransformPoint(row, scroller, new Windows.Foundation.Point(), out var origin))
                return false;
            anchor = new TranscriptAnchor(index, origin.Y);
            return true;
        }

        private void RestoreTranscriptAnchor(TranscriptAnchor? anchor, double fallbackOffset)
        {
            RunProgrammaticScroll(() =>
            {
                if (anchor is { } saved && saved.Index >= 0 && saved.Index < Messages.Count)
                {
                    ChatListView.ScrollIntoView(Messages[saved.Index], ScrollIntoViewAlignment.Leading);
                    ChatListView.UpdateLayout();
                    if (ChatScrollViewer is { } scroller && ChatListView.ContainerFromIndex(saved.Index) is FrameworkElement row
                        && VisualTransforms.TryTransformPoint(row, scroller, new Windows.Foundation.Point(), out var origin))
                    {
                        var y = origin.Y;
                        var target = ChatScrollPolicy.RestoreAnchorOffset(
                            scroller.VerticalOffset, y, saved.ViewportY, scroller.ScrollableHeight);
                        scroller.ChangeView(null, target, null, disableAnimation: true);
                        return;
                    }
                }
                if (ChatScrollViewer is { } fallback)
                {
                    fallback.ChangeView(null, Math.Clamp(fallbackOffset, 0, fallback.ScrollableHeight),
                        null, disableAnimation: true);
                }
            });
        }

        private void ScrollTranscriptToLatest()
        {
            if (Messages.Count == 0) return;
            ApplyTranscriptPin(_transcriptPinned);
            RunProgrammaticScroll(() =>
            {
                // Keep the actual last row anchored while virtualization refines
                // estimated heights. An extent change need not raise ViewChanged.
                if (ChatListView.ItemsPanelRoot is ItemsStackPanel panel)
                    panel.ItemsUpdatingScrollMode = _transcriptPinned
                        ? ItemsUpdatingScrollMode.KeepLastItemInView
                        : ItemsUpdatingScrollMode.KeepScrollOffset;
                ChatListView.ScrollIntoView(Messages[Messages.Count - 1], ScrollIntoViewAlignment.Default);
                ChatListView.UpdateLayout();
                var scroller = ChatScrollViewer;
                if (scroller is null || !ChatScrollPolicy.IsConsistent(scroller.VerticalOffset, scroller.ScrollableHeight)
                    || scroller.ScrollableHeight <= 0)
                {
                    return;
                }
                scroller.ChangeView(null, scroller.ScrollableHeight, null, disableAnimation: true);
            });
        }

        private void RunProgrammaticScroll(Action action)
        {
            _programmaticScrollDepth++;
            try
            {
                action();
            }
            finally
            {
                _programmaticScrollDepth--;
            }
        }

        private bool HasTranscriptTextSelection()
        {
            if (_selectionCandidate is { } candidate && HasSelectedText(candidate)) return true;
            if (_selectionElement is { } element)
            {
                if (HasSelectedText(element)) return true;
                _selectionElement = null;
            }
            if (XamlRoot is { } root
                && FocusManager.GetFocusedElement(root) is FrameworkElement focused
                && IsInsideTranscript(focused)
                && HasSelectedText(focused))
            {
                return true;
            }
            return false;
        }

        private FrameworkElement? FindSelectableText(DependencyObject? node)
        {
            while (node is not null && !ReferenceEquals(node, ChatListView))
            {
                if (node is TextBlock { IsTextSelectionEnabled: true } text) return text;
                if (node is RichTextBlock { IsTextSelectionEnabled: true } rich) return rich;
                node = VisualParent(node);
            }
            return null;
        }

        private bool IsInsideTranscript(DependencyObject node)
        {
            for (var current = node; current is not null; current = VisualParent(current))
            {
                if (ReferenceEquals(current, ChatListView)) return true;
            }
            return false;
        }

        private static DependencyObject? VisualParent(DependencyObject node)
        {
            try
            {
                return VisualTreeHelper.GetParent(node);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        private static bool HasSelectedText(FrameworkElement element) => element switch
        {
            TextBlock text => text.SelectedText.Length > 0,
            RichTextBlock rich => rich.SelectedText.Length > 0,
            _ => false,
        };

        private sealed class ChatTranscriptScrollHost : ITranscriptScrollHost
        {
            private readonly ChatView _view;

            public ChatTranscriptScrollHost(ChatView view) => _view = view;

            public bool AnimationsEnabled => UiTiming.AnimationsEnabled;
            public bool HasTextSelection => _view.HasTranscriptTextSelection();
            public bool TryGetMetrics(out TranscriptScrollMetrics metrics) => _view.TryGetTranscriptMetrics(out metrics);
            public void ChangeView(double offset) => _view.ChangeTranscriptOffset(offset);
            public void SetPinned(bool pinned) => _view.ApplyTranscriptPin(pinned);
            public bool TryCaptureAnchor(out TranscriptAnchor anchor) => _view.TryCaptureTranscriptAnchor(out anchor);
            public void RestoreAnchor(TranscriptAnchor? anchor, double fallbackOffset) => _view.RestoreTranscriptAnchor(anchor, fallbackOffset);
            public void ScrollToLatest() => _view.ScrollTranscriptToLatest();
        }
    }
}
