using Markdig.Extensions.Mathematics;
using Markdig.Syntax;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using RuApp.Services;

namespace RuApp.Controls
{
    public sealed partial class MarkdownBlock
    {
        private static Button HeaderButton(object content, string name)
        {
            var button = new Button
            {
                Content = content,
                Style = (Style?)Application.Current?.Resources["RuToolbarButtonStyle"],
                Padding = new Thickness(6, 4, 6, 4),
            };
            ToolTipService.SetToolTip(button, name);
            button.SetValue(AutomationProperties.NameProperty, name);
            return button;
        }

        private static TextBlock MonoGlyph(string glyph) => new()
        {
            Text = glyph,
            FontFamily = MonoFont,
            FontSize = AppearanceResources.ScaleFont(12),
            LineHeight = 14,
            VerticalAlignment = VerticalAlignment.Center,
        };

        /// <summary>An on toggle reads in the accent color; its name says what a click does.</summary>
        private static void SetToggle(Button button, bool on, string name)
        {
            ToolTipService.SetToolTip(button, name);
            button.SetValue(AutomationProperties.NameProperty, name);
            button.SetValue(AutomationProperties.ItemStatusProperty, on ? "On" : "Off");
            if (button.Content is TextBlock glyph)
            {
                if (on) glyph.Foreground = ThemeBrush("RuAccentBrush", 122, 162, 247);
                else glyph.ClearValue(TextBlock.ForegroundProperty);
            }
        }

        private static void OnCopyCodeClick(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: string text } && text.Length > 0)
            {
                try
                {
                    var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
                    package.SetText(text);
                    Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
                    ConfirmCopy((Button)sender);
                }
                catch (Exception error)
                {
                    GuiDiagnosticWriter.AppendTraceLine($"[MarkdownBlock] Copy failed: {error.Message}");
                }
            }
        }

        /// <summary>
        /// Draws a block's copy button only while the pointer is over the block or the
        /// keyboard is on the button. It stays in the tab order and the automation tree.
        /// A toggle that is on stays drawn (<paramref name="keepWhen"/>), so the card
        /// still shows which view it is in.
        /// </summary>
        private static void RevealOnHover(FrameworkElement block, Button button, Func<bool>? keepWhen = null)
        {
            button.Opacity = 0;
            bool pointerOver = false;
            void Show(bool visible) => UiMotion.FadeOpacity(button, visible || keepWhen?.Invoke() == true ? 1 : 0);
            button.Click += (_, _) => Show(pointerOver || button.FocusState == FocusState.Keyboard);
            block.PointerEntered += (_, _) => { pointerOver = true; Show(true); };
            block.PointerExited += (_, _) => { pointerOver = false; Show(button.FocusState == FocusState.Keyboard); };
            block.PointerCanceled += (_, _) => { pointerOver = false; Show(false); };
            button.GotFocus += (_, _) => Show(pointerOver || button.FocusState == FocusState.Keyboard);
            button.LostFocus += (_, _) => Show(pointerOver);
        }

        /// <summary>
        /// The copy glyph turns into a check for a moment, so a copy that worked says so
        /// where the pointer already is. A second click during that moment still copies.
        /// </summary>
        private static async void ConfirmCopy(Button button)
        {
            if (button.Content is not FontIcon icon || icon.Glyph == CopiedGlyph) return;
            string original = icon.Glyph;
            var originalBrush = icon.Foreground;
            icon.Glyph = CopiedGlyph;
            icon.Foreground = ThemeBrush("RuSuccessBrush", 52, 211, 153);
            UiMotion.Enter(icon);
            try
            {
                await System.Threading.Tasks.Task.Delay(CopiedHoldMilliseconds);
            }
            finally
            {
                if (button.IsLoaded)
                {
                    icon.Glyph = original;
                    icon.Foreground = originalBrush;
                }
            }
        }

        private const string CopiedGlyph = "\uE73E";
        private const int CopiedHoldMilliseconds = 1200;

        private static SolidColorBrush ThemeBrush(string key, byte r, byte g, byte b) =>
            Application.Current?.Resources.TryGetValue(key, out object? value) == true && value is SolidColorBrush brush
                ? brush
                : new SolidColorBrush(Windows.UI.Color.FromArgb(255, r, g, b));

        private sealed partial class BlockRenderer
        {
            private enum CodeBlockPresentation
            {
                CodeCard,
                Picture,
                Choices,
            }

            private readonly record struct CodeBlockPlan(
                CodeBlockPresentation Presentation,
                string Source,
                string Language,
                string Label,
                SandboxRenderKind RenderKind,
                bool Complete);

            private static string CardLanguage(string? language) =>
                string.IsNullOrWhiteSpace(language) ? "code" : language;

            private static bool CanDrawPicture(MarkdownPictureContext? pictures, SandboxRenderKind kind, string source) =>
                pictures is { Settled: true } && SandboxRenderPolicy.Accepts(kind, source.Trim());

            private static CodeBlockPlan PlanCode(CodeBlock code, MarkdownPictureContext? pictures, bool allowReplyWidgets)
            {
                string language = code is FencedCodeBlock fenced ? fenced.Info?.Trim() ?? string.Empty : string.Empty;
                // An unclosed fence is still streaming (or was never finished); it never folds.
                bool complete = code is not FencedCodeBlock open || open.ClosingFencedCharCount > 0;
                string source = code.Lines.ToString();
                if (complete && MarkdownPictures.IsMermaid(language) && CanDrawPicture(pictures, SandboxRenderKind.Mermaid, source))
                {
                    return new(CodeBlockPresentation.Picture, source, language, "mermaid", SandboxRenderKind.Mermaid, complete);
                }

                if (complete && allowReplyWidgets)
                {
                    if (MarkdownPictures.IsSvg(language) && CanDrawPicture(pictures, SandboxRenderKind.Svg, source))
                    {
                        return new(CodeBlockPresentation.Picture, source, language, "svg", SandboxRenderKind.Svg, complete);
                    }
                    // Only a block of the reply itself: choices quoted or listed are content.
                    if (pictures is { Settled: true } && code.Parent is MarkdownDocument && ReplyChoices.IsChoices(language)
                        && ReplyChoices.Parse(source) is { Count: > 0 })
                    {
                        return new(CodeBlockPresentation.Choices, source, language, string.Empty, default, complete);
                    }
                }

                return new(CodeBlockPresentation.CodeCard, source, language, string.Empty, default, complete);
            }

            private static CodeBlockPlan PlanMath(MathBlock math, MarkdownPictureContext? pictures)
            {
                string source = math.Lines.ToString();
                bool complete = math.ClosingFencedCharCount > 0;
                return complete && CanDrawPicture(pictures, SandboxRenderKind.Math, source)
                    ? new(CodeBlockPresentation.Picture, source, "math", "math", SandboxRenderKind.Math, complete)
                    : new(CodeBlockPresentation.CodeCard, source, "math", string.Empty, default, Complete: false);
            }

            private static CodeBlockPlan? PlanBlock(Markdig.Syntax.Block block, MarkdownPictureContext? pictures, bool allowReplyWidgets) => block switch
            {
                // MathBlock derives from CodeBlock; its own card decision must come first.
                MathBlock math => PlanMath(math, pictures),
                CodeBlock code => PlanCode(code, pictures, allowReplyWidgets),
                _ => null,
            };

            /// <summary>
            /// Whether a changed root block at the same position still renders as the same
            /// kind of code card, so the view can update that card in place.
            /// </summary>
            public static bool TryGetReusableCodeCard(Markdig.Syntax.Block block, MarkdownPictureContext? pictures, bool allowReplyWidgets,
                string language, out string source, out bool complete)
            {
                source = string.Empty;
                complete = false;
                if (PlanBlock(block, pictures, allowReplyWidgets) is not { Presentation: CodeBlockPresentation.CodeCard } plan
                    || !string.Equals(CardLanguage(plan.Language), language, StringComparison.Ordinal))
                {
                    return false;
                }

                source = plan.Source;
                complete = plan.Complete;
                return true;
            }

            public CodeCardState? BuiltCodeCard { get; private set; }

            private Paragraph Code(CodeBlock code, int indent)
            {
                var plan = PlanCode(code, pictures, widgets is not null);
                if (plan.Presentation == CodeBlockPresentation.Picture)
                {
                    return PictureCard(plan.Source, plan.RenderKind, plan.Label, indent);
                }
                if (plan.Presentation == CodeBlockPresentation.Choices
                    && ReplyChoices.Parse(plan.Source) is { Count: > 0 } choices)
                {
                    return ChoiceButtons(choices, widgets!);
                }

                return CodeCard(plan.Source, plan.Language, indent, plan.Complete);
            }

            /// <summary>
            /// Renders raw source in the code card. Math blocks use this too:
            /// RichTextBlock has no math layout, and a labeled source card is
            /// clearer than dropping the block into ordinary prose. A long finished
            /// block folds to its first lines; wrap and line numbers are per-card
            /// toggles in the header. Copy always takes the whole source.
            /// </summary>
            private Paragraph CodeCard(string source, string? language, int indent, bool complete)
            {
                var card = CodeCardElement(source, language, complete);
                fitBlock(card, indent * 20);
                var paragraph = new Paragraph { Margin = new Thickness(indent * 20, 4, 0, 14) };
                paragraph.Inlines.Add(new InlineUIContainer { Child = card });
                return paragraph;
            }

            private Border CodeCardElement(string source, string? language, bool complete)
            {
                var state = new CodeCardState(source, CardLanguage(language), complete, MutedOrDefault(), OnCopyCodeClick);
                BuiltCodeCard = state;
                return state.Root;
            }
        }

        /// <summary>
        /// One code card control. Reused when the same block position keeps rendering
        /// as a code card in the same language; <see cref="Update"/> replaces only the
        /// changed tail of the body's inlines so wrap, line numbers, horizontal scroll
        /// and a text selection survive streaming text.
        /// </summary>
        private sealed class CodeCardState
        {
            private readonly TextBlock _body;
            private readonly TextBlock _gutter;
            private readonly ScrollViewer _scroller;
            private readonly HyperlinkButton _fold;
            private readonly Button _wrapToggle;
            private readonly Button _numberToggle;
            private readonly Button _copy;
            private readonly Brush _muted;
            private IReadOnlyList<IReadOnlyList<CodeHighlighter.Span>> _lines = [];
            private IReadOnlyList<CodeCardToken> _tokens = [];
            private int _lineCount;
            private int _shown;
            private bool _folds;
            private bool _expanded;
            private bool _wrap;
            private bool _numbers;

            public Border Root { get; }
            public string Language { get; }

            public CodeCardState(string source, string language, bool complete, Brush muted, RoutedEventHandler copyClick)
            {
                Language = language;
                _muted = muted;
                var label = new TextBlock
                {
                    Text = language,
                    FontFamily = MonoFont,
                    FontSize = AppearanceResources.ScaleFont(11),
                    Foreground = muted,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                _copy = HeaderButton(new FontIcon { Glyph = "\uE8C8", FontSize = AppearanceResources.ScaleFont(12) }, "Copy code");
                _copy.Click += copyClick;
                _wrapToggle = HeaderButton(MonoGlyph("\u21B5"), "Wrap lines");
                _numberToggle = HeaderButton(MonoGlyph("#"), "Show line numbers");

                var header = new Grid { Margin = new Thickness(12, 8, 12, 0) };
                header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
                tools.Children.Add(_numberToggle);
                tools.Children.Add(_wrapToggle);
                tools.Children.Add(_copy);
                header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Grid.SetColumn(label, 0);
                Grid.SetColumn(tools, 1);
                header.Children.Add(label);
                header.Children.Add(tools);

                double lineHeight = Math.Round(MonoFontSize * 1.6);
                _body = new TextBlock
                {
                    FontFamily = MonoFont,
                    FontSize = MonoFontSize,
                    TextWrapping = TextWrapping.NoWrap,
                    IsTextSelectionEnabled = true,
                    LineHeight = lineHeight,
                    LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                    Padding = new Thickness(16, 10, 16, 16),
                };
                // The gutter sits outside the horizontal scroller and outside the
                // selectable text, so numbers never scroll away or enter a copy.
                _gutter = new TextBlock
                {
                    FontFamily = MonoFont,
                    FontSize = MonoFontSize,
                    LineHeight = lineHeight,
                    LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                    TextAlignment = TextAlignment.Right,
                    Foreground = muted,
                    Opacity = 0.7,
                    Padding = new Thickness(16, 10, 0, 16),
                    Visibility = Visibility.Collapsed,
                };
                _gutter.SetValue(AutomationProperties.AccessibilityViewProperty,
                    Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
                _scroller = new ScrollViewer
                {
                    Content = _body,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollMode = ScrollMode.Enabled,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    VerticalScrollMode = ScrollMode.Disabled,
                };
                var code = new Grid();
                code.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                code.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                Grid.SetColumn(_scroller, 1);
                code.Children.Add(_gutter);
                code.Children.Add(_scroller);

                _fold = new HyperlinkButton
                {
                    FontSize = AppearanceResources.ScaleFont(12),
                    Style = (Style)Application.Current.Resources["RuLinkStyle"],
                    Padding = new Thickness(16, 2, 16, 10),
                    Visibility = Visibility.Collapsed,
                };
                _fold.Click += (_, _) =>
                {
                    _expanded = !_expanded;
                    SyncShown();
                    ApplyState();
                };
                _wrapToggle.Click += (_, _) =>
                {
                    _wrap = !_wrap;
                    ApplyState();
                };
                _numberToggle.Click += (_, _) =>
                {
                    _numbers = !_numbers;
                    ApplyState();
                };

                var frame = new StackPanel();
                frame.Children.Add(header);
                frame.Children.Add(code);
                frame.Children.Add(_fold);
                var outer = new Border
                {
                    Background = (Brush?)Application.Current?.Resources["RuBackdropSurfaceBrush"],
                    BorderBrush = ThemeBrush("RuHairlineBrush", 203, 213, 225),
                    BorderThickness = new Thickness(1),
                    CornerRadius = Services.UiCornerRadius.Inset,
                    Child = frame,
                };
                Root = outer;
                RevealOnHover(outer, _copy);
                RevealOnHover(outer, _wrapToggle, keepWhen: () => _wrap);
                RevealOnHover(outer, _numberToggle, keepWhen: () => _numbers && !_wrap);
                Update(source, complete);
            }

            private string? _lastText;
            private bool _lastComplete;
            private int _lastShown = -1;
            private bool _lastWrap;
            private bool _lastNumbers;
            private bool _lastFolds;
            private bool _lastExpanded;
            private int _lastLineCount = -1;
            private bool _stateApplied;

            public void Update(string source, bool complete)
            {
                string text = source.TrimEnd('\r', '\n');
                if (_stateApplied && _lastComplete == complete && string.Equals(_lastText, text, StringComparison.Ordinal))
                {
                    return;
                }

                bool textChanged = !string.Equals(_lastText, text, StringComparison.Ordinal);
                _lastText = text;
                _lastComplete = complete;
                if (textChanged)
                {
                    _copy.Tag = text;
                    _lines = CodeHighlighter.HighlightLines(text, Language);
                    _lineCount = _lines.Count;
                }

                _folds = CodeCardLayout.Folds(_lineCount, complete);
                if (!_folds) _expanded = false;
                SyncShown();
                ApplyState();
            }

            private void SyncShown()
            {
                int shown = _folds && !_expanded ? CodeCardLayout.FoldedLines : _lineCount;
                _shown = Math.Min(shown, _lineCount);
                var next = CodeCardContent.Tokens(_lines, _shown);
                int keep = CodeCardContent.RetainedTokenPrefix(_tokens, next);
                while (_body.Inlines.Count > keep)
                    _body.Inlines.RemoveAt(_body.Inlines.Count - 1);
                for (int index = keep; index < next.Count; index++)
                {
                    var token = next[index];
                    if (token.IsBreak) _body.Inlines.Add(new LineBreak());
                    else _body.Inlines.Add(CodeTheme.Run(token.Span!));
                }
                _tokens = next;
            }

            private void ApplyState()
            {
                if (_stateApplied
                    && _lastShown == _shown
                    && _lastWrap == _wrap
                    && _lastNumbers == _numbers
                    && _lastFolds == _folds
                    && _lastExpanded == _expanded
                    && _lastLineCount == _lineCount)
                {
                    return;
                }

                _stateApplied = true;
                _lastShown = _shown;
                _lastWrap = _wrap;
                _lastNumbers = _numbers;
                _lastFolds = _folds;
                _lastExpanded = _expanded;
                _lastLineCount = _lineCount;

                bool showNumbers = CodeCardLayout.ShowsLineNumbers(_numbers, _wrap);
                _gutter.Text = showNumbers ? CodeCardLayout.Gutter(_shown) : string.Empty;
                _gutter.Visibility = showNumbers ? Visibility.Visible : Visibility.Collapsed;
                _body.Padding = new Thickness(showNumbers ? 12 : 16, 10, 16, _folds && !_expanded ? 4 : 16);
                _body.TextWrapping = _wrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
                _scroller.HorizontalScrollMode = _wrap ? ScrollMode.Disabled : ScrollMode.Enabled;
                _scroller.HorizontalScrollBarVisibility = _wrap ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
                _fold.Visibility = _folds ? Visibility.Visible : Visibility.Collapsed;
                _fold.Content = CodeCardLayout.FoldLabel(_lineCount, _expanded);
                SetToggle(_wrapToggle, _wrap, _wrap ? "Don't wrap lines" : "Wrap lines");
                SetToggle(_numberToggle, showNumbers, _wrap
                    ? "Line numbers show while lines don't wrap"
                    : _numbers ? "Hide line numbers" : "Show line numbers");
                _numberToggle.IsEnabled = !_wrap;
            }
        }
    }
}
