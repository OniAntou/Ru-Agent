using System;
using System.Linq;
using Microsoft.UI.Xaml.Controls;
using RuApp.Services;

namespace RuApp;

public sealed partial class MainWindow
{
    private void OnSessionMenuOpening(object sender, object e)
    {
        if (sender is not MenuFlyout menu) return;
        SetSessionMenuOpen(menu, true);
        // Starting a new chat with a reference only makes sense when the source already
        // has a completed exchange to snapshot; the Host would otherwise hand over no turns.
        foreach (var item in menu.Items.OfType<MenuFlyoutItem>().Where(item => item.Text == "Reference in new chat"))
        {
            var source = item.Tag is string id
                ? Sidebar.Sessions.FirstOrDefault(session => string.Equals(session.Id, id, StringComparison.OrdinalIgnoreCase))
                : null;
            item.IsEnabled = SessionReferenceComposer.CanReference(source);
        }
    }
}
