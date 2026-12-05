using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using RuApp.Services;

namespace RuApp.Views;

/// <summary>The sent time and Copy button that fade in under a user's bubble.</summary>
public sealed partial class ChatView
{
    private const string CopyGlyph = "\uE8C8";
    private const string CopiedGlyph = "\uE73E";
    private static readonly TimeSpan CopiedFeedback = TimeSpan.FromMilliseconds(1500);

    private void OnUserMessagePointerEntered(object sender, PointerRoutedEventArgs e) => ShowUserMessageActions(sender, true);

    private void OnUserMessagePointerExited(object sender, PointerRoutedEventArgs e) => ShowUserMessageActions(sender, false);

    // Keyboard focus reveals the row too, or Tab would land on an invisible button.
    private void OnUserMessageCopyGotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is Button { FocusState: FocusState.Keyboard, Parent: FrameworkElement actions })
        {
            UiMotion.FadeOpacity(actions, 1);
        }
    }

    private void OnUserMessageCopyLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Parent: FrameworkElement actions })
        {
            UiMotion.FadeOpacity(actions, 0);
        }
    }

    private static void ShowUserMessageActions(object message, bool show)
    {
        if (message is FrameworkElement element && element.FindName("UserMessageActions") is FrameworkElement actions)
        {
            UiMotion.FadeOpacity(actions, show ? 1 : 0);
        }
    }

    private async void OnCopyUserMessageClick(object sender, RoutedEventArgs e)
    {
        if (!TryCopyMessage(sender) || sender is not Button { Content: FontIcon icon }) return;
        icon.Glyph = CopiedGlyph;
        await Task.Delay(CopiedFeedback);
        icon.Glyph = CopyGlyph;
    }
}
