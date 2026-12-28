using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace RuApp.Controls;

public sealed partial class MarkdownBlock
{
    private const double QuoteInset = 16;

    /// <summary>The rows one quote covers and where its bar stands.</summary>
    private sealed record QuoteSpan(Paragraph First, Paragraph Last, double Left);

    private bool _quoteBarsQueued;
    private readonly List<List<Rectangle>> _drawnDecorations = [];
    private double _decorationsWidth = double.NaN;

    /// <summary>
    /// Draws the bars after the next layout pass: character positions are only known once
    /// the text is laid out, and they move with every reflow.
    /// </summary>
    private void QueueQuoteBars()
    {
        if (_quoteBarsQueued) return;
        if (_quoteBars.Children.Count == 0
            && !_renderedBlocks.Any(row => row.Quotes.Count > 0 || row.CodeRuns.Length > 0)) return;
        _quoteBarsQueued = true;
        _richTextBlock.LayoutUpdated += DrawQuoteBars;
        _richTextBlock.InvalidateArrange();
    }

    private void DrawQuoteBars(object? sender, object e)
    {
        // Not laid out yet: stay subscribed for the pass that does it.
        if (_richTextBlock.ActualWidth <= 0) return;
        _richTextBlock.LayoutUpdated -= DrawQuoteBars;
        _quoteBarsQueued = false;
        double width = _richTextBlock.ActualWidth;
        int from = Math.Min(_decorationsDirtyFrom, _renderedBlocks.Count);
        // Geometry is only reusable while the width is unchanged and only later rows
        // changed. A layout toggle inside a code card, a theme rebuild or a width
        // change takes the full path and draws every row again.
        bool full = Math.Abs(width - _decorationsWidth) > 0.01
            || from >= _renderedBlocks.Count
            || _drawnDecorations.Count > _renderedBlocks.Count;
        if (full)
        {
            _quoteBars.Children.Clear();
            _drawnDecorations.Clear();
            from = 0;
        }
        else
        {
            for (int row = from; row < _drawnDecorations.Count; row++)
                foreach (var shape in _drawnDecorations[row]) _quoteBars.Children.Remove(shape);
            if (from < _drawnDecorations.Count)
                _drawnDecorations.RemoveRange(from, _drawnDecorations.Count - from);
        }

        Brush? chipBrush = Application.Current?.Resources.TryGetValue("RuInlineCodeBrush", out object? chipValue) == true
            ? chipValue as Brush : null;
        Brush? edgeBrush = Application.Current?.Resources.TryGetValue("RuInlineCodeEdgeBrush", out object? edgeValue) == true
            ? edgeValue as Brush : null;
        Brush? quoteBrush = Application.Current?.Resources.TryGetValue("RuLineBrush", out object? value) == true
            ? value as Brush : null;

        for (int row = from; row < _renderedBlocks.Count; row++)
        {
            var rendered = _renderedBlocks[row];
            var shapes = new List<Rectangle>();
            if (chipBrush is not null) DrawCodeChips(rendered, chipBrush, edgeBrush, shapes);
            if (quoteBrush is not null)
            {
                foreach (var quote in rendered.Quotes)
                {
                    var first = quote.First.ContentStart.GetCharacterRect(LogicalDirection.Forward);
                    var last = quote.Last.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
                    double height = last.Y + last.Height - first.Y;
                    if (height <= 0) continue;
                    var bar = new Rectangle { Width = 2, Height = height, Fill = quoteBrush };
                    Canvas.SetLeft(bar, quote.Left);
                    Canvas.SetTop(bar, first.Y);
                    _quoteBars.Children.Add(bar);
                    shapes.Add(bar);
                }
            }

            _drawnDecorations.Add(shapes);
        }

        _decorationsWidth = width;
        _decorationsDirtyFrom = _renderedBlocks.Count;
    }
}
