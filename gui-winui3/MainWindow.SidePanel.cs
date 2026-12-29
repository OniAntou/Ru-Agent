using System;
using System.Collections.Generic;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RuApp.Services;

namespace RuApp
{
    /// <summary>
    /// The title bar keeps the workspace-sidebar toggle at the left edge and the
    /// update action beside the caption buttons. Register separate passthrough
    /// regions so the space between them remains available for dragging.
    /// </summary>
    public sealed partial class MainWindow
    {
        private Windows.Graphics.RectInt32? _titleBarActionsRegion;
        private Windows.Graphics.RectInt32? _navigationSidebarRegion;
        private Windows.Graphics.RectInt32? _titleBarHistoryRegion;
        private bool _titleBarRegionRefused;
        private bool _titleBarRegionQueued;

        /// <summary>
        /// Back and forward start this far inside the toggle's slot. Each slot has an empty
        /// margin around a small icon; without the overlap the icons sit ~40 px apart.
        /// </summary>
        private const double HistoryOverlap = 6;

        private void InitializeSidePanelToggle()
        {
            if (AppTitleBar is null || NavigationSidebarToggleButton is null)
            {
                return;
            }

            AppTitleBar.Loaded += (_, _) => UpdateTitleBarToggleLayout();
            AppTitleBar.SizeChanged += (_, _) => UpdateTitleBarToggleLayout();
            NavigationSidebarToggleButton.SizeChanged += (_, _) => QueueSidePanelToggleRegion();
            TitleBarHistory.SizeChanged += (_, _) => QueueSidePanelToggleRegion();
            TitleBarActions.SizeChanged += (_, _) => QueueSidePanelToggleRegion();
            Activated += OnWindowActivatedForSidePanelToggle;
        }

        private void QueueSidePanelToggleRegion()
        {
            if (_closed || _titleBarRegionQueued) return;
            _titleBarRegionQueued = true;
            if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    _titleBarRegionQueued = false;
                    if (_closed || AppTitleBar?.XamlRoot is not { } root) return;
                    ApplySidePanelToggleRegion(root.RasterizationScale);
                }))
            {
                _titleBarRegionQueued = false;
            }
        }

        private void UpdateTitleBarToggleLayout()
        {
            if (_appWindow is null
                || AppTitleBar?.XamlRoot is not { } xamlRoot
                || NavigationSidebarToggleButton is null)
            {
                return;
            }

            double scale = xamlRoot.RasterizationScale;
            double captionHeight = TitleBarLayout.PixelsToLayoutUnits(_appWindow.TitleBar.Height, scale);
            if (captionHeight > 0)
            {
                NavigationSidebarToggleButton.Height = captionHeight;
                TitleBarActions.Height = captionHeight;
            }

            NavigationSidebarToggleButton.Margin = new Thickness(
                TitleBarLayout.InsetInLayoutUnits(_appWindow.TitleBar.LeftInset, scale), 0, 0, 0);
            // Back and forward follow the toggle: its slot is 46 wide until measured.
            TitleBarHistory.Height = captionHeight > 0 ? captionHeight : TitleBarHistory.Height;
            TitleBarHistory.Margin = new Thickness(
                NavigationSidebarToggleButton.Margin.Left
                    + (NavigationSidebarToggleButton.ActualWidth > 0 ? NavigationSidebarToggleButton.ActualWidth : 46)
                    - HistoryOverlap,
                0, 0, 0);
            TitleBarActions.Margin = new Thickness(
                0,
                0,
                TitleBarLayout.InsetInLayoutUnits(_appWindow.TitleBar.RightInset, scale),
                0);
            ApplySidePanelToggleRegion(scale);
        }

        private void ApplySidePanelToggleRegion(double scale)
        {
            if (_appWindow is null
                || NavigationSidebarToggleButton is null
                || NavigationSidebarToggleButton.ActualWidth <= 0)
            {
                return;
            }

            var navigation = RegionFor(NavigationSidebarToggleButton);
            var history = RegionFor(TitleBarHistory);
            var update = TitleBarUpdateButton.Visibility == Visibility.Visible ? RegionFor(TitleBarActions) : null;
            if (Nullable.Equals(_navigationSidebarRegion, navigation)
                && Nullable.Equals(_titleBarHistoryRegion, history)
                && Nullable.Equals(_titleBarActionsRegion, update)) return;
            var regions = new List<Windows.Graphics.RectInt32>();
            if (navigation is { } left) regions.Add(left);
            if (history is { } middle) regions.Add(middle);
            if (update is { } right) regions.Add(right);
            // The window's non-client input source is sometimes refused with E_INVALIDARG
            // while the window relayouts (seen when the side panel preview changes). The
            // app's crash policy treats ArgumentException as fatal, so a refused update is
            // traced once and retried on the next layout pass instead of closing Ru.
            try
            {
                var source = InputNonClientPointerSource.GetForWindowId(_appWindow.Id);
                source.SetRegionRects(
                    NonClientRegionKind.Passthrough,
                    regions.ToArray());
                _titleBarRegionRefused = false;
            }
            catch (Exception error) when (error is ArgumentException or System.Runtime.InteropServices.COMException)
            {
                if (!_titleBarRegionRefused)
                {
                    GuiDiagnosticWriter.AppendTraceLine($"[MainWindow] title bar regions not updated: {error.GetType().Name} 0x{error.HResult:X8}");
                }

                _titleBarRegionRefused = true;
                return;
            }

            _navigationSidebarRegion = navigation;
            _titleBarHistoryRegion = history;
            _titleBarActionsRegion = update;

            Windows.Graphics.RectInt32? RegionFor(FrameworkElement element)
            {
                if (element.ActualWidth <= 0 || element.ActualHeight <= 0) return null;
                if (!VisualTransforms.TryTransformBounds(element, null, new Windows.Foundation.Rect(
                        0, 0, element.ActualWidth, element.ActualHeight), out var bounds)) return null;
                return TitleBarLayout.ToPhysicalRect(bounds, scale);
            }
        }

        private void OnWindowActivatedForSidePanelToggle(object sender, WindowActivatedEventArgs args)
        {
            if (NavigationSidebarToggleButton is null)
            {
                return;
            }

            bool isActive = args.WindowActivationState != WindowActivationState.Deactivated;
            Services.UiMotion.FadeOpacity(NavigationSidebarToggleButton, isActive ? 1 : 0.55);
            Services.UiMotion.FadeOpacity(TitleBarHistory, isActive ? 1 : 0.55);
        }

        /// <summary>
        /// The chat reports whether its side panel can show and whether it is hidden;
        /// keep the command palette in sync with the conversation header control.
        /// </summary>
        public void UpdateSidePanelToggleState(bool canToggle, bool isHidden)
        {
            Shell.SetSidePanelState(canToggle, isHidden);
        }
    }
}
