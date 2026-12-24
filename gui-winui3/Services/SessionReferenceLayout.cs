namespace RuApp.Services;

/// <summary>One character's leading and trailing edge from a TextBox character rectangle.</summary>
public readonly record struct ReferenceCharRect(double Left, double Right, double Top, double Bottom);

/// <summary>One contiguous piece of an inline title on a single wrapped line.</summary>
public readonly record struct ReferenceLineSegment(double Left, double Right, double Top, double Bottom);

/// <summary>
/// Turns TextBox character rectangles into stable per-line highlight segments. Character rects
/// from <c>GetRectFromCharacterIndex</c> are relative to the text content origin, so the caller
/// shifts the resulting segments by the box's border and padding once; grouping by a line's
/// original centre instead of chaining character edges keeps the tint and underline steady across
/// kerning gaps, text scaling and scroll.
/// </summary>
public static class SessionReferenceLayout
{
    public const double LineTolerance = 4;
    public const double GapTolerance = 2;

    public static IReadOnlyList<ReferenceLineSegment> Group(IReadOnlyList<ReferenceCharRect> characters)
    {
        ArgumentNullException.ThrowIfNull(characters);
        var segments = new List<ReferenceLineSegment>();
        var lineCenters = new List<double>();
        foreach (var character in characters)
        {
            if (character.Right <= character.Left) continue;
            var center = (character.Top + character.Bottom) / 2;
            if (segments.Count > 0 && Math.Abs(lineCenters[^1] - center) < LineTolerance
                && character.Left <= segments[^1].Right + GapTolerance)
            {
                var last = segments[^1];
                segments[^1] = last with
                {
                    Left = Math.Min(last.Left, character.Left),
                    Right = Math.Max(last.Right, character.Right),
                    Top = Math.Min(last.Top, character.Top),
                    Bottom = Math.Max(last.Bottom, character.Bottom),
                };
                continue;
            }
            segments.Add(new ReferenceLineSegment(character.Left, character.Right, character.Top, character.Bottom));
            lineCenters.Add(center);
        }
        return segments;
    }

    /// <summary>Moves content-relative segments into the TextBox's own coordinate space.</summary>
    public static ReferenceLineSegment Shift(ReferenceLineSegment segment, double x, double y) =>
        segment with { Left = segment.Left + x, Right = segment.Right + x, Top = segment.Top + y, Bottom = segment.Bottom + y };
}
