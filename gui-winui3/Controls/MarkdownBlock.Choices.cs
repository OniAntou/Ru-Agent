using Microsoft.UI.Input;
using RuApp.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;

namespace RuApp.Controls
{
    /// <summary>The user clicked a suggested reply; <see cref="Label"/> is exactly what the button showed.</summary>
    public sealed class ReplyChoiceEventArgs(string label) : EventArgs
    {
        public string Label { get; } = label;
    }

    public sealed partial class MarkdownBlock
    {
        private sealed record ReplyWidgets(Action<string> Choose, Func<bool> ChoicesOpen);

        /// <summary>
        /// The whole row of suggested replies. It sits inside a text block, which would show the
        /// text cursor over the buttons and beside them; a transparent surface with the arrow
        /// covers both.
        /// </summary>
        private sealed partial class ReplyChoicesRow : Grid
        {
            public ReplyChoicesRow(UIElement buttons)
            {
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
                ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Arrow);
                Children.Add(new ContentControl
                {
                    Content = buttons,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    IsTabStop = false,
                });
            }
        }

        private sealed partial class BlockRenderer
        {
            /// <summary>
            /// Suggested replies as plain buttons under a caption that says what they are,
            /// so model text never passes for one of Ru's approval cards.
            /// </summary>
            private Paragraph ChoiceButtons(IReadOnlyList<string> choices, ReplyWidgets widgets)
            {
                // Answered or superseded: nothing to show. The block still needs a paragraph,
                // so it is an empty one that takes no visible room.
                if (!widgets.ChoicesOpen())
                {
                    return new Paragraph
                    {
                        Margin = new Thickness(0),
                        LineHeight = 1,
                        LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                    };
                }

                var list = new StackPanel { Spacing = 6 };
                list.Children.Add(new TextBlock
                {
                    Text = "Suggested replies",
                    FontSize = AppearanceResources.ScaleFont(11),
                    Foreground = MutedOrDefault(),
                });
                foreach (var choice in choices)
                {
                    var button = new Button
                    {
                        Content = new TextBlock { Text = choice, TextWrapping = TextWrapping.Wrap },
                        HorizontalAlignment = HorizontalAlignment.Left,
                        Style = (Style?)Application.Current?.Resources["RuSecondaryButtonStyle"],
                        Padding = new Thickness(14, 7, 14, 7),
                        FontSize = bodySize,
                    };
                    button.SetValue(AutomationProperties.NameProperty, choice);
                    button.SetValue(AutomationProperties.AutomationIdProperty, "ReplyChoiceButton");
                    button.Click += (_, _) => widgets.Choose(choice);
                    list.Children.Add(button);
                }

                var host = new ReplyChoicesRow(list);
                fitBlock(host, 0);
                var paragraph = new Paragraph { Margin = new Thickness(0, 2, 0, 12) };
                paragraph.Inlines.Add(new InlineUIContainer { Child = host });
                return paragraph;
            }
        }
    }
}
