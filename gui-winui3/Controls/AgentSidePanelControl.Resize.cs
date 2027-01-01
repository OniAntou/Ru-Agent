using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using RuApp.Services;

namespace RuApp.Controls;

public sealed partial class AgentSidePanelControl
{
    private uint? _resizePointerId;
    private double _resizeStartWidth;
    private double _resizeStartX;
    private double _pendingPanelWidth;
    private bool _panelResizeQueued;
    private bool _gripHovered;

    private void OnGripPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _gripHovered = true;
        UpdateGripAffordance();
    }

    private void OnGripPointerExited(object sender, PointerRoutedEventArgs e)
    {
        _gripHovered = false;
        UpdateGripAffordance();
    }

    /// <summary>The divider brightens while the grip is hovered or dragged; no handle is drawn on it.</summary>
    private void UpdateGripAffordance() =>
        PanelDivider.Opacity = _gripHovered || _resizePointerId is not null ? 0.9 : 0.6;

    private void OnGripPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (PanelHost.Visibility != Visibility.Visible || PanelHost.HorizontalAlignment != HorizontalAlignment.Right
            || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (!PanelResizeGrip.CapturePointer(e.Pointer)) return;
        _resizePointerId = e.Pointer.PointerId;
        _resizeStartWidth = PanelHost.Width;
        _resizeStartX = e.GetCurrentPoint(this).Position.X;
        UpdateGripAffordance();
        e.Handled = true;
    }

    private void OnGripPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_resizePointerId != e.Pointer.PointerId) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { EndPanelResize(); return; }
        _pendingPanelWidth = _resizeStartWidth + _resizeStartX - e.GetCurrentPoint(this).Position.X;
        if (!_panelResizeQueued)
        {
            _panelResizeQueued = true;
            if (!DispatcherQueue.TryEnqueue(() =>
                {
                    _panelResizeQueued = false;
                    if (_resizePointerId is null) return;
                    SetPanelWidth(_pendingPanelWidth);
                }))
            {
                _panelResizeQueued = false;
            }
        }
        e.Handled = true;
    }

    private void OnGripPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_resizePointerId == e.Pointer.PointerId) { EndPanelResize(); e.Handled = true; }
    }

    private void OnGripPointerCanceled(object sender, PointerRoutedEventArgs e)
    {
        if (_resizePointerId == e.Pointer.PointerId) EndPanelResize();
    }

    private void EndPanelResize()
    {
        if (_resizePointerId is null) return;
        _resizePointerId = null;
        PanelResizeGrip.ReleasePointerCaptures();
        UpdateGripAffordance();
        WidthCommitted?.Invoke(this, PanelResizeGrip.PanelWidth);
    }

    private void SetPanelWidth(double width)
    {
        width = AgentSidePanelPolicy.ClampWidth(width, PanelResizeGrip.MaximumWidth);
        PanelHost.Width = width;
        PanelResizeGrip.PanelWidth = width;
        WidthChanged?.Invoke(this, width);
    }

    private void OnPanelWidthRequested(object? sender, double width)
    {
        SetPanelWidth(width);
        WidthCommitted?.Invoke(this, PanelResizeGrip.PanelWidth);
    }
}
