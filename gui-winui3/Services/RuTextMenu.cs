using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace RuApp.Services;

/// <summary>
/// Gives a text input Ru's own menu in place of the system command bar flyout. The
/// editing keys stay the control's own; the menu only shows them.
/// </summary>
public static class RuTextMenu
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(RuTextMenu), new PropertyMetadata(false, OnEnabledChanged));

    public static bool GetEnabled(DependencyObject element) => (bool)element.GetValue(EnabledProperty);

    public static void SetEnabled(DependencyObject element, bool value) => element.SetValue(EnabledProperty, value);

    private static void OnEnabledChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        if (args.NewValue is not true) return;
        if (sender is TextBox text)
        {
            text.SelectionFlyout = null;
            text.ContextFlyout = ForTextBox(text);
        }
        else if (sender is PasswordBox password)
        {
            password.SelectionFlyout = null;
            password.ContextFlyout = ForPasswordBox(password);
        }
    }

    private static MenuFlyout ForTextBox(TextBox box)
    {
        var menu = new MenuFlyout { AreOpenCloseAnimationsEnabled = false };
        var undo = Item(menu, "Undo", VirtualKey.Z, box.Undo);
        var redo = Item(menu, "Redo", VirtualKey.Y, box.Redo);
        menu.Items.Add(new MenuFlyoutSeparator());
        var cut = Item(menu, "Cut", VirtualKey.X, box.CutSelectionToClipboard);
        var copy = Item(menu, "Copy", VirtualKey.C, box.CopySelectionToClipboard);
        var paste = Item(menu, "Paste", VirtualKey.V, box.PasteFromClipboard);
        menu.Items.Add(new MenuFlyoutSeparator());
        Item(menu, "Select all", VirtualKey.A, box.SelectAll);
        menu.Opening += (_, _) =>
        {
            undo.IsEnabled = !box.IsReadOnly && box.CanUndo;
            redo.IsEnabled = !box.IsReadOnly && box.CanRedo;
            cut.IsEnabled = !box.IsReadOnly && box.SelectionLength > 0;
            copy.IsEnabled = box.SelectionLength > 0;
            paste.IsEnabled = !box.IsReadOnly && box.CanPasteClipboardContent;
        };
        return menu;
    }

    private static MenuFlyout ForPasswordBox(PasswordBox box)
    {
        var menu = new MenuFlyout { AreOpenCloseAnimationsEnabled = false };
        var paste = Item(menu, "Paste", VirtualKey.V, box.PasteFromClipboard);
        Item(menu, "Select all", VirtualKey.A, box.SelectAll);
        menu.Opening += (_, _) => paste.IsEnabled = box.CanPasteClipboardContent;
        return menu;
    }

    private static MenuFlyoutItem Item(MenuFlyout menu, string text, VirtualKey key, Action invoke)
    {
        // Text only, like every Ru menu; the accelerator is not registered, because the
        // input already handles the key itself.
        var item = new MenuFlyoutItem { Text = text, KeyboardAcceleratorTextOverride = "Ctrl+" + key };
        item.Click += (_, _) => invoke();
        menu.Items.Add(item);
        return item;
    }
}
