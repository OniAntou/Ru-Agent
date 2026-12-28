using System.Text;
using Markdig.Extensions.TaskLists;
using Markdig.Extensions.Footnotes;
using Markdig.Extensions.Mathematics;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using RuApp.Services;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.UI.Text;

namespace RuApp.Controls
{
    public sealed partial class MarkdownBlock : UserControl
    {
        private static double MonoFontSize => AppearanceResources.ScaleFont(13);

        /// <summary>Mono glyphs read larger than the prose around them, so inline code steps down.</summary>
        private static double InlineCodeSize(double textSize) => Math.Max(11, textSize - 1.5);

        private static readonly FontFamily UiFont = new FontFamily("ms-appx:///Assets/Fonts/Inter-Variable.ttf#Inter, Segoe UI Variable, Segoe UI, Segoe UI Emoji");
        private static readonly FontFamily DisplayFont = new FontFamily("ms-appx:///Assets/Fonts/Inter-Variable.ttf#Inter, Segoe UI Variable, Segoe UI, Segoe UI Emoji");
        // Draws both task boxes as plain text glyphs of one size; the UI font's fallback
        // paints the ticked one as a coloured emoji.
        private static readonly FontFamily SymbolFont = new FontFamily("Segoe UI Symbol");
        private static readonly FontFamily MonoFont = new FontFamily("Cascadia Code, Consolas");
        private readonly RichTextBlock _richTextBlock;
        private readonly Canvas _quoteBars = new() { IsHitTestVisible = false };
        private readonly Grid _surface = new();
        private readonly List<(FrameworkElement Element, double Inset)> _embeddedBlocks = [];
        private readonly MarkdownRenderGate _renderGate = new();

        public static readonly DependencyProperty MarkdownTextProperty =
            DependencyProperty.Register(
                nameof(MarkdownText),
                typeof(string),
                typeof(MarkdownBlock),
                new PropertyMetadata(string.Empty, OnMarkdownTextChanged));

        public string MarkdownText
        {
            get => (string)GetValue(MarkdownTextProperty);
            set => SetValue(MarkdownTextProperty, value);
        }

        /// <summary>
        /// Set only on the user's sent bubble: renders <c>ru-session:id</c> links as styled
        /// references that open the source chat. Model output never enables this.
        /// </summary>
        public static readonly DependencyProperty AllowSessionReferenceLinksProperty =
            DependencyProperty.Register(
                nameof(AllowSessionReferenceLinks),
                typeof(bool),
                typeof(MarkdownBlock),
                new PropertyMetadata(false, (d, _) =>
                {
                    var block = (MarkdownBlock)d;
                    block._lastRenderedText = null;
                    block.RenderMarkdown();
                }));

        public bool AllowSessionReferenceLinks
        {
            get => (bool)GetValue(AllowSessionReferenceLinksProperty);
            set => SetValue(AllowSessionReferenceLinksProperty, value);
        }

        /// <summary>The user clicked a styled session reference in their own bubble.</summary>
        public event Action<string>? SessionReferenceOpened;

        internal static string SessionReferenceLinkLabel(LinkInline link) => BlockRenderer.SessionReferenceLinkLabel(link);

        public static readonly DependencyProperty IsStreamingProperty =
            DependencyProperty.Register(
                nameof(IsStreaming),
                typeof(bool),
                typeof(MarkdownBlock),
                new PropertyMetadata(false, OnIsStreamingChanged));

        private static void OnIsStreamingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (e.NewValue is false && e.OldValue is true) ((MarkdownBlock)d).SettleStreamingTail();
        }

        /// <summary>
        /// True while this block is the live surface of a streaming reply. The
        /// source always parses as Markdown — the streaming caller throttles how
        /// often it hands over the growing text — and this flag only decides
        /// whether the first text plays the arrival fade, so a transcript reopened
        /// from history never animates.
        /// </summary>
        public bool IsStreaming
        {
            get => (bool)GetValue(IsStreamingProperty);
            set => SetValue(IsStreamingProperty, value);
        }

        /// <summary>
        /// Set only on the assistant's reply text: draws <c>svg</c> fences and offers
        /// <c>choices</c> fences as buttons (ADR 0065). Elsewhere both stay source.
        /// </summary>
        public bool AllowReplyWidgets { get; set; }

        public static readonly DependencyProperty ChoicesOpenProperty =
            DependencyProperty.Register(
                nameof(ChoicesOpen),
                typeof(bool),
                typeof(MarkdownBlock),
                new PropertyMetadata(true, (d, _) => ((MarkdownBlock)d).ApplyChoicesOpen()));

        public bool ChoicesOpen
        {
            get => (bool)GetValue(ChoicesOpenProperty);
            set => SetValue(ChoicesOpenProperty, value);
        }

        /// <summary>The user clicked a suggested reply.</summary>
        public event EventHandler<ReplyChoiceEventArgs>? ChoiceSelected;

        /// <summary>
        /// Suggested replies show only while they can be used: once one is chosen or the user
        /// writes anything else, the row leaves the reply rather than staying greyed out. The
        /// blocks from the first choice block on are built again; everything above is kept.
        /// </summary>
        private void ApplyChoicesOpen()
        {
            int first = _renderedBlocks.FindIndex(row => row.IsChoices);
            if (first < 0 || _lastRenderedText is null) return;
            _renderedBlocks.RemoveRange(first, _renderedBlocks.Count - first);
            _lastRenderedText = null;
            RenderMarkdown();
        }

        public FontWeight FontWeightProperties => FontWeights.Normal;

        public MarkdownBlock()
        {
            _richTextBlock = new RichTextBlock
            {
                IsTextSelectionEnabled = true,
                TextWrapping = TextWrapping.Wrap,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Top,
                FontFamily = UiFont
            };
            RegisterPropertyChangedCallback(Control.ForegroundProperty, (_, _) =>
            {
                _richTextBlock.Foreground = Foreground;
            });
            RegisterPropertyChangedCallback(Control.FontSizeProperty, (_, _) => RenderMarkdown());
            RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) =>
            {
                if (_renderGate.Resume(Visibility == Visibility.Visible))
                {
                    // A collapsed reply accepted text without rendering it. Catch up
                    // from the current text now; the arrival lift already belonged to
                    // the hidden first render, so a reveal must not replay it.
                    RenderMarkdown(suppressArrival: true);
                    QueueQuoteBars();
                }
            });
            _surface.Children.Add(_quoteBars);
            _surface.Children.Add(_richTextBlock);
            Content = _surface;
            _richTextBlock.SizeChanged += (_, _) =>
            {
                ResizeEmbeddedBlocks();
                QueueQuoteBars();
            };
            ActualThemeChanged += (_, _) =>
            {
                RedrawForTheme();
                QueueQuoteBars();
            };
        }

        // InlineUIContainer measures its child to content, even in a stretched
        // paragraph. Supply the reading-column width and update it on resize
        // without reparsing Markdown or interrupting text selection.
        private void FitEmbeddedBlock(FrameworkElement element, double inset,
            List<(FrameworkElement Element, double Inset)> embedded)
        {
            embedded.Add((element, inset));
            if (_richTextBlock.ActualWidth > 0)
                element.Width = Math.Max(0, _richTextBlock.ActualWidth - inset);
        }

        private void ResizeEmbeddedBlocks()
        {
            foreach (var (element, inset) in _embeddedBlocks)
                element.Width = Math.Max(0, _richTextBlock.ActualWidth - inset);
        }

        private static void OnMarkdownTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            ((MarkdownBlock)d).RenderMarkdown();
        }

        private string? _lastRenderedText;
        private double _lastRenderedSize;

        /// <summary>
        /// One line-height rule for parsed and literal paragraphs alike, so the
        /// streaming-to-settled switch does not itself move the text.
        /// </summary>
        private static double LineHeightFor(double bodySize) => Math.Round(bodySize * 1.57);

        private void RenderMarkdown(bool suppressArrival = false)
        {
            if (!_renderGate.Request(Visibility == Visibility.Visible))
            {
                // Collapsed: the request is remembered and the catch-up runs on reveal.
                return;
            }

            string source = MarkdownRenderPlan.PrepareSource(MarkdownText ?? string.Empty);
            double bodySize = FontSize > 0 ? FontSize : 14;

            if (string.Equals(source, _lastRenderedText, StringComparison.Ordinal)
                && Math.Abs(bodySize - _lastRenderedSize) < 0.01)
            {
                return;
            }

            // The arrival fade belongs to the first text this block ever shows:
            // later streaming renders only grow the block and must stand still.
            bool wasEmpty = string.IsNullOrEmpty(_lastRenderedText);
            _richTextBlock.FontFamily = UiFont;
            _richTextBlock.FontSize = bodySize;
            UpdateRenderedBlocks(source, bodySize);
            _lastRenderedText = source;
            _lastRenderedSize = bodySize;

            if (wasEmpty && source.Length > 0 && IsStreaming && !suppressArrival)
            {
                PlayArrival();
            }
        }

        /// <summary>
        /// Lifts the block slightly when a streaming reply shows its first text.
        /// It stays at full opacity so the first token is readable on its first
        /// frame rather than waiting for a fade from invisible. Skipped when the
        /// reader has animations off, and when a transcript is reopened from
        /// history (<see cref="IsStreaming"/> stays false there), because settled
        /// content should not animate.
        /// </summary>
        private void PlayArrival()
        {
            if (!Services.UiTiming.AnimationsEnabled)
            {
                return;
            }

            try
            {
                var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(_surface);
                var compositor = visual.Compositor;
                var duration = TimeSpan.FromMilliseconds(Services.UiTiming.ReplyTextArrivalMilliseconds);

                var rise = compositor.CreateVector3KeyFrameAnimation();
                rise.InsertKeyFrame(0f, new System.Numerics.Vector3(0f, 4f, 0f));
                rise.InsertKeyFrame(1f, System.Numerics.Vector3.Zero);
                rise.Duration = duration;

                visual.Opacity = 1f;
                visual.StartAnimation("Offset", rise);
            }
            catch (Exception error)
            {
                Services.GuiDiagnosticWriter.AppendTraceLine($"[MarkdownBlock] Arrival animation failed: {error.Message}");
            }
        }

        /// <summary>
        /// One flat run of an emphasis span: plain text plus the styles the
        /// renderer applies. Pure so the emphasis contract is unit-testable
        /// without building XAML.
        /// </summary>
        internal sealed record EmphasisSegment(
            string Text,
            bool Bold,
            bool Italic,
            bool Mono,
            bool Strike,
            int? LinkGroup,
            string? LinkUrl,
            bool IsBreak);

        /// <summary>
        /// The decoded text of an HTML entity. Markdig keeps entities as their own
        /// inline node, so a renderer that does not map it silently drops the
        /// character (AT&amp;T used to render as ATT).
        /// </summary>
        internal static string EntityText(HtmlEntityInline entity) => entity.Transcoded.ToString();

        /// <summary>
        /// Only a line-break tag has a text equivalent worth rendering. Every
        /// other tag stays inert: the renderer never executes or injects HTML.
        /// </summary>
        internal static bool IsLineBreakHtmlTag(string? tag)
        {
            if (string.IsNullOrWhiteSpace(tag))
            {
                return false;
            }

            var normalized = tag.Replace(" ", string.Empty, StringComparison.Ordinal);
            return normalized.Equals("<br>", StringComparison.OrdinalIgnoreCase)
                || normalized.Equals("<br/>", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The literal TeX an inline math node carries, markers included.</summary>
        internal static string MathLiteral(MathInline math) => "$" + math.Content + "$";

        /// <summary>The reference marker a footnote link carried in the source.</summary>
        internal static string FootnoteMarker(FootnoteLink link) =>
            "[" + (link.Footnote?.Label ?? "^" + link.Index) + "]";

        /// <summary>
        /// What leads a list item. A task item's checkbox replaces the bullet and follows
        /// an ordered number.
        /// </summary>
        internal static string ListMarker(bool ordered, int number, bool? taskChecked)
        {
            string box = taskChecked switch { true => "\u2611  ", false => "\u2610  ", null => string.Empty };
            if (ordered) return $"{number}.  {box}";
            return box.Length > 0 ? box : "\u2022  ";
        }

        /// <summary>The source number of an ordered list; unordered lists use 1.</summary>
        internal static int OrderedListStart(ListBlock list) =>
            list.IsOrdered
            && int.TryParse(list.OrderedStart, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var start)
                ? start
                : 1;

        /// <summary>Maps a GFM table column alignment onto the text control's alignment.</summary>
        internal static Microsoft.UI.Xaml.TextAlignment TableColumnAlignment(TableColumnDefinition column) =>
            column.Alignment switch
            {
                TableColumnAlign.Center => Microsoft.UI.Xaml.TextAlignment.Center,
                TableColumnAlign.Right => Microsoft.UI.Xaml.TextAlignment.Right,
                _ => Microsoft.UI.Xaml.TextAlignment.Left,
            };

        /// <summary>
        /// Flattens an emphasis span (bold, italic, strikethrough) into runs.
        /// Every Markdig leaf inside emphasis maps to visible text: code keeps
        /// its content in mono, links keep label and target, breaks stay
        /// breaks, entities decode, and nested markers combine. A genuinely
        /// unknown leaf is skipped. Nothing here may stringify a node: Markdig
        /// does not override ToString on inlines, so rendering a child with
        /// ToString leaks a .NET type name such as
        /// Markdig.Syntax.Inlines.CodeInline onto the screen.
        /// </summary>
        internal static IReadOnlyList<EmphasisSegment> FlattenEmphasis(EmphasisInline emphasis)
        {
            ArgumentNullException.ThrowIfNull(emphasis);
            var segments = new List<EmphasisSegment>();
            int linkGroups = 0;

            void AddText(string text, bool bold, bool italic, bool mono, bool strike, int? linkGroup, string? linkUrl)
            {
                if (text.Length == 0)
                {
                    return;
                }

                segments.Add(new EmphasisSegment(text, bold, italic, mono, strike, linkGroup, linkUrl, IsBreak: false));
            }

            void AppendLink(LinkInline link, bool bold, bool italic, bool strike)
            {
                int start = segments.Count;
                foreach (var child in link)
                {
                    Append(child, bold, italic, strike, linkGroup: null, linkUrl: null);
                }

                int group = linkGroups++;
                string? url = link.Url;
                if (segments.Count == start)
                {
                    string label = link.Label ?? string.Empty;
                    string text = label.Length > 0 ? label : url ?? string.Empty;
                    AddText(text, bold, italic, mono: false, strike, group, url);
                    return;
                }

                for (int index = start; index < segments.Count; index++)
                {
                    var stamped = segments[index];
                    segments[index] = stamped with { LinkGroup = group, LinkUrl = url };
                }
            }

            void Append(Markdig.Syntax.Inlines.Inline node, bool bold, bool italic, bool strike, int? linkGroup, string? linkUrl)
            {
                switch (node)
                {
                    case LiteralInline literal:
                        AddText(literal.Content.ToString(), bold, italic, mono: false, strike, linkGroup, linkUrl);
                        break;
                    case CodeInline code:
                        AddText(code.Content, bold, italic, mono: true, strike, linkGroup, linkUrl);
                        break;
                    case LineBreakInline lineBreak:
                        if (lineBreak.IsHard)
                        {
                            segments.Add(new EmphasisSegment(string.Empty, Bold: false, Italic: false, Mono: false, strike, linkGroup, linkUrl, IsBreak: true));
                        }
                        else
                        {
                            AddText(" ", bold, italic, mono: false, strike, linkGroup, linkUrl);
                        }

                        break;
                    case LinkInline link:
                        AppendLink(link, bold, italic, strike);
                        break;
                    case AutolinkInline auto:
                        AddText(auto.Url ?? string.Empty, bold, italic, mono: false, strike, linkGroups++, auto.Url);
                        break;
                    case HtmlEntityInline entity:
                    {
                        string decoded = entity.Transcoded.ToString();
                        AddText(decoded.Length > 0 ? decoded : entity.Original.ToString(), bold, italic, mono: false, strike, linkGroup, linkUrl);
                        break;
                    }
                    case MathInline math:
                        AddText(MathLiteral(math), bold, italic, mono: false, strike, linkGroup, linkUrl);
                        break;
                    case FootnoteLink footnote when !footnote.IsBackLink:
                        AddText(FootnoteMarker(footnote), bold, italic, mono: false, strike, linkGroup, linkUrl);
                        break;
                    case HtmlInline html:
                        AddText(html.Tag ?? string.Empty, bold, italic, mono: false, strike, linkGroup, linkUrl);
                        break;
                    case EmphasisInline nested:
                        foreach (var child in nested)
                        {
                            Append(
                                child,
                                bold || nested.DelimiterCount >= 2,
                                italic || nested.DelimiterCount == 1,
                                strike || nested.DelimiterChar == '~' && nested.DelimiterCount >= 2,
                                linkGroup,
                                linkUrl);
                        }

                        break;
                    case ContainerInline container:
                        foreach (var child in container)
                        {
                            Append(child, bold, italic, strike, linkGroup, linkUrl);
                        }

                        break;
                    default:
                        break;
                }
            }

            foreach (var child in emphasis)
            {
                // Only a double tilde is strikethrough. A single tilde is the
                // subscript marker enabled by EmphasisExtras: RichTextBlock has
                // no baseline shift, but drawing it struck through is worse.
                bool rootStrike = emphasis.DelimiterChar == '~' && emphasis.DelimiterCount >= 2;
                Append(
                    child,
                    bold: !rootStrike && emphasis.DelimiterCount >= 2,
                    italic: !rootStrike && emphasis.DelimiterCount == 1,
                    strike: rootStrike,
                    linkGroup: null,
                    linkUrl: null);
            }

            return segments;
        }

        /// <summary>
        /// Table cells as tab-separated text for the copy button. Pure so the
        /// shape is unit-testable without building XAML.
        /// </summary>
        internal static string TableCellsToTsv(IReadOnlyList<IReadOnlyList<string>> rows, int columns)
        {
            return string.Join("\n", rows.Select(row => string.Join("\t",
                Enumerable.Range(0, columns).Select(index =>
                    index < row.Count ? row[index].Replace('\t', ' ') : string.Empty))));
        }

        /// <summary>
        /// Finds the owning surface for a workspace-local link. The visual-tree
        /// lookup keeps this control independent of ChatView and of every
        /// DataTemplate that creates it.
        /// </summary>
        private void OpenLocalLink(string target)
        {
            for (DependencyObject? current = this; current is not null; current = VisualTreeHelper.GetParent(current))
            {
                if (current is IMarkdownLinkHost host)
                {
                    _ = host.OpenMarkdownLinkAsync(target);
                    return;
                }
            }
        }

        // Measured once per marker and size: a streaming list renders many times a second.
        private static readonly Dictionary<(string Marker, double Size), double> MarkerWidths = [];

        private sealed partial class BlockRenderer(
            double bodySize,
            Brush? foreground,
            Action<FrameworkElement, double> fitBlock,
            Action<string>? openLocalLink,
            MarkdownPictureContext? pictures = null,
            List<QuoteSpan>? quotes = null,
            ReplyWidgets? widgets = null,
            bool allowSessionReferenceLinks = false,
            Action<string>? openSessionReference = null)
        {
            /// <summary>Line height tracks the reader's size choice (22px at 14).</summary>
            private double TextLineHeight => LineHeightFor(bodySize);

            public List<Paragraph> BuildBlocks(Markdig.Syntax.Block block, int indent)
            {
                if (MarkdownEngine.IsLinkTargetsOnly(block)) return new List<Paragraph>();
                return block switch
                {
                    HeadingBlock heading => new List<Paragraph> { Heading(heading, indent) },
                    ParagraphBlock paragraph => new List<Paragraph> { Prose(paragraph.Inline, indent, bottom: 10) },
                    QuoteBlock quote => Quote(quote, indent),
                    ListBlock list => BuildList(list, indent),
                    MathBlock math => new List<Paragraph> { MathCard(math, indent) },
                    CodeBlock code => new List<Paragraph> { Code(code, indent) },
                    ThematicBreakBlock => new List<Paragraph> { Rule(indent) },
                    HtmlBlock html => new List<Paragraph> { Html(html, indent) },
                    FootnoteGroup footnotes => FootnoteSection(footnotes, indent),
                    Markdig.Extensions.Tables.Table table => new List<Paragraph> { Table(table, indent) },
                    LeafBlock leaf => new List<Paragraph> { Literal(leaf, indent) },
                    ContainerBlock container => Children(container, indent),
                    _ => new List<Paragraph>(),
                };
            }

            public List<Paragraph> BuildList(ListBlock list, int indent)
            {
                var rows = new List<Paragraph>();
                int number = OrderedListStart(list);
                var items = list.OfType<Markdig.Syntax.ListItemBlock>()
                    .Select(item => (Item: item, Task: TaskState(item)))
                    .Select(row => (row.Item, row.Task,
                        Marker: ListMarker(list.IsOrdered, number++, row.Task)))
                    .Select(row => (row.Item, row.Marker, row.Task, Width: MarkerWidth(row.Marker)))
                    .ToArray();
                // One text column per list, set by its widest marker ("10." beside "9.").
                double column = items.Length > 0 ? items.Max(row => row.Width) : 0;
                foreach (var (item, marker, task, width) in items)
                {
                    // A task's own text starts with a space, which completes its marker.
                    string shown = task is null ? marker : marker[..^1];
                    rows.AddRange(BuildListItem(item, shown, width, column, indent));
                }

                // Items sit close together; the list as a whole keeps its distance from what follows.
                if (indent == 0 && rows.Count > 0)
                {
                    var last = rows[^1].Margin;
                    rows[^1].Margin = new Thickness(last.Left, last.Top, last.Right, Math.Max(10, last.Bottom));
                }

                return rows;
            }

            /// <summary>A marker as runs: any number in the UI font, a task box in the symbol font.</summary>
            private IEnumerable<Run> MarkerRuns(string marker)
            {
                int box = marker.IndexOfAny(['\u2610', '\u2611']);
                if (box != 0)
                    yield return new Run { Text = box < 0 ? marker : marker[..box], FontFamily = UiFont, FontSize = bodySize };
                if (box >= 0)
                    yield return new Run { Text = marker[box..], FontFamily = SymbolFont, FontSize = bodySize };
            }

            private static bool? TaskState(Markdig.Syntax.ListItemBlock item) =>
                item.Count > 0 && item[0] is ParagraphBlock { Inline.FirstChild: TaskList task }
                    ? task.Checked
                    : null;

            /// <summary>The advance of a marker, trailing spaces included (a lone measure trims them).</summary>
            private double MarkerWidth(string marker)
            {
                if (MarkerWidths.TryGetValue((marker, bodySize), out double known)) return known;

                // The last space is measured in the UI font: a task's comes from its own text.
                double Measure(string lead, string tail)
                {
                    var probe = new TextBlock { FontSize = bodySize };
                    if (lead.Length > 0)
                        foreach (var run in MarkerRuns(lead)) probe.Inlines.Add(run);
                    probe.Inlines.Add(new Run { Text = tail, FontFamily = UiFont, FontSize = bodySize });
                    probe.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
                    return probe.DesiredSize.Width;
                }

                return MarkerWidths[(marker, bodySize)] = Math.Max(0, Measure(marker[..^1], marker[^1..] + "x") - Measure(string.Empty, "x"));
            }

            private List<Paragraph> BuildListItem(Markdig.Syntax.ListItemBlock listItem, string marker,
                double markerWidth, double column, int indent)
            {
                var rows = new List<Paragraph>();
                Paragraph? current = null;
                void Flush()
                {
                    if (current is not null)
                    {
                        rows.Add(current);
                        current = null;
                    }
                }

                Paragraph Current()
                {
                    if (current is null)
                    {
                        current = new Paragraph
                        {
                            Margin = new Thickness(16 + indent * 20 + column, 0, 0, 4),
                            LineHeight = TextLineHeight,
                        };
                        if (rows.Count == 0)
                        {
                            // Hanging indent: wrapped lines return under the text, not the marker.
                            current.TextIndent = -markerWidth;
                            foreach (var run in MarkerRuns(marker)) current.Inlines.Add(run);
                        }
                    }

                    return current;
                }

                foreach (var child in listItem)
                {
                    if (child is ParagraphBlock itemPara)
                    {
                        Flush();
                        AddInlines(Current().Inlines, itemPara.Inline, bodySize, null, UiFont);
                    }
                    else if (child is ListBlock nested)
                    {
                        Flush();
                        rows.AddRange(BuildList(nested, indent + 1));
                    }
                    else
                    {
                        Flush();
                        rows.AddRange(BuildBlocks(child, indent + 1));
                    }
                }

                Flush();
                return rows;
            }

            private Paragraph Heading(HeadingBlock heading, int indent)
            {
                double size = bodySize + (heading.Level switch
                {
                    1 => 6,
                    2 => 4,
                    3 => 2,
                    4 => 1,
                    _ => 0,
                });
                var paragraph = new Paragraph
                {
                    Margin = heading.Level switch
                    {
                        // Clearly more space above than below, so a heading reads as the
                        // start of what follows and not the end of what came before.
                        1 => new Thickness(0, 28, 0, 8),
                        2 => new Thickness(0, 24, 0, 8),
                        _ => new Thickness(0, 20, 0, 6),
                    },
                    // Wrapped headings need room for their larger glyphs without
                    // changing the reading rhythm of ordinary paragraphs.
                    LineHeight = Math.Max(TextLineHeight, Math.Round(size * 1.4)),
                };
                AddInlines(paragraph.Inlines, heading.Inline, size, FontWeights.SemiBold, DisplayFont);
                return paragraph;
            }

            private Paragraph Prose(ContainerInline? inline, int indent, double bottom)
            {
                var paragraph = new Paragraph
                {
                    Margin = new Thickness(indent * 20, 0, 0, bottom),
                    LineHeight = TextLineHeight,
                };
                AddInlines(paragraph.Inlines, inline, bodySize, null, UiFont);
                return paragraph;
            }

            private List<Paragraph> Quote(QuoteBlock quote, int indent)
            {
                var rows = new List<Paragraph>();
                int nested = quotes?.Count ?? 0;
                foreach (var child in quote)
                {
                    foreach (var row in BuildBlocks(child, indent))
                    {
                        row.Margin = new Thickness(row.Margin.Left + QuoteInset, row.Margin.Top, row.Margin.Right, row.Margin.Bottom);
                        row.Foreground = MutedOrDefault();
                        rows.Add(row);
                    }
                }

                if (quotes is not null && rows.Count > 0)
                {
                    // Bars of quotes inside this one move in with their rows.
                    for (int index = nested; index < quotes.Count; index++)
                        quotes[index] = quotes[index] with { Left = quotes[index].Left + QuoteInset };
                    // RichText paragraphs carry no border: the bar is drawn beside them.
                    quotes.Add(new QuoteSpan(rows[0], rows[^1], indent * 20 + 2));
                }

                return rows;
            }

            private Brush MutedOrDefault() =>
                Application.Current?.Resources.TryGetValue("RuMutedBrush", out object? muted) == true && muted is Brush brush
                    ? brush
                    : foreground ?? new SolidColorBrush(Windows.UI.Color.FromArgb(255, 157, 163, 174));

            private void AddInlines(InlineCollection target, ContainerInline? parent, double size, FontWeight? weight, FontFamily fontFamily)
            {
                if (parent is null)
                {
                    return;
                }

                foreach (var inline in parent)
                {
                    AddInline(target, inline, size, weight, fontFamily);
                }
            }

            private void AddInline(InlineCollection target, Markdig.Syntax.Inlines.Inline inline, double size, FontWeight? weight, FontFamily fontFamily)
            {
                switch (inline)
                {
                    case TaskList:
                        // The checkbox is the item's list marker (see ListMarker).
                        break;
                    case LiteralInline literal:
                        target.Add(CreateRun(literal.Content.ToString(), size, weight, fontFamily));
                        break;
                    case LineBreakInline lineBreak:
                        if (lineBreak.IsHard)
                        {
                            target.Add(new LineBreak());
                        }
                        else
                        {
                            target.Add(CreateRun(" ", size, weight, fontFamily));
                        }

                        break;
                    case CodeInline code:
                        AddCodeRun(target, new Run { Text = code.Content, FontSize = InlineCodeSize(size), FontFamily = MonoFont });
                        break;
                    case HtmlEntityInline entity:
                        target.Add(CreateRun(EntityText(entity), size, weight, fontFamily));
                        break;
                    case HtmlInline html:
                        // Tags stay inert. A line-break tag still has a visible
                        // text equivalent; dropping it joined two lines together.
                        if (IsLineBreakHtmlTag(html.Tag))
                        {
                            target.Add(new LineBreak());
                        }

                        break;
                    case MathInline math:
                        // RichTextBlock has no math layout: the source shows until the
                        // renderer returns a picture, and stays when it cannot draw one.
                        AddMath(target, math, CreateRun(MathLiteral(math), size, weight, fontFamily), size);
                        break;
                    case FootnoteLink footnote:
                        // The backlink in the footnote body is structural, not a
                        // second reference in the prose.
                        if (!footnote.IsBackLink)
                        {
                            target.Add(CreateRun(FootnoteMarker(footnote), size, weight, fontFamily));
                        }

                        break;
                    case AutolinkInline auto:
                        AddAutolink(target, auto, size, weight, fontFamily);
                        break;
                    case LinkInline link:
                        AddLink(target, link, size, weight, fontFamily);
                        break;
                    case EmphasisInline emphasis:
                        AddEmphasis(target, emphasis, size, weight, fontFamily);
                        break;
                    case ContainerInline container:
                        AddInlines(target, container, size, weight, fontFamily);
                        break;
                }
            }

            /// <summary>The info colour: a link differs from the ink around it by hue and by its underline.</summary>
            private static Brush LinkBrush() => ThemeBrush("RuInfoBrush", 56, 189, 248);

            private void AddAutolink(InlineCollection target, AutolinkInline auto, double size, FontWeight? weight, FontFamily fontFamily)
            {
                string targetUrl = auto.Url ?? string.Empty;
                var hyperlink = new Hyperlink { Foreground = LinkBrush() };
                if (Uri.TryCreate(targetUrl, UriKind.Absolute, out var uri)
                    && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
                {
                    SetExternalDestination(hyperlink, uri);
                }

                hyperlink.Inlines.Add(new Run { Text = targetUrl, FontSize = size, FontFamily = fontFamily });
                if (weight.HasValue)
                {
                    hyperlink.FontWeight = weight.Value;
                }

                target.Add(hyperlink);
            }

            private void AddLink(InlineCollection target, LinkInline link, double size, FontWeight? weight, FontFamily fontFamily)
            {
                if (link.IsImage)
                {
                    string alt = LinkLabel(link).Trim();
                    string domain = string.Empty;
                    if (!string.IsNullOrEmpty(link.Url)
                        && Uri.TryCreate(link.Url, UriKind.Absolute, out var imageUri)
                        && (imageUri.Scheme == Uri.UriSchemeHttp || imageUri.Scheme == Uri.UriSchemeHttps))
                    {
                        domain = imageUri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)
                            ? imageUri.Host.Substring(4)
                            : imageUri.Host;
                    }

                    string label = alt.Length > 0
                        ? $"[image: {(alt.Length > 64 ? alt.Substring(0, 64) : alt)}]"
                        : "[image]";
                    if (domain.Length > 0)
                    {
                        label += $" ({domain})";
                    }
                    // Remote images never auto-load (tracking pixels leak the
                    // reader's IP); the label links out so opening is a choice.
                    if (domain.Length > 0
                        && Uri.TryCreate(link.Url, UriKind.Absolute, out var targetUri)
                        && (targetUri.Scheme == Uri.UriSchemeHttp || targetUri.Scheme == Uri.UriSchemeHttps))
                    {
                        var imageLink = new Hyperlink { Foreground = LinkBrush() };
                        SetExternalDestination(imageLink, targetUri);
                        imageLink.Inlines.Add(new Run { Text = label, FontSize = size, FontFamily = fontFamily });
                        target.Add(imageLink);
                    }
                    else if (openLocalLink is not null
                        && MarkdownLinkResolver.MayBeLocalFile(link.Url))
                    {
                        // A workspace image is not loaded automatically either;
                        // the reader chooses by opening it in the preview.
                        var imageLink = new Hyperlink { Foreground = LinkBrush() };
                        imageLink.Inlines.Add(new Run { Text = label, FontSize = size, FontFamily = fontFamily });
                        AttachLocalNavigation(imageLink, link.Url);
                        target.Add(imageLink);
                    }
                    else
                    {
                        target.Add(CreateRun(label, size, weight, fontFamily));
                    }

                    return;
                }

                string labelText = LinkLabel(link);
                if (labelText.Length == 0 && !string.IsNullOrEmpty(link.Url))
                {
                    labelText = link.Url;
                }

                if (allowSessionReferenceLinks
                    && link.Url is { } referenceUrl
                    && referenceUrl.StartsWith(Services.SessionReferenceDisplay.LinkScheme, StringComparison.Ordinal))
                {
                    var referenceId = referenceUrl[Services.SessionReferenceDisplay.LinkScheme.Length..];
                    if (Services.SessionReferenceText.IsCanonicalId(referenceId))
                    {
                        AddSessionReferenceLink(target, SessionReferenceLinkLabel(link), referenceId, size, weight, fontFamily);
                        return;
                    }
                }

                var hyperlink = new Hyperlink { Foreground = LinkBrush() };
                string? destination = !string.IsNullOrEmpty(link.Url) ? link.Url : labelText;
                if (Uri.TryCreate(destination, UriKind.Absolute, out var uri)
                    && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
                {
                    SetExternalDestination(hyperlink, uri);
                }
                else if (hyperlink.NavigateUri is null)
                {
                    AttachLocalNavigation(hyperlink, destination);
                }

                hyperlink.Inlines.Add(new Run
                {
                    Text = labelText.Length > 0 ? labelText : destination,
                    FontSize = size,
                    FontFamily = fontFamily,
                });
                if (weight.HasValue)
                {
                    hyperlink.FontWeight = weight.Value;
                }

                target.Add(hyperlink);
            }

            /// <summary>
            /// Visible words of a Markdown link. Markdig stores an inline link's text in its
            /// child inlines, not in <see cref="LinkInline.Label"/> (which is for reference
            /// labels), so the bubble must read the children rather than fall back to the URL.
            /// </summary>
            public static string SessionReferenceLinkLabel(LinkInline link)
            {
                var builder = new StringBuilder();
                void Walk(ContainerInline container)
                {
                    foreach (var inline in container)
                    {
                        switch (inline)
                        {
                            case LiteralInline literal:
                                builder.Append(literal.Content.ToString());
                                break;
                            case CodeInline code:
                                builder.Append(code.Content);
                                break;
                            case LineBreakInline:
                                builder.Append(' ');
                                break;
                            case HtmlEntityInline entity:
                                builder.Append(entity.Transcoded.ToString());
                                break;
                            case ContainerInline child:
                                Walk(child);
                                break;
                        }
                    }
                }
                Walk(link);
                return builder.ToString();
            }

            /// <summary>
            /// A referenced chat's title inside a sent user bubble: an <c>@</c>-prefixed,
            /// link-coloured, semibold and underlined mention with a tooltip and click to open
            /// the source chat. Only the user bubble enables these links; model prose cannot
            /// mint one.
            /// </summary>
            private void AddSessionReferenceLink(InlineCollection target, string label, string sessionId,
                double size, FontWeight? weight, FontFamily fontFamily)
            {
                var linkColor = ThemeBrush("RuInfoBrush", 7, 89, 133);
                var hyperlink = new Hyperlink
                {
                    Foreground = linkColor,
                    FontWeight = weight ?? FontWeights.SemiBold,
                    TextDecorations = TextDecorations.Underline,
                };
                hyperlink.Inlines.Add(new Run
                {
                    Text = "@" + label,
                    FontSize = size,
                    FontFamily = fontFamily,
                    Foreground = linkColor,
                });
                ToolTipService.SetToolTip(hyperlink, $"Open referenced chat: {label}");
                AutomationProperties.SetName(hyperlink, $"Open referenced chat: {label}");
                var captured = sessionId;
                hyperlink.Click += (_, _) => openSessionReference?.Invoke(captured);
                target.Add(hyperlink);
            }

            private void AttachLocalNavigation(Hyperlink hyperlink, string? destination)
            {
                if (openLocalLink is null || !MarkdownLinkResolver.MayBeLocalFile(destination))
                {
                    return;
                }

                hyperlink.Click += (_, _) => openLocalLink(destination!);
                ToolTipService.SetToolTip(hyperlink, "Open in preview");
            }

            /// <summary>
            /// Model output picks both a link's label and its destination, so the label
            /// alone can disguise where a click goes: hovering shows the full address.
            /// </summary>
            private static void SetExternalDestination(Hyperlink hyperlink, Uri uri)
            {
                hyperlink.NavigateUri = uri;
                ToolTipService.SetToolTip(hyperlink, uri.AbsoluteUri);
            }

            private static string LinkLabel(LinkInline link) => link.Label ?? string.Empty;

            private void AddEmphasis(InlineCollection target, EmphasisInline emphasis, double size, FontWeight? weight, FontFamily fontFamily)
            {
                var segments = FlattenEmphasis(emphasis);
                if (segments.Count == 0)
                {
                    return;
                }

                if (emphasis.DelimiterChar == '~' && emphasis.DelimiterCount >= 2)
                {
                    // RichText paragraphs carry no border for quotes and no tag
                    // for strike: one span holds the decoration so every run in
                    // it inherits the strikethrough.
                    var struck = new Span { TextDecorations = Windows.UI.Text.TextDecorations.Strikethrough };
                    AppendSegments(struck.Inlines, segments, size, weight, fontFamily);
                    if (struck.Inlines.Count > 0)
                    {
                        target.Add(struck);
                    }

                    return;
                }

                AppendSegments(target, segments, size, weight, fontFamily);
            }

            private void AppendSegments(InlineCollection target, IReadOnlyList<EmphasisSegment> segments, double size, FontWeight? weight, FontFamily fontFamily)
            {
                int index = 0;
                while (index < segments.Count)
                {
                    var segment = segments[index];
                    if (segment.IsBreak)
                    {
                        target.Add(new LineBreak());
                        index++;
                        continue;
                    }

                    if (segment.LinkGroup is null)
                    {
                        var run = MakeSegmentRun(segment, size, weight, fontFamily);
                        if (segment.Mono) AddCodeRun(target, run);
                        else target.Add(run);
                        index++;
                        continue;
                    }

                    var link = new Hyperlink { Foreground = LinkBrush() };
                    if (Uri.TryCreate(segment.LinkUrl, UriKind.Absolute, out var uri)
                        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
                    {
                        SetExternalDestination(link, uri);
                    }

                    int? group = segment.LinkGroup;
                    while (index < segments.Count
                        && !segments[index].IsBreak
                        && segments[index].LinkGroup == group)
                    {
                        link.Inlines.Add(MakeSegmentRun(segments[index], size, weight, fontFamily));
                        index++;
                    }

                    if (link.Inlines.Count > 0)
                    {
                        target.Add(link);
                    }
                }
            }

            /// <summary>
            /// A code span between the two empty boxes that pad its chip. A table cell is a
            /// TextBlock, which cannot hold a box (nor draws chips), so there the run is bare.
            /// </summary>
            private void AddCodeRun(InlineCollection target, Run run)
            {
                if (!_inlinePictures)
                {
                    target.Add(run);
                    return;
                }

                target.Add(CodeChipSpacer());
                target.Add(run);
                target.Add(CodeChipSpacer());
            }

            private Run MakeSegmentRun(EmphasisSegment segment, double size, FontWeight? weight, FontFamily fontFamily)
            {
                var run = new Run
                {
                    Text = segment.Text,
                    FontSize = segment.Mono ? InlineCodeSize(size) : size,
                    FontFamily = segment.Mono ? MonoFont : fontFamily,
                };
                if (segment.Bold)
                {
                    run.FontWeight = FontWeights.Bold;
                }
                else if (weight.HasValue)
                {
                    run.FontWeight = weight.Value;
                }

                if (segment.Italic)
                {
                    run.FontStyle = Windows.UI.Text.FontStyle.Italic;
                }

                return run;
            }

            private static Run CreateRun(string text, double size, FontWeight? weight, FontFamily fontFamily)
            {
                var run = new Run { Text = text, FontSize = size, FontFamily = fontFamily };
                if (weight.HasValue)
                {
                    run.FontWeight = weight.Value;
                }

                return run;
            }
        }
    }
}
