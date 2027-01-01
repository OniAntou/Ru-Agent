using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RuApp.Services;
using RuApp.ViewModels;
using Windows.Foundation;

namespace RuApp;

/// <summary>
/// Glides realized sidebar rows from their previous position to the layout slot a
/// chevron toggle produced. The list has no native container transitions: recycled
/// containers can start off-screen and fly in, so this motion is owned here and can
/// be retargeted by the next toggle.
/// </summary>
public sealed partial class MainWindow
{
    private const double SidebarRowGlideMilliseconds = 160;

    private void RunSidebarRowMotion(Action change)
    {
        if (!UiTiming.AnimationsEnabled)
        {
            change();
            ResetSidebarRowMotion();
            return;
        }

        var before = CaptureSidebarRowPositions();
        change();
        AnimateSidebarRowPositions(before);
    }

    private Dictionary<string, double> CaptureSidebarRowPositions()
    {
        var positions = new Dictionary<string, double>(StringComparer.Ordinal);
        var list = SidebarSessionList;
        for (var index = 0; index < Sidebar.Rows.Count; index++)
        {
            if (list.ContainerFromIndex(index) is not ListViewItem { XamlRoot: not null } container) continue;
            var y = container.TransformToVisual(list).TransformPoint(new Point(0, 0)).Y;
            positions[SessionSidebarViewModel.RowKey(Sidebar.Rows[index])] = y;
        }
        return positions;
    }

    private void AnimateSidebarRowPositions(IReadOnlyDictionary<string, double> before)
    {
        var list = SidebarSessionList;
        list.UpdateLayout();
        for (var index = 0; index < Sidebar.Rows.Count; index++)
        {
            if (list.ContainerFromIndex(index) is not ListViewItem { XamlRoot: not null } container) continue;
            var key = SessionSidebarViewModel.RowKey(Sidebar.Rows[index]);
            var hadPosition = before.TryGetValue(key, out var previousY);
            // Stop a glide from an earlier toggle before measuring the new slot:
            // recycled containers may still carry another row's offset.
            UiMotion.StopTranslation(container);
            if (!hadPosition) continue;
            var layoutY = container.TransformToVisual(list).TransformPoint(new Point(0, 0)).Y;
            var offset = previousY - layoutY;
            if (Math.Abs(offset) < 0.5) continue;
            UiMotion.GlideVertically(container, offset, SidebarRowGlideMilliseconds);
        }
    }

    private void ResetSidebarRowMotion()
    {
        var list = SidebarSessionList;
        for (var index = 0; index < Sidebar.Rows.Count; index++)
        {
            if (list.ContainerFromIndex(index) is ListViewItem { XamlRoot: not null } container)
            {
                UiMotion.StopTranslation(container);
            }
        }
    }
}

