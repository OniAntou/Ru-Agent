using System.Diagnostics;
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
        long startedAt = Stopwatch.GetTimestamp();
        try
        {
            _richTextBlock.LayoutUpdated -= DrawQuoteBars;
            _quoteBarsQueued = false;
            _quoteBars.Children.Clear();
            if (Application.Current?.Resources.TryGetValue("RuInlineCodeBrush", out object? chipValue) == true
                && chipValue is Brush chipBrush)
            {
                Application.Current.Resources.TryGetValue("RuInlineCodeEdgeBrush", out object? edgeValue);
                DrawCodeChips(chipBrush, edgeValue as Brush);
            }

            if (Application.Current?.Resources.TryGetValue("RuLineBrush", out object? value) != true
                || value is not Brush brush)
            {
                return;
            }

            foreach (var quote in _renderedBlocks.SelectMany(row => row.Quotes))
            {
                var first = quote.First.ContentStart.GetCharacterRect(LogicalDirection.Forward);
                var last = quote.Last.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
                double height = last.Y + last.Height - first.Y;
                if (height <= 0) continue;
                var bar = new Rectangle { Width = 2, Height = height, Fill = brush };
                Canvas.SetLeft(bar, quote.Left);
                Canvas.SetTop(bar, first.Y);
                _quoteBars.Children.Add(bar);
            }
        }
        finally
        {
            Services.GuiRenderTiming.RecordMarkdownDecorations(Stopwatch.GetElapsedTime(startedAt));
        }
    }
}
