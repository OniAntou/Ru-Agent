using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using RuApp.Services;

namespace RuApp;

/// <summary>
/// Swaps a workspace-group, Recents or CLI row's leading icon for its disclosure
/// chevron and reveals the trailing add button only while the pointer is over the
/// row or keyboard focus is inside it.
/// </summary>
public sealed partial class MainWindow
{
    private sealed class SidebarRowInteraction
    {
        public SidebarRowInteraction() { }
        public bool PointerInside;
    }

    private readonly ConditionalWeakTable<FrameworkElement, SidebarRowInteraction> _sidebarRowInteraction = new();

    private void SidebarRow_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (sender is FrameworkElement row)
        {
            _sidebarRowInteraction.GetOrCreateValue(row).PointerInside = true;
            UpdateSidebarRowActions(row);
        }
    }

    private void SidebarRow_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (sender is FrameworkElement row)
        {
            _sidebarRowInteraction.GetOrCreateValue(row).PointerInside = false;
            UpdateSidebarRowActions(row);
        }
    }

    private void SidebarRow_GotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement row) UpdateSidebarRowActions(row);
    }

    private void SidebarRow_LostFocus(object sender, RoutedEventArgs e)
    {
        // Let focus settle on its new element before deciding whether it left.
        if (sender is FrameworkElement row) DispatcherQueue.TryEnqueue(() => UpdateSidebarRowActions(row));
    }

    private void UpdateSidebarRowActions(FrameworkElement row)
    {
        if (row.XamlRoot is null) return;
        var state = _sidebarRowInteraction.GetOrCreateValue(row);
        var focusedInside = false;
        for (var node = FocusManager.GetFocusedElement(row.XamlRoot) as DependencyObject; node is not null; node = VisualTreeHelper.GetParent(node))
            if (ReferenceEquals(node, row)) { focusedInside = true; break; }
        SetSidebarRowActionsVisible(row, state.PointerInside || focusedInside);
    }

    /// <summary>
    /// Fades a row's add buttons and chevrons in or out. Hidden buttons also leave
    /// hit testing, so an invisible control never answers a click; they stay tab
    /// stops so keyboard users reach them and focusing the row reveals them.
    /// </summary>
    private static void SetSidebarRowActionsVisible(FrameworkElement row, bool visible)
    {
        foreach (var name in new[] { "WorkspaceGroupAddButton", "RecentsAddButton" })
        {
            if (row.FindName(name) is Button button)
            {
                UiMotion.FadeOpacity(button, visible ? 1.0 : 0.0);
                button.IsHitTestVisible = visible;
                AutomationProperties.SetAccessibilityView(button, visible ? AccessibilityView.Content : AccessibilityView.Raw);
            }
        }

        foreach (var name in new[] { "WorkspaceGroupIcon", "RecentsIcon", "CliIcon" })
        {
            if (row.FindName(name) is FrameworkElement icon)
            {
                UiMotion.FadeOpacity(icon, visible ? 0.0 : 1.0);
            }
        }

        foreach (var name in new[] { "WorkspaceGroupChevron", "RecentsChevron", "CliChevron" })
        {
            if (row.FindName(name) is FrameworkElement chevron)
            {
                UiMotion.FadeOpacity(chevron, visible ? 1.0 : 0.0);
            }
        }
    }
}
