using Markdig.Extensions.TaskLists;
using RuApp.Services;
using Markdig.Extensions.Tables;
using Markdig.Extensions.Mathematics;
using Markdig.Extensions.Footnotes;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.UI.Text;


namespace RuApp.Controls
{
    public sealed partial class MarkdownBlock
    {
        private sealed partial class BlockRenderer
        {
            /// <summary>
            /// Footnote definitions as a separated section. The prose reference
            /// renders in place; the body keeps its label and drops the structural
            /// backlink, which AddInline already refuses to print.
            /// </summary>
            private List<Paragraph> FootnoteSection(FootnoteGroup group, int indent)
            {
                var rows = new List<Paragraph>();
                var heading = new Paragraph
                {
                    Margin = new Thickness(indent * 20, 12, 0, 6),
                    LineHeight = TextLineHeight,
                };
                heading.Inlines.Add(new Run
                {
                    Text = "Footnotes",
                    FontFamily = DisplayFont,
                    FontSize = bodySize,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = MutedOrDefault(),
                });
                rows.Add(heading);

                foreach (var footnote in group.OfType<Footnote>())
                {
                    var blocks = BuildBlocks(footnote, indent);
                    if (blocks.Count == 0)
                    {
                        continue;
                    }

                    string label = string.IsNullOrWhiteSpace(footnote.Label) ? "note" : footnote.Label;
                    blocks[0].Inlines.Insert(0, new Run
                    {
                        Text = "[" + label + "] ",
                        FontFamily = UiFont,
                        FontSize = bodySize,
                        Foreground = MutedOrDefault(),
                    });
                    rows.AddRange(blocks);
                }

                return rows.Count > 1 ? rows : new List<Paragraph>();
            }

            private Paragraph Rule(int indent)
            {
                // A real line: a paragraph carries no border, so it is a one-pixel element
                // that takes the column's width like a card does.
                var line = new Border
                {
                    Height = 1,
                    Background = Application.Current?.Resources.TryGetValue("RuLineBrush", out object? brush) == true
                        ? brush as Brush
                        : MutedOrDefault(),
                };
                fitBlock(line, indent * 20);
                var paragraph = new Paragraph { Margin = new Thickness(indent * 20, 4, 0, 14) };
                paragraph.Inlines.Add(new InlineUIContainer { Child = line });
                return paragraph;
            }

            private Paragraph Html(HtmlBlock html, int indent)
            {
                var paragraph = new Paragraph { Margin = new Thickness(indent * 20, 0, 0, 10), LineHeight = TextLineHeight };
                paragraph.Inlines.Add(new Run { Text = html.Lines.ToString().Trim(), FontFamily = MonoFont, FontSize = MonoFontSize });
                return paragraph;
            }

            private Paragraph Literal(LeafBlock leaf, int indent)
            {
                var paragraph = new Paragraph { Margin = new Thickness(indent * 20, 0, 0, 10), LineHeight = TextLineHeight };
                paragraph.Inlines.Add(new Run { Text = leaf.Lines.ToString().Trim(), FontFamily = UiFont, FontSize = bodySize });
                return paragraph;
            }

            private List<Paragraph> Children(ContainerBlock container, int indent)
            {
                var rows = new List<Paragraph>();
                foreach (var child in container)
                {
                    rows.AddRange(BuildBlocks(child, indent));
                }

                return rows;
            }

            private void AddCellInlines(InlineCollection target, TableCell cell, bool header)
            {
                // A cell is a TextBlock, which cannot host a picture: its math stays text.
                _inlinePictures = false;
                try
                {
                    AddCellParagraphs(target, cell, header);
                }
                finally
                {
                    _inlinePictures = true;
                }
            }

            private void AddCellParagraphs(InlineCollection target, TableCell cell, bool header)
            {
                var paragraphs = cell.Descendants().OfType<ParagraphBlock>().ToArray();
                if (paragraphs.Length == 0)
                {
                    target.Add(CreateRun(MarkdownEngine.TableCellText(cell), bodySize,
                        header ? FontWeights.SemiBold : null, UiFont));
                    return;
                }

                for (int index = 0; index < paragraphs.Length; index++)
                {
                    if (index > 0)
                    {
                        target.Add(new LineBreak());
                    }

                    AddInlines(target, paragraphs[index].Inline, bodySize,
                        header ? FontWeights.SemiBold : null, UiFont);
                }
            }

            private Paragraph Table(Markdig.Extensions.Tables.Table table, int indent)
            {
                var presentation = MarkdownTablePresentation.Create(table);
                var rows = presentation.Rows;
                var cellRows = table.OfType<TableRow>()
                    .Select(row => row.OfType<TableCell>().ToArray())
                    .ToArray();
                int columns = presentation.Columns;
                var line = ThemeBrush("RuHairlineBrush", 203, 213, 225);
                var grid = new Grid { MinWidth = columns * 120 };
                for (int index = 0; index < columns; index++)
                {
                    // Keep short identifier columns compact, but cap prose's
                    // weight so one long cell cannot consume the entire table.
                    int longest = rows.Max(row => index < row.Count ? row[index].Length : 0);
                    grid.ColumnDefinitions.Add(new ColumnDefinition
                    {
                        Width = new GridLength(Math.Clamp(longest, 12, 48), GridUnitType.Star),
                    });
                }
                // A horizontal ScrollViewer measures with infinite width. Give
                // the grid a finite width so star cells wrap instead of clipping.
                // MinWidth still permits scrolling genuinely wide multi-column tables.
                fitBlock(grid, indent * 20 + 2);

                for (int rowIndex = 0; rowIndex < rows.Count; rowIndex++)
                {
                    grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    bool header = rowIndex == 0;
                    for (int column = 0; column < columns; column++)
                    {
                        string cell = column < rows[rowIndex].Count ? rows[rowIndex][column] : string.Empty;
                        var text = new TextBlock
                        {
                            FontFamily = UiFont,
                            FontSize = bodySize,
                            LineHeight = LineHeightFor(bodySize),
                            TextWrapping = TextWrapping.Wrap,
                            IsTextSelectionEnabled = true,
                            // GFM's :---:/:---:/---: alignment is table metadata,
                            // not cell content; plain left for an undeclared column.
                            TextAlignment = column < table.ColumnDefinitions.Count
                                ? MarkdownBlock.TableColumnAlignment(table.ColumnDefinitions[column])
                                : Microsoft.UI.Xaml.TextAlignment.Left,
                        };
                        if (header)
                        {
                            text.FontWeight = FontWeights.SemiBold;
                        }

                        var cellNode = rowIndex < cellRows.Length && column < cellRows[rowIndex].Length
                            ? cellRows[rowIndex][column]
                            : null;
                        if (cellNode is not null)
                        {
                            // Rebuild the cell's inline runs so emphasis, links and
                            // code spans survive instead of flattening to plain text.
                            AddCellInlines(text.Inlines, cellNode, header);
                        }
                        else
                        {
                            text.Text = cell;
                        }

                        var frame = new Border
                        {
                            BorderBrush = line,
                            BorderThickness = new Thickness(0, 0, 0, rowIndex < rows.Count - 1 ? 1 : 0),
                            Background = header ? (Brush?)Application.Current?.Resources["RuBackdropSurfaceBrush"] : null,
                            Padding = new Thickness(12, 9, 12, 9),
                            Child = text,
                        };
                        Grid.SetRow(frame, rowIndex);
                        Grid.SetColumn(frame, column);
                        grid.Children.Add(frame);
                    }
                }

                var copy = new Button
                {
                    Content = new FontIcon { Glyph = "\uE8C8", FontSize = AppearanceResources.ScaleFont(12) },
                    Style = (Style?)Application.Current?.Resources["RuToolbarButtonStyle"],
                    Padding = new Thickness(6, 4, 6, 4),
                    Tag = presentation.FullText,
                };
                ToolTipService.SetToolTip(copy, "Copy table");
                copy.SetValue(AutomationProperties.NameProperty, "Copy table");
                copy.Click += OnCopyCodeClick;
                // A table needs no caption saying it is a table. The copy button sits over
                // the header row's far corner on the row's own surface, so it never adds
                // a strip above the data.
                copy.HorizontalAlignment = HorizontalAlignment.Right;
                copy.VerticalAlignment = VerticalAlignment.Top;
                copy.Margin = new Thickness(0, 5, 6, 0);
                copy.Background = (Brush?)Application.Current?.Resources["RuBackdropSurfaceBrush"];

                var tableFrame = new Grid();
                tableFrame.Children.Add(new ScrollViewer
                {
                    Content = grid,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollMode = ScrollMode.Enabled,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    VerticalScrollMode = ScrollMode.Enabled,
                    MaxHeight = 640,
                });
                var outer = new Border
                {
                    BorderBrush = line,
                    BorderThickness = new Thickness(1),
                    // Same frame as a code card: the two block kinds read as one family.
                    CornerRadius = Services.UiCornerRadius.Inset,
                    Child = tableFrame,
                };
                tableFrame.Children.Add(copy);
                RevealOnHover(outer, copy);
                fitBlock(outer, indent * 20);
                var paragraph = new Paragraph { Margin = new Thickness(indent * 20, 4, 0, 14) };
                paragraph.Inlines.Add(new InlineUIContainer { Child = outer });
                return paragraph;
            }
        }
    }
}
