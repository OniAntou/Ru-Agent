using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using RuApp.Services;

namespace RuApp.Views;

/// <summary>The sent time, Copy and Rewind buttons that fade in under a user's bubble.</summary>
public sealed partial class ChatView
{
    private const string CopyGlyph = "\uE8C8";
    private const string CopiedGlyph = "\uE73E";
    private static readonly TimeSpan CopiedFeedback = TimeSpan.FromMilliseconds(1500);

    private void OnUserMessagePointerEntered(object sender, PointerRoutedEventArgs e) => ShowUserMessageActions(sender, true);

    private void OnUserMessagePointerExited(object sender, PointerRoutedEventArgs e) => ShowUserMessageActions(sender, false);

    // Keyboard focus reveals the row too, or Tab would land on an invisible button.
    private void OnUserMessageActionGotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is Button { FocusState: FocusState.Keyboard, Parent: FrameworkElement actions })
        {
            UiMotion.FadeOpacity(actions, 1);
        }
    }

    private void OnUserMessageActionLostFocus(object sender, RoutedEventArgs e)
    {
        // Tabbing from Copy to Rewind stays inside the row, so it stays shown.
        if (sender is Button { Parent: FrameworkElement actions, XamlRoot: { } root }
            && !IsWithin(FocusManager.GetFocusedElement(root) as DependencyObject, actions))
        {
            UiMotion.FadeOpacity(actions, 0);
        }
    }

    private static bool IsWithin(DependencyObject? element, DependencyObject container)
    {
        for (var current = element; current is not null; current = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(current))
        {
            if (ReferenceEquals(current, container)) return true;
        }

        return false;
    }

    private void OnAssistantMessagePointerEntered(object sender, PointerRoutedEventArgs e) => ShowAssistantMessageSpeed(sender, true);

    private void OnAssistantMessagePointerExited(object sender, PointerRoutedEventArgs e) => ShowAssistantMessageSpeed(sender, false);

    private static void ShowAssistantMessageSpeed(object message, bool show)
    {
        if (message is FrameworkElement element && element.FindName("AssistantMessageSpeed") is FrameworkElement speed)
        {
            UiMotion.FadeOpacity(speed, show ? 1 : 0);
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
