using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using RuApp.Services;

namespace RuApp;

public sealed partial class MainWindow
{
    private void OnSidebarSectionToggleClick(object sender, RoutedEventArgs e)
    {
        if (sender is Microsoft.UI.Xaml.Controls.Button { Tag: string key }) RunSidebarRowMotion(() => Sidebar.ToggleSection(key));
    }

    private readonly SidebarLayoutState _sidebarLayout = new();
    private uint? _sidebarResizePointerId;
    private double _sidebarResizeStartX;
    private double _sidebarResizeStartWidth;

    private void ApplyResponsiveShell(double width) => ApplySidebarLayout();

    private void ApplySidebarLayout()
    {
        SidebarColumn.MaxWidth = ResponsiveLayoutPolicy.MaximumSidebarWidth;
        SidebarColumn.MinWidth = _sidebarLayout.IsHidden ? 0 : ResponsiveLayoutPolicy.MinimumSidebarWidth;
        SidebarColumn.Width = new GridLength(_sidebarLayout.VisibleWidth);
        NavigationSidebar.Visibility = _sidebarLayout.IsHidden ? Visibility.Collapsed : Visibility.Visible;
        // Give the UserControl a real hit rectangle; negative margins in a 1px
        // column are clipped by UserControl and leave a nearly unclickable grip.
        SidebarDividerColumn.Width = new GridLength(_sidebarLayout.IsHidden ? 0 : SidebarResizer.Width);
        SidebarResizer.Visibility = NavigationSidebar.Visibility;
        SidebarResizer.SidebarWidth = _sidebarLayout.ExpandedWidth;
        // The resizer column is the gap on the sidebar's side; every other edge keeps its own.
        bool right = _appliedSidebarSide == AppearanceSidebarSide.Right;
        ContentSurface.Margin = new Thickness(
            _sidebarLayout.IsHidden || right ? 8 : 0, 0,
            _sidebarLayout.IsHidden || !right ? 8 : 0, 8);
        string label = Localization.Instance.Get(_sidebarLayout.IsHidden ? "sidebar.show" : "sidebar.hide");
        AutomationProperties.SetName(NavigationSidebarToggleButton, label);
        Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(NavigationSidebarToggleButton, label);
    }

    private void SetSidebarWidth(double width)
    {
        if (_sidebarLayout.IsHidden) return;
        _sidebarLayout.SetWidth(width);
        ApplySidebarLayout();
    }

    private void NudgeSidebarWidth(double delta) => SetSidebarWidth(_sidebarLayout.ExpandedWidth + delta);

    private void OnNavigationSidebarToggleClick(object sender, RoutedEventArgs e)
    {
        if (SettingsModalOverlay.Visibility == Visibility.Visible) return;
        EndSidebarResize();
        _sidebarLayout.Toggle();
        PlaySidebarToggle();
        if (_sidebarLayout.IsHidden) NavigationSidebarToggleButton.Focus(FocusState.Programmatic);
    }

    private int _sidebarMotion;

    /// <summary>
    /// The sidebar slides and the content moves with it as one sheet. The column width
    /// changes only once (before a show, after a hide), so the transcript is not laid
    /// out again on every frame.
    /// </summary>
    private void PlaySidebarToggle()
    {
        int motion = ++_sidebarMotion;
        SlideShell(0, animate: false);
        double away = -SidebarDragDirection * (_sidebarLayout.ExpandedWidth + SidebarResizer.Width);
        if (!_sidebarLayout.IsHidden)
        {
            ApplySidebarLayout();
            SlideShell(away, animate: false);
            SlideShell(0);
            return;
        }

        if (!UiTiming.AnimationsEnabled)
        {
            ApplySidebarLayout();
            return;
        }

        SlideShell(away);
        UiMotion.After(UiMotion.SlideMilliseconds, () =>
        {
            if (motion != _sidebarMotion) return;
            ApplySidebarLayout();
            RootLayoutGrid.UpdateLayout();
            SlideShell(0, animate: false);
        });
    }

    private void SlideShell(double x, bool animate = true)
    {
        UiMotion.SlideX(NavigationSidebar, x, animate);
        UiMotion.SlideX(SidebarResizer, x, animate);
        UiMotion.SlideX(ContentSurface, x, animate);
    }

    private void OnSidebarWidthRequested(object? sender, double width) => SetSidebarWidth(width);

    private void Resizer_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_sidebarLayout.IsHidden || !e.GetCurrentPoint(RootLayoutGrid).Properties.IsLeftButtonPressed) return;
        if (!SidebarResizer.CapturePointer(e.Pointer)) return;
        _sidebarResizePointerId = e.Pointer.PointerId;
        _sidebarResizeStartX = e.GetCurrentPoint(RootLayoutGrid).Position.X;
        _sidebarResizeStartWidth = _sidebarLayout.ExpandedWidth;
        e.Handled = true;
    }

    private void Resizer_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_sidebarResizePointerId != e.Pointer.PointerId) return;
        var point = e.GetCurrentPoint(RootLayoutGrid);
        if (!point.Properties.IsLeftButtonPressed) { EndSidebarResize(); return; }
        SetSidebarWidth(_sidebarResizeStartWidth + (point.Position.X - _sidebarResizeStartX) * SidebarDragDirection);
        e.Handled = true;
    }

    private void Resizer_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_sidebarResizePointerId != e.Pointer.PointerId) return;
        SetSidebarWidth(_sidebarResizeStartWidth + (e.GetCurrentPoint(RootLayoutGrid).Position.X - _sidebarResizeStartX) * SidebarDragDirection);
        EndSidebarResize();
        e.Handled = true;
    }

    private void Resizer_PointerCanceled(object sender, PointerRoutedEventArgs e)
    {
        if (_sidebarResizePointerId == e.Pointer.PointerId) EndSidebarResize();
    }

    private void Resizer_PointerCaptureLost(object sender, PointerRoutedEventArgs e) => Resizer_PointerCanceled(sender, e);
    private void Resizer_Unloaded(object sender, RoutedEventArgs e) => EndSidebarResize();

    private void EndSidebarResize()
    {
        if (_sidebarResizePointerId is null) return;
        _sidebarResizePointerId = null;
        SidebarResizer.ReleasePointerCaptures();
    }

    private void Resizer_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        EndSidebarResize();
        SetSidebarWidth(ResponsiveLayoutPolicy.DefaultSidebarWidth);
        e.Handled = true;
    }

}
