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
/// Draws the agent cursor without an image library: an arrow with a white outline and a soft
/// shadow, a name tag, and the click ring, antialiased by 4x4 supersampling.
/// </summary>
public static class AgentCursorArt
{
    // Ru's accent: violet in foreground mode, where Ru holds the real pointer; teal in background mode.
    private static readonly (byte R, byte G, byte B) Foreground = (124, 92, 255);
    private static readonly (byte R, byte G, byte B) Background = (20, 184, 166);
    private static readonly (byte R, byte G, byte B) TagFill = (28, 25, 41);

    // The arrow in its own units, tip at the origin.
    private static readonly (double X, double Y)[] Arrow =
        [(0, 0), (0, 21), (5, 16), (8.5, 23.5), (11.6, 22.2), (8.2, 15), (15, 15)];

    private const double ArrowUnit = 1.25;
    private const double RingPadding = 22;

    public static (byte R, byte G, byte B) Accent(bool background) => background ? Background : Foreground;

    /// <summary>Renders the arrow and, when given, its name tag at <paramref name="scale"/> (1 is 96 DPI).</summary>
    public static AgentCursorImage Render(double scale, bool background, AgentCursorLabel? label)
    {
        scale = Math.Clamp(scale, 0.5, 4);
        var unit = ArrowUnit * scale;
        var pad = (int)Math.Ceiling(RingPadding * scale);
        var outline = 1.6 * scale;
        var arrowRight = 15 * unit + outline;
        var arrowBottom = 23.5 * unit + outline;
        int tagLeft = 0, tagTop = 0, tagWidth = 0, tagHeight = 0;
        if (label is not null)
        {
            tagLeft = (int)Math.Round(13 * unit);
            tagTop = (int)Math.Round(19 * unit);
            tagHeight = label.Height + (int)Math.Round(6 * scale);
            tagWidth = label.Width + (int)Math.Round(16 * scale);
        }

        var width = pad + (int)Math.Ceiling(Math.Max(arrowRight, tagLeft + tagWidth) + 3 * scale) + pad / 2;
        var height = pad + (int)Math.Ceiling(Math.Max(arrowBottom, tagTop + tagHeight) + 4 * scale) + pad / 2;
        var pixels = new byte[width * height * 4];
        var accent = Accent(background);
        var shadowX = 1.2 * scale;
        var shadowY = 2.2 * scale;
        var tagRadius = tagHeight / 2.0;
        for (var py = 0; py < height; py++)
        {
            for (var px = 0; px < width; px++)
            {
                double shadow = 0, outer = 0, fill = 0, tag = 0;
                for (var sy = 0; sy < 4; sy++)
                {
                    for (var sx = 0; sx < 4; sx++)
                    {
                        var x = px - pad + (sx + 0.5) / 4;
                        var y = py - pad + (sy + 0.5) / 4;
                        if (InArrow((x - shadowX) / unit, (y - shadowY) / unit, outline / unit)) shadow++;
                        if (InArrow(x / unit, y / unit, outline / unit)) outer++;
                        if (InArrow(x / unit, y / unit, 0)) fill++;
                        if (label is not null && InRoundedRect(x - tagLeft, y - tagTop, tagWidth, tagHeight, tagRadius)) tag++;
                    }
                }

                var offset = (py * width + px) * 4;
                // Back to front: shadow, tag, white outline, accent fill.
                Over(pixels, offset, (0, 0, 0), 0.30 * shadow / 16);
                Over(pixels, offset, TagFill, 0.92 * tag / 16);
                Over(pixels, offset, (255, 255, 255), outer / 16);
                Over(pixels, offset, accent, fill / 16);
            }
        }

        if (label is not null)
        {
            // The text is centred on the tag.
            var textLeft = pad + tagLeft + (tagWidth - label.Width) / 2;
            var textTop = pad + tagTop + (tagHeight - label.Height) / 2;
            for (var row = 0; row < label.Height; row++)
            {
                for (var column = 0; column < label.Width; column++)
                {
                    var alpha = label.Alpha[row * label.Width + column];
                    if (alpha == 0) continue;
                    var x = textLeft + column;
                    var y = textTop + row;
                    if (x < 0 || y < 0 || x >= width || y >= height) continue;
                    Over(pixels, (y * width + x) * 4, (255, 255, 255), alpha / 255.0);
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
        var radius = (5 + 15 * eased) * scale;
        var half = 1.4 * scale;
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

    /// <summary>True inside the arrow grown by <paramref name="grow"/> units.</summary>
    private static bool InArrow(double x, double y, double grow)
    {
        if (x < -grow - 1 || y < -grow - 1 || x > 16 + grow || y > 25 + grow) return false;
        var inside = false;
        for (int index = 0, previous = Arrow.Length - 1; index < Arrow.Length; previous = index++)
        {
            var (x1, y1) = Arrow[index];
            var (x2, y2) = Arrow[previous];
            if ((y1 > y) != (y2 > y) && x < (x2 - x1) * (y - y1) / (y2 - y1) + x1) inside = !inside;
        }

        if (inside || grow <= 0) return inside;
        for (int index = 0, previous = Arrow.Length - 1; index < Arrow.Length; previous = index++)
        {
            if (SegmentDistance(x, y, Arrow[previous], Arrow[index]) <= grow) return true;
        }

        return false;
    }

    private static double SegmentDistance(double x, double y, (double X, double Y) a, (double X, double Y) b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        var t = Math.Clamp(((x - a.X) * dx + (y - a.Y) * dy) / (dx * dx + dy * dy), 0, 1);
        return Math.Sqrt(Math.Pow(x - (a.X + t * dx), 2) + Math.Pow(y - (a.Y + t * dy), 2));
    }

    private static bool InRoundedRect(double x, double y, double width, double height, double radius)
    {
        if (x < 0 || y < 0 || x >= width || y >= height) return false;
        var cx = Math.Clamp(x, radius, width - radius);
        var cy = Math.Clamp(y, radius, height - radius);
        return Math.Pow(x - cx, 2) + Math.Pow(y - cy, 2) <= radius * radius;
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
