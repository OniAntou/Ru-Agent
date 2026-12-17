using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using RuApp.Services;

namespace RuApp.Views;

/// <summary>
/// The main view's column handles, as the chat's: dragging either edge widens or narrows the
/// column symmetrically, through the shared <see cref="ConversationWidthState"/>, so the chat
/// takes the same width when the user returns to it.
/// </summary>
public sealed partial class SubagentTreeView
{
    // The column's side padding (DetailScroll's StackPanel margin).
    private const double ColumnPadding = 20;
    private bool _widthDragging;
    private bool _widthDragRight;
    private bool _widthMoved;
    private bool _widthPreviewPending;
    private double _widthDragOrigin;
    private double _widthDragStart;
    private double _widthPreviewTarget;

    /// <summary>The width the column may take in this view, for the shared state's clamp.</summary>
    public double ColumnViewportWidth => Math.Max(0, DetailBody.ActualWidth - 2 * ColumnPadding);

    private void OnDetailBodySizeChanged(object sender, SizeChangedEventArgs e)
    {
        ApplyColumnWidth();
        UpdateWidthHandleBounds();
    }

    /// <summary>
    /// Gives the conversation column its width outright. A ScrollViewer centres content by its
    /// desired width, so a MaxWidth alone let a column of short rows (a capped user bubble)
    /// shift sideways from the composer below it.
    /// </summary>
    private void ApplyColumnWidth()
    {
        if (DetailBody.ActualWidth <= 0) return;
        DetailColumn.Width = Math.Max(0, Math.Min(WidthState.ContentWidth, DetailBody.ActualWidth - 2 * ColumnPadding));
    }

    /// <summary>Places the grab layer on the edges the column is about to draw.</summary>
    private void UpdateWidthHandleBounds()
    {
        if (!DetailOnly || DetailBody.ActualWidth <= 0) return;
        var bounds = ConversationColumnBounds.For(DetailBody.ActualWidth, 0, ColumnPadding, ColumnPadding, 0, WidthState.ContentWidth);
        WidthHandleLayer.Margin = new Thickness(bounds.Left - ConversationWidthState.HandleOutset, 20, 0, 20);
        WidthHandleLayer.Width = bounds.Width + ConversationWidthState.HandleOutset * 2;
    }

    private void OnWidthHandlePointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not UIElement handle) return;
        var point = e.GetCurrentPoint(DetailBody);
        if (!point.Properties.IsLeftButtonPressed) return;
        WidthState.BeginDrag();
        _widthDragging = true;
        _widthDragRight = ReferenceEquals(sender, WidthHandleRight);
        _widthDragOrigin = point.Position.X;
        _widthDragStart = WidthState.ContentWidth;
        _widthPreviewTarget = _widthDragStart;
        _widthMoved = false;
        SetWidthGripVisible(sender, true);
        handle.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void OnWidthHandlePointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_widthDragging) return;
        var delta = e.GetCurrentPoint(DetailBody).Position.X - _widthDragOrigin;
        if (Math.Abs(delta) > 1) _widthMoved = true;
        _widthPreviewTarget = _widthDragStart + (_widthDragRight ? delta : -delta) * 2;
        // Pointer reports outrun frames: one width per queued pass.
        if (_widthPreviewPending) { e.Handled = true; return; }
        _widthPreviewPending = true;
        if (!DispatcherQueue.TryEnqueue(() =>
            {
                _widthPreviewPending = false;
                if (_widthDragging) WidthState.PreviewWidth(_widthPreviewTarget);
            }))
            _widthPreviewPending = false;
        e.Handled = true;
    }

    private void OnWidthHandlePointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_widthDragging) return;
        EndWidthDrag(sender, e, keep: _widthMoved);
        e.Handled = true;
    }

    private void OnWidthHandlePointerCanceled(object sender, PointerRoutedEventArgs e)
    {
        if (_widthDragging) EndWidthDrag(sender, e, keep: false);
    }

    private void EndWidthDrag(object sender, PointerRoutedEventArgs e, bool keep)
    {
        _widthDragging = false;
        _widthPreviewPending = false;
        if (keep) WidthState.PreviewWidth(_widthPreviewTarget);
        else WidthState.CancelDrag();
        if (sender is UIElement handle)
        {
            handle.ReleasePointerCapture(e.Pointer);
            SetWidthGripVisible(handle, false);
        }
    }

    private void OnWidthHandlePointerEntered(object sender, PointerRoutedEventArgs e) => SetWidthGripVisible(sender, true);

    private void OnWidthHandlePointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (!_widthDragging) SetWidthGripVisible(sender, false);
    }

    private void SetWidthGripVisible(object sender, bool visible)
    {
        if (ReferenceEquals(sender, WidthHandleLeft)) WidthGripLeft.Opacity = visible ? 1 : 0;
        else if (ReferenceEquals(sender, WidthHandleRight)) WidthGripRight.Opacity = visible ? 1 : 0;
    }
}
