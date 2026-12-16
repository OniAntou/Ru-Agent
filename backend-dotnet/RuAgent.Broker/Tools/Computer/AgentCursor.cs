namespace RuAgent.Broker.Tools.Computer;

/// <summary>
/// Ru's own on-screen cursor (ADR 0031 amendment 2026-12-01): a second pointer the user can watch,
/// drawn where computer use acts. It is shown only, never hit-tested and never captured, so it
/// cannot receive input, cover a target or appear in a screenshot. Calls never block.
/// </summary>
public interface IAgentCursor
{
    /// <summary>Moves the cursor to a physical desktop point; <paramref name="press"/> shows a click ring.</summary>
    void Show(int x, int y, string app, bool background, bool press);

    void Hide();
}

public static class AgentCursor
{
    /// <summary>No cursor: tests and hosts without a desktop.</summary>
    public static IAgentCursor None { get; } = new NoCursor();

    private sealed class NoCursor : IAgentCursor
    {
        public void Show(int x, int y, string app, bool background, bool press)
        {
        }

        public void Hide()
        {
        }
    }
}

/// <summary>A label's coverage mask: one byte of alpha per pixel, rows top-down.</summary>
public sealed record AgentCursorLabel(byte[] Alpha, int Width, int Height);

/// <summary>A premultiplied top-down BGRA image with the arrow tip at (<see cref="TipX"/>, <see cref="TipY"/>).</summary>
public sealed record AgentCursorImage(byte[] Bgra, int Width, int Height, int TipX, int TipY);

/// <summary>
/// Draws the agent cursor without an image library: a soft, round-cornered arrow with a white rim
/// and a blurred shadow, a pill-shaped name tag in the same colour tucked under its tail, and the
/// click ring. Every edge is antialiased from its signed distance, one evaluation per pixel.
/// </summary>
public static class AgentCursorArt
{
    // Ru's accent: violet in foreground mode, where Ru holds the real pointer; teal in background mode.
    private static readonly (byte R, byte G, byte B) Foreground = (124, 92, 255);
    private static readonly (byte R, byte G, byte B) Background = (20, 184, 166);
    private static readonly (byte R, byte G, byte B) White = (255, 255, 255);
    // White text is too faint on teal; the tag then takes teal's darkest shade.
    private static readonly (byte R, byte G, byte B) OnBackground = (4, 52, 44);

    // The arrow's outline with rounded corners, in its own units, tip at the origin.
    private static readonly (double X, double Y)[] Arrow = Outline();

    // About the size of the system pointer at 96 DPI, so it marks the spot without covering it.
    private const double ArrowUnit = 0.62;
    private const double RingPadding = 17;

    public static (byte R, byte G, byte B) Accent(bool background) => background ? Background : Foreground;

    /// <summary>Renders the arrow and, when given, its name tag at <paramref name="scale"/> (1 is 96 DPI).</summary>
    public static AgentCursorImage Render(double scale, bool background, AgentCursorLabel? label)
    {
        scale = Math.Clamp(scale, 0.5, 4);
        var unit = ArrowUnit * scale;
        var pad = (int)Math.Ceiling(RingPadding * scale);
        var rim = 1.4 * scale;
        var blur = 2.8 * scale;
        var (shadowX, shadowY) = (0.6 * scale, 1.4 * scale);
        var arrowRight = 23 * unit + rim;
        var arrowBottom = 33 * unit + rim;

        // The tag starts right of the tail and overlaps its lower half, as a collaborator's name does.
        double tagLeft = 0, tagTop = 0, tagWidth = 0, tagHeight = 0;
        if (label is not null)
        {
            tagLeft = 21.5 * unit;
            tagTop = 25 * unit;
            tagHeight = label.Height + 4 * scale;
            tagWidth = label.Width + 12 * scale;
        }

        var width = pad + (int)Math.Ceiling(Math.Max(arrowRight, tagLeft + tagWidth + rim) + blur + shadowX) + pad / 2;
        var height = pad + (int)Math.Ceiling(Math.Max(arrowBottom, tagTop + tagHeight + rim) + blur + shadowY) + pad / 2;
        var pixels = new byte[width * height * 4];
        var accent = Accent(background);
        var tagRadius = tagHeight / 2;
        for (var py = 0; py < height; py++)
        {
            for (var px = 0; px < width; px++)
            {
                // The pixel centre, in pixels from the tip.
                var x = px + 0.5 - pad;
                var y = py + 0.5 - pad;
                var arrow = ArrowDistance(x / unit, y / unit) * unit;
                var arrowShadow = ArrowDistance((x - shadowX) / unit, (y - shadowY) / unit) * unit;
                var tag = label is null ? double.MaxValue : RoundedBoxDistance(x - tagLeft, y - tagTop, tagWidth, tagHeight, tagRadius);
                var tagShadow = label is null ? double.MaxValue
                    : RoundedBoxDistance(x - shadowX - tagLeft, y - shadowY - tagTop, tagWidth, tagHeight, tagRadius);

                var offset = (py * width + px) * 4;
                // Back to front: shadows, tag rim and fill, arrow rim and fill.
                Over(pixels, offset, (0, 0, 0), 0.32 * Falloff(Math.Min(arrowShadow, tagShadow) - rim, blur));
                Over(pixels, offset, White, Coverage(tag - rim * 0.6));
                Over(pixels, offset, accent, Coverage(tag));
                Over(pixels, offset, White, Coverage(arrow - rim));
                Over(pixels, offset, accent, Coverage(arrow));
            }
        }

        if (label is not null)
        {
            var ink = background ? OnBackground : White;
            var textLeft = pad + (int)Math.Round(tagLeft + (tagWidth - label.Width) / 2);
            var textTop = pad + (int)Math.Round(tagTop + (tagHeight - label.Height) / 2);
            for (var row = 0; row < label.Height; row++)
            {
                for (var column = 0; column < label.Width; column++)
                {
                    var alpha = label.Alpha[row * label.Width + column];
                    if (alpha == 0) continue;
                    var x = textLeft + column;
                    var y = textTop + row;
                    if (x < 0 || y < 0 || x >= width || y >= height) continue;
                    Over(pixels, (y * width + x) * 4, ink, alpha / 255.0);
                }
            }
        }

        return new AgentCursorImage(pixels, width, height, pad, pad);
    }

    /// <summary>
    /// Returns a copy of <paramref name="image"/> with the click ring drawn beneath it.
    /// <paramref name="phase"/> runs from 0 (a small bright ring) to 1 (wide and gone).
    /// </summary>
    public static byte[] WithRing(AgentCursorImage image, double scale, bool background, double phase)
    {
        var result = (byte[])image.Bgra.Clone();
        phase = Math.Clamp(phase, 0, 1);
        var eased = 1 - Math.Pow(1 - phase, 3);
        var radius = (4 + 11 * eased) * scale;
        var half = 1.2 * scale;
        var strength = 0.85 * (1 - phase);
        if (strength <= 0) return result;
        var accent = Accent(background);
        var reach = (int)Math.Ceiling(radius + half + 1);
        for (var y = Math.Max(0, image.TipY - reach); y < Math.Min(image.Height, image.TipY + reach); y++)
        {
            for (var x = Math.Max(0, image.TipX - reach); x < Math.Min(image.Width, image.TipX + reach); x++)
            {
                var distance = Math.Sqrt(Math.Pow(x + 0.5 - image.TipX, 2) + Math.Pow(y + 0.5 - image.TipY, 2));
                var coverage = Math.Clamp(half + 0.5 - Math.Abs(distance - radius), 0, 1);
                if (coverage <= 0) continue;
                Under(result, (y * image.Width + x) * 4, accent, strength * coverage);
            }
        }

        return result;
    }

    /// <summary>
    /// The arrow: straight edges joined by quadratic corners, flattened once. The tip corner is the
    /// sharpest so the click point stays exact; the tail and wings are soft.
    /// </summary>
    private static (double X, double Y)[] Outline()
    {
        var points = new List<(double X, double Y)>();
        void Line(double x, double y) => points.Add((x, y));
        void Curve(double cx, double cy, double x, double y)
        {
            var (sx, sy) = points[^1];
            for (var step = 1; step <= 8; step++)
            {
                var t = step / 8.0;
                points.Add((
                    (1 - t) * (1 - t) * sx + 2 * (1 - t) * t * cx + t * t * x,
                    (1 - t) * (1 - t) * sy + 2 * (1 - t) * t * cy + t * t * y));
            }
        }

        Line(0, 1.6);
        Line(0, 25.6);
        Curve(0, 28.6, 2.6, 27);
        Line(8, 22.1);
        Line(12.2, 31.1);
        Curve(13, 32.6, 14.6, 31.9);
        Line(17.4, 30.6);
        Curve(19, 29.8, 18.2, 28.3);
        Line(14.2, 19.6);
        Line(21, 19.6);
        Curve(24, 19.6, 21.8, 17.4);
        Line(2.8, 0.2);
        Curve(0, -2, 0, 1.6);
        return points.ToArray();
    }

    /// <summary>Signed distance to the arrow in its units: negative inside.</summary>
    private static double ArrowDistance(double x, double y)
    {
        // Far from the arrow only the sign and a lower bound matter.
        if (x < -12 || y < -12 || x > 36 || y > 45) return 12;
        var inside = false;
        var nearest = double.MaxValue;
        for (int index = 0, previous = Arrow.Length - 1; index < Arrow.Length; previous = index++)
        {
            var (x1, y1) = Arrow[index];
            var (x2, y2) = Arrow[previous];
            if ((y1 > y) != (y2 > y) && x < (x2 - x1) * (y - y1) / (y2 - y1) + x1) inside = !inside;
            nearest = Math.Min(nearest, SegmentDistance(x, y, Arrow[previous], Arrow[index]));
        }

        return inside ? -nearest : nearest;
    }

    private static double SegmentDistance(double x, double y, (double X, double Y) a, (double X, double Y) b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        var length = dx * dx + dy * dy;
        var t = length == 0 ? 0 : Math.Clamp(((x - a.X) * dx + (y - a.Y) * dy) / length, 0, 1);
        return Math.Sqrt(Math.Pow(x - (a.X + t * dx), 2) + Math.Pow(y - (a.Y + t * dy), 2));
    }

    /// <summary>Signed distance to a rounded box whose top-left corner is the origin: negative inside.</summary>
    private static double RoundedBoxDistance(double x, double y, double width, double height, double radius)
    {
        var qx = Math.Abs(x - width / 2) - (width / 2 - radius);
        var qy = Math.Abs(y - height / 2) - (height / 2 - radius);
        return Math.Sqrt(Math.Pow(Math.Max(qx, 0), 2) + Math.Pow(Math.Max(qy, 0), 2)) + Math.Min(Math.Max(qx, qy), 0) - radius;
    }

    /// <summary>How much of a pixel a shape covers, from the pixel centre's signed distance.</summary>
    private static double Coverage(double distance) => Math.Clamp(0.5 - distance, 0, 1);

    /// <summary>A soft shadow edge: full inside, fading smoothly to nothing <paramref name="blur"/> outside.</summary>
    private static double Falloff(double distance, double blur)
    {
        if (distance <= 0) return 1;
        if (distance >= blur) return 0;
        var t = 1 - distance / blur;
        return t * t * (3 - 2 * t);
    }

    /// <summary>Composites a colour over a premultiplied pixel.</summary>
    private static void Over(byte[] pixels, int offset, (byte R, byte G, byte B) color, double alpha)
    {
        if (alpha <= 0) return;
        alpha = Math.Min(1, alpha);
        var keep = 1 - alpha;
        pixels[offset] = (byte)Math.Round(color.B * alpha + pixels[offset] * keep);
        pixels[offset + 1] = (byte)Math.Round(color.G * alpha + pixels[offset + 1] * keep);
        pixels[offset + 2] = (byte)Math.Round(color.R * alpha + pixels[offset + 2] * keep);
        pixels[offset + 3] = (byte)Math.Round(255 * alpha + pixels[offset + 3] * keep);
    }

    /// <summary>Composites a colour beneath a premultiplied pixel.</summary>
    private static void Under(byte[] pixels, int offset, (byte R, byte G, byte B) color, double alpha)
    {
        var room = (255 - pixels[offset + 3]) / 255.0 * Math.Min(1, alpha);
        if (room <= 0) return;
        pixels[offset] = (byte)Math.Round(pixels[offset] + color.B * room);
        pixels[offset + 1] = (byte)Math.Round(pixels[offset + 1] + color.G * room);
        pixels[offset + 2] = (byte)Math.Round(pixels[offset + 2] + color.R * room);
        pixels[offset + 3] = (byte)Math.Round(pixels[offset + 3] + 255 * room);
    }
}
