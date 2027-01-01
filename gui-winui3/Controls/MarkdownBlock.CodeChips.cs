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
    private void DrawCodeChips(Brush fill, Brush? edge, ref int used)
    {
        foreach (var run in _renderedBlocks.SelectMany(row => row.CodeRuns))
        {
            int length = run.Text?.Length ?? 0;
            if (length == 0) continue;
            double size = run.FontSize;
            double height = Math.Round(size * CodeChipHeightEm);
            double lift = Math.Round(size * CodeChipLiftEm);
            var lines = CodeSpanLines(run, length);
            for (int index = 0; index < lines.Count; index++)
            {
                var line = lines[index];
                if (line.Width <= 0) continue;
                // Only the span's own ends have a padding box beside them; where it wraps,
                // the chip stops at the text so it never reaches into the margin.
                double padLeft = index == 0 ? CodeChipPadX : 0;
                double padRight = index == lines.Count - 1 ? CodeChipPadX : 0;
                var chip = TakeOverlayRect(ref used);
                chip.Width = line.Width + padLeft + padRight;
                chip.Height = height;
                chip.RadiusX = CodeChipRadius;
                chip.RadiusY = CodeChipRadius;
                chip.Fill = fill;
                chip.Stroke = edge;
                chip.StrokeThickness = edge is null ? 0 : 1;
                Canvas.SetLeft(chip, line.X - padLeft);
                Canvas.SetTop(chip, Math.Round(line.Y + (line.Height - height) / 2 - lift));
            }
        }
    }

    /// <summary>
    /// The box each line of a code span covers. One line, the common case, costs two
    /// lookups; a wrapped span binary-searches each line break instead of walking
    /// every character.
    /// </summary>
    private static List<Rect> CodeSpanLines(Run run, int length)
    {
        var result = new List<Rect>(1);
        var start = run.ContentStart;
        var first = start.GetCharacterRect(LogicalDirection.Forward);
        var last = run.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
        if (Math.Abs(first.Y - last.Y) < 1)
        {
            result.Add(new Rect(first.X, first.Y, Math.Max(0, last.X - first.X), first.Height));
            return result;
        }

        int lineStart = 0;
        var lineFirst = first;
        while (lineStart < length)
        {
            if (Math.Abs(lineFirst.Y - last.Y) < 1)
            {
                result.Add(new Rect(lineFirst.X, lineFirst.Y, Math.Max(0, last.X - lineFirst.X), lineFirst.Height));
                break;
            }

            int lineEnd = FindLineEnd(start, lineStart, length - 1, lineFirst.Y);
            var endLeft = start.GetPositionAtOffset(lineEnd, LogicalDirection.Forward)?.GetCharacterRect(LogicalDirection.Forward);
            var endRight = start.GetPositionAtOffset(lineEnd + 1, LogicalDirection.Backward)?.GetCharacterRect(LogicalDirection.Backward);
            if (endLeft is { } l)
            {
                double rightEdge = endRight is { } r && Math.Abs(r.Y - l.Y) < 1
                    ? Math.Max(r.X, l.X + l.Width)
                    : l.X + l.Width;
                result.Add(new Rect(lineFirst.X, lineFirst.Y, Math.Max(0, rightEdge - lineFirst.X), lineFirst.Height));
            }

            lineStart = lineEnd + 1;
            if (lineStart >= length) break;
            if (start.GetPositionAtOffset(lineStart, LogicalDirection.Forward)?.GetCharacterRect(LogicalDirection.Forward) is not { } next)
            {
                break;
            }

            lineFirst = next;
        }

        return result;
    }

    private static int FindLineEnd(TextPointer start, int low, int high, double lineY)
    {
        int best = low;
        int left = low + 1;
        int right = high;
        while (left <= right)
        {
            int mid = left + ((right - left) >> 1);
            var pos = start.GetPositionAtOffset(mid, LogicalDirection.Forward);
            if (pos is null)
            {
                right = mid - 1;
                continue;
            }

            var rect = pos.GetCharacterRect(LogicalDirection.Forward);
            if (Math.Abs(rect.Y - lineY) < 1)
            {
                best = mid;
                left = mid + 1;
            }
            else
            {
                right = mid - 1;
            }
        }

        return best;
    }
}
