using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RuApp.Services;

namespace RuApp.Views;

/// <summary>
/// The composer's outline: none at rest, a thin line while the text box has focus, so
/// the input reads as the active place without a loud ring.
/// </summary>
public sealed partial class ChatView
{
    private void OnComposerFocusChanged(object sender, RoutedEventArgs e)
    {
        Microsoft.UI.Xaml.Media.Brush outline = ChatInputTextBox.FocusState == FocusState.Unfocused
            ? new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent)
            : (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["RuLineBrush"];
        UiMotion.FadeBrush(InputBorder, Border.BorderBrushProperty, outline);
    }
}