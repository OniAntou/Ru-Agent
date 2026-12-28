using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace RuApp.Controls;

public sealed partial class MarkdownBlock
{
    /// <summary>
    /// Room on each side of a code span, in layout: an empty box beside the run, so the chip
    /// never runs into the word or the punctuation next to it. A box, not a space character,
    /// so a copied selection holds exactly the text of the reply.
    /// </summary>
    internal const double CodeChipPadX = 4;

    private const double CodeChipRadius = 4;

    /// <summary>Chip height as a multiple of the code font size: the glyphs and a little air.</summary>
    private const double CodeChipHeightEm = 1.4;

    /// <summary>
    /// The chip sits this far (in em of the code font) above the line box's centre: the
    /// line's extra leading falls below the glyphs, and most code has no descenders.
    /// </summary>
    private const double CodeChipLiftEm = 0.1;

    /// <summary>The empty box that gives a code span its side padding (see <see cref="CodeChipPadX"/>).</summary>
    private static InlineUIContainer CodeChipSpacer() =>
        new() { Child = new Border { Width = CodeChipPadX, Height = 1, IsHitTestVisible = false } };

    /// <summary>
    /// Sets each code span on a rounded fill with a hairline edge, drawn on the canvas behind
    /// the text the same way quote bars are: RichTextBlock has no run background, so the
    /// code stays selectable text on its baseline. A span that wraps gets one chip per line.
    /// </summary>
    private void DrawCodeChips(RenderedBlock row, Brush fill, Brush? edge, List<Rectangle> shapes)
    {
        foreach (var run in row.CodeRuns)
        {
            int length = run.Text?.Length ?? 0;
            if (length == 0) continue;
            double size = run.FontSize;
            double height = Math.Round(size * CodeChipHeightEm);
            double lift = Math.Round(size * CodeChipLiftEm);
            var lines = CodeSpanLines(run, length).ToList();
            for (int index = 0; index < lines.Count; index++)
            {
                var line = lines[index];
                if (line.Width <= 0) continue;
                // Only the span's own ends have a padding box beside them; where it wraps,
                // the chip stops at the text so it never reaches into the margin.
                double padLeft = index == 0 ? CodeChipPadX : 0;
                double padRight = index == lines.Count - 1 ? CodeChipPadX : 0;
                var chip = new Rectangle
                {
                    Width = line.Width + padLeft + padRight,
                    Height = height,
                    RadiusX = CodeChipRadius,
                    RadiusY = CodeChipRadius,
                    Fill = fill,
                    Stroke = edge,
                    StrokeThickness = edge is null ? 0 : 1,
                };
                Canvas.SetLeft(chip, line.X - padLeft);
                Canvas.SetTop(chip, Math.Round(line.Y + (line.Height - height) / 2 - lift));
                _quoteBars.Children.Add(chip);
                shapes.Add(chip);
            }
        }
    }

    /// <summary>
    /// The box each line of a code span covers. One line, the common case, costs two
    /// lookups; only a span whose ends sit on different lines is walked character by
    /// character, so a streaming reply full of short code stays cheap to redraw.
    /// </summary>
    private static IEnumerable<Rect> CodeSpanLines(Run run, int length)
    {
        var start = run.ContentStart;
        var first = start.GetCharacterRect(LogicalDirection.Forward);
        var last = run.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
        if (Math.Abs(first.Y - last.Y) < 1)
        {
            yield return new Rect(first.X, first.Y, Math.Max(0, last.X - first.X), first.Height);
            yield break;
        }

        Rect? line = null;
        for (int index = 0; index < length; index++)
        {
            var left = start.GetPositionAtOffset(index, LogicalDirection.Forward)?.GetCharacterRect(LogicalDirection.Forward);
            var right = start.GetPositionAtOffset(index + 1, LogicalDirection.Backward)?.GetCharacterRect(LogicalDirection.Backward);
            if (left is not { } l || right is not { } r) yield break;

            // The caret after a character sits on its line; a wrap moves the next one down.
            double rightEdge = Math.Abs(r.Y - l.Y) < 1 ? Math.Max(r.X, l.X + l.Width) : l.X + l.Width;
            if (line is { } current && Math.Abs(current.Y - l.Y) < 1)
            {
                line = new Rect(current.X, current.Y, Math.Max(current.Width, rightEdge - current.X), current.Height);
            }
            else
            {
                if (line is { } done) yield return done;
                line = new Rect(l.X, l.Y, Math.Max(0, rightEdge - l.X), l.Height);
            }
        }

        if (line is { } tail) yield return tail;
    }
}
