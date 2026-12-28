using System;
using System.Collections.Generic;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using RuApp.Services;

namespace RuApp.Views;

public sealed partial class ChatView
{
    /// <summary>The same singleton the root and message templates bind to.</summary>
    public ConversationWidthState WidthState => ConversationWidthState.Instance;

    private ConversationWidthState? _conversationWidth;
    private bool _conversationWidthDragging;
    private bool _conversationWidthDragRight;
    private bool _conversationWidthMoved;
    private double _conversationWidthDragOrigin;
    private double _conversationWidthDragStart;
    private bool _conversationWidthPreviewPending;
    private bool _conversationWidthDeferTranscript;
    private double _conversationWidthPreviewTarget;
    private double _conversationWidthAppliedPreviewTarget = double.NaN;
    private DispatcherQueueTimer? _deferredTranscriptReflowTimer;
    private bool _deferredTranscriptReflowPending;
    private bool _rootResizeDeferring;

    private void InitializeConversationWidth()
    {
        _conversationWidth = ConversationWidthState.Instance;
        _conversationWidth.PropertyChanged += OnConversationWidthChanged;
        ApplyConversationWidth(Messages);
        Loaded += (_, _) => UpdateConversationWidthViewport();
        UpdateConversationWidthViewport();
    }

    private void OnConversationWidthChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not nameof(ConversationWidthState.ContentWidth)) return;
        // A side-panel drag narrows the window's room for the column too.
        if (_conversationWidthDragging || _sidePanelWidthDragging || _rootResizeDeferring)
        {
            ApplyConversationWidthPreview();
            return;
        }

        // Realized rows only (through ApplyInputWidth); the rest of the history takes the
        // width when it is realized.
        ApplyConversationWidth(null);
    }

    /// <summary>
    /// Applies the column width to what is on screen; <paramref name="messages"/> are rows
    /// just added (or a reloaded history) that take it before they are realized.
    /// </summary>
    private void ApplyConversationWidth(System.Collections.Generic.IEnumerable<Models.ChatMessageItem>? messages)
    {
        var width = _conversationWidth?.ContentWidth ?? ConversationWidthState.DefaultWidth;
        UpdateConversationWidthLayerBounds(width);
        if (messages is not null)
        {
            foreach (var message in messages) message.ContentWidth = width;
        }

        if (RootGrid is not null && RootGrid.ActualWidth > 0) ApplyInputWidth();
    }

    /// <summary>
    /// The drag path, for the column handles and the side panel's grip. Pointer
    /// reports arrive far faster than frames, so the moved handlers only record the
    /// latest target and queue one pass; this applies that width to what is on
    /// screen — grab layer, rows in the viewport, composer, rail — instead of
    /// fanning the width out to every message in history on every report.
    /// Rows realized later sync from the singleton in LayoutMessageColumn, and
    /// the drag's end lays out every realized row once.
    /// </summary>
    private void ApplyConversationWidthPreview()
    {
        var width = _conversationWidth?.ContentWidth ?? ConversationWidthState.DefaultWidth;
        UpdateConversationWidthLayerBounds(width);
        if (_conversationWidthDeferTranscript || _sidePanelDeferTranscript || _rootResizeDeferring)
        {
            // Heavy rows keep their old width while the handles, composer and panel follow
            // the pointer; OnRelease/Commit lays the realized rows out once with the new width.
            PositionRealizedMessageColumnsForReserve();
        }
        else
        {
            LayoutRealizedMessageColumns(onScreenOnly: true);
        }

        ApplyComposerWidth();
        UpdateMessageRailVisibility();
    }

    private void QueueConversationWidthPreview()
    {
        if (_conversationWidthPreviewPending) return;
        _conversationWidthPreviewPending = true;
        if (!DispatcherQueue.TryEnqueue(() =>
            {
                _conversationWidthPreviewPending = false;
                if (!_conversationWidthDragging || _conversationWidth is not { } width) return;
                _conversationWidthAppliedPreviewTarget = _conversationWidthPreviewTarget;
                width.PreviewWidth(_conversationWidthPreviewTarget);
            }))
        {
            _conversationWidthPreviewPending = false;
        }
    }

    /// <summary>
    /// Keeps the invisible grab layer on the reading column's edges, including the
    /// side-panel reserve. The bounds come from the same arithmetic that sizes every
    /// message column (<see cref="LayoutMessageColumn"/>), not from measuring a realized
    /// row: this runs right after a width change, before the next layout pass, so a
    /// measured row still had its old (or first-measure) width. That left the handles
    /// stranded inside the text and the real edges unresponsive until a resize.
    /// </summary>
    private void UpdateConversationWidthLayerBounds(double width)
    {
        if (ChatListView is null || ChatContentGrid is null) return;
        var bounds = ConversationColumnBounds.For(
            hostWidth: ChatListView.ActualWidth > 0 ? ChatListView.ActualWidth : ChatContentGrid.ActualWidth,
            hostLeft: ChatListView.ActualWidth > 0
                      && VisualTransforms.TryTransformPoint(ChatListView, ChatContentGrid, new Windows.Foundation.Point(0, 0), out var listOrigin)
                ? listOrigin.X
                : 0,
            paddingLeft: ChatListView.Padding.Left,
            paddingRight: ChatListView.Padding.Right,
            sidePanelReserve: _sidePanelReserveWidth,
            contentWidth: width);

        ConversationWidthLayer.HorizontalAlignment = HorizontalAlignment.Left;
        ConversationWidthLayer.Margin = new Thickness(bounds.Left - ConversationWidthState.HandleOutset, 20, 0, 20);
        ConversationWidthLayer.Width = bounds.Width + ConversationWidthState.HandleOutset * 2;
    }

    private void UpdateConversationWidthViewport()
    {
        var hostWidth = ChatContentGrid.ActualWidth;
        if (hostWidth <= 0 || ChatListView is null) return;
        var available = Math.Max(0,
            hostWidth - _sidePanelReserveWidth - ChatListView.Padding.Left - ChatListView.Padding.Right);
        _conversationWidth?.SetViewportWidth(available + ConversationWidthState.EdgeBudget);
    }

    private void OnChatContentSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateConversationWidthViewport();
        UpdateConversationWidthLayerBounds(_conversationWidth?.ContentWidth ?? ConversationWidthState.DefaultWidth);
    }

    private void OnConversationWidthHandlePointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_conversationWidth is null || sender is not UIElement handle) return;
        var point = e.GetCurrentPoint(ChatContentGrid);
        if (!point.Properties.IsLeftButtonPressed) return;
        _conversationWidth.BeginDrag();
        _conversationWidthDragging = true;
        _conversationWidthDragRight = ReferenceEquals(sender, ConversationWidthRightHandle);
        _conversationWidthDragOrigin = point.Position.X;
        _conversationWidthDragStart = _conversationWidth.ContentWidth;
        _conversationWidthMoved = false;
        _conversationWidthPreviewPending = false;
        _conversationWidthPreviewTarget = _conversationWidthDragStart;
        _conversationWidthAppliedPreviewTarget = double.NaN;
        _conversationWidthDeferTranscript = ShouldDeferTranscriptReflow();
        SetConversationWidthGripVisible(sender, true);
        handle.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void OnConversationWidthHandlePointerEntered(object sender, PointerRoutedEventArgs e) =>
        SetConversationWidthGripVisible(sender, true);

    private void OnConversationWidthHandlePointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (!_conversationWidthDragging) SetConversationWidthGripVisible(sender, false);
    }

    private void SetConversationWidthGripVisible(object sender, bool visible)
    {
        if (ReferenceEquals(sender, ConversationWidthLeftHandle))
            ConversationWidthLeftGrip.Opacity = visible ? 1 : 0;
        else if (ReferenceEquals(sender, ConversationWidthRightHandle))
            ConversationWidthRightGrip.Opacity = visible ? 1 : 0;
    }

    private void OnConversationWidthHandlePointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_conversationWidthDragging || _conversationWidth is null
            || sender is not UIElement)
        {
            return;
        }

        var x = e.GetCurrentPoint(ChatContentGrid).Position.X;
        var delta = x - _conversationWidthDragOrigin;
        if (Math.Abs(delta) > 1) _conversationWidthMoved = true;
        var outward = _conversationWidthDragRight ? delta : -delta;
        _conversationWidthPreviewTarget = _conversationWidthDragStart + outward * 2;
        QueueConversationWidthPreview();
        e.Handled = true;
    }

    private void OnConversationWidthHandlePointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_conversationWidthDragging) return;
        _conversationWidthDragging = false;
        _conversationWidthPreviewPending = false;
        if (_conversationWidth is not null && !_conversationWidthMoved)
        {
            _conversationWidth.CancelDrag();
        }
        else if (_conversationWidth is not null)
        {
            // Flush the last coalesced target without a pass of its own, then lay out
            // once: previews only touched the rows on screen, so the realized rows
            // above and below still carry an earlier width until this pass, and
            // unrealized rows until they are realized.
            if (_conversationWidthAppliedPreviewTarget != _conversationWidthPreviewTarget)
            {
                _conversationWidthDragging = true;
                _conversationWidth.PreviewWidth(_conversationWidthPreviewTarget);
                _conversationWidthDragging = false;
            }

            ApplyConversationWidth(null);
        }

        _conversationWidthDeferTranscript = false;
        if (sender is UIElement handle) handle.ReleasePointerCapture(e.Pointer);
        if (sender is UIElement released) SetConversationWidthGripVisible(released, false);
        e.Handled = true;
    }

    private void OnConversationWidthHandlePointerCanceled(object sender, PointerRoutedEventArgs e) =>
        CancelConversationWidthDrag(sender, e);

    private void OnConversationWidthHandlePointerCaptureLost(object sender, PointerRoutedEventArgs e) =>
        CancelConversationWidthDrag(sender, e);

    private void CancelConversationWidthDrag(object sender, PointerRoutedEventArgs e)
    {
        if (!_conversationWidthDragging) return;
        _conversationWidthDragging = false;
        _conversationWidthPreviewPending = false;
        _conversationWidth?.CancelDrag();
        _conversationWidthDeferTranscript = false;
        if (sender is UIElement handle) handle.ReleasePointerCapture(e.Pointer);
        if (sender is UIElement released) SetConversationWidthGripVisible(released, false);
    }

    /// <summary>
    /// True when the rows now on screen would cost more to reflow than a live gesture can
    /// afford. Runs only when a gesture starts or a root size changes; the rows come from
    /// the virtualized panel's visible range, never from the whole history.
    /// </summary>
    private bool ShouldDeferTranscriptReflow()
    {
        if (ChatListView?.ItemsPanelRoot is not ItemsStackPanel panel || Messages.Count == 0) return false;
        int first = Math.Max(0, panel.FirstVisibleIndex);
        int last = Math.Min(Messages.Count - 1, panel.LastVisibleIndex);
        if (first > last) return false;
        var visible = new List<string?>(last - first + 1);
        for (int index = first; index <= last; index++) visible.Add(Messages[index].Content);
        return TranscriptResizePolicy.ShouldDeferLiveReflow(visible);
    }

    private void ScheduleDeferredTranscriptReflow()
    {
        if (_deferredTranscriptReflowTimer is null)
        {
            _deferredTranscriptReflowTimer = DispatcherQueue.CreateTimer();
            _deferredTranscriptReflowTimer.IsRepeating = false;
            _deferredTranscriptReflowTimer.Tick += OnDeferredTranscriptReflowTick;
        }

        _deferredTranscriptReflowPending = true;
        _rootResizeDeferring = true;
        _deferredTranscriptReflowTimer.Stop();
        _deferredTranscriptReflowTimer.Interval =
            TimeSpan.FromMilliseconds(TranscriptResizePolicy.DeferredReflowDelayMilliseconds);
        _deferredTranscriptReflowTimer.Start();
    }

    private void CancelDeferredTranscriptReflow()
    {
        _deferredTranscriptReflowTimer?.Stop();
        _deferredTranscriptReflowPending = false;
        _rootResizeDeferring = false;
    }

    private void StopDeferredTranscriptReflow()
    {
        CancelDeferredTranscriptReflow();
        if (_deferredTranscriptReflowTimer is not null)
        {
            _deferredTranscriptReflowTimer.Tick -= OnDeferredTranscriptReflowTick;
            _deferredTranscriptReflowTimer = null;
        }
    }

    private void OnDeferredTranscriptReflowTick(DispatcherQueueTimer sender, object args)
    {
        sender.Stop();
        if (!_deferredTranscriptReflowPending || _scrollingDisposed) return;
        _deferredTranscriptReflowPending = false;
        CancelDeferredTranscriptReflow();
        ApplyInputWidth();
    }
}
