namespace RuAgent.Broker.Tools.Computer;

/// <summary>
/// Ru's glowing border around the window computer use works in (ADR 0073): the user sees at a
/// glance which window Ru is controlling. Like the agent cursor it is shown only, never hit-tested
/// and never captured, so it cannot receive input, cover a target or appear in a screenshot.
/// Calls never block.
/// </summary>
public interface IAgentBorder
{
    /// <summary>
    /// Lights the border around a top-level window, in the colour of the mode Ru acts in. A border
    /// that is already lit moves to the window; one that was dark plays its entrance.
    /// </summary>
    void Show(nint window, bool background);

    /// <summary>Fades the border out.</summary>
    void Hide();

    /// <summary>Gets the first border ready in the background, so it appears without delay.</summary>
    void Prepare()
    {
    }
}

public static class AgentBorder
{
    /// <summary>No border: tests and hosts without a desktop.</summary>
    public static IAgentBorder None { get; } = new NoBorder();

    /// <summary>How long a border stays lit after the last action in its window, then fades.</summary>
    public static readonly TimeSpan Hold = TimeSpan.FromSeconds(60);

    /// <summary>Seconds the entrance lasts; the shader settles at the same time.</summary>
    public const double EntranceSeconds = 2;

    /// <summary>Milliseconds the border takes to fade out.</summary>
    public const double FadeMilliseconds = 1000;

    /// <summary>The border is drawn only around a window at least this many logical pixels on each side.</summary>
    public const double MinimumEdge = 80;

    /// <summary>
    /// Logical depth of the drawn band along each edge. The entrance pulse reaches this deep; the
    /// settled glow fades out well before it, so the window's middle is never drawn.
    /// </summary>
    public const double Band = 96;

    private sealed class NoBorder : IAgentBorder
    {
        public void Show(nint window, bool background)
        {
        }

        public void Hide()
        {
        }
    }

    /// <summary>
    /// The border's three colour stops, darkest to lightest, after the shape of DSH's cobalt ramp:
    /// the middle stop is Ru's accent for the mode (violet in foreground, teal in background).
    /// </summary>
    public static (Rgb Base, Rgb Mid, Rgb Accent) Palette(bool background) => background
        ? (new Rgb(13, 148, 136), new Rgb(20, 184, 166), new Rgb(94, 234, 212))
        : (new Rgb(88, 58, 222), new Rgb(124, 92, 255), new Rgb(172, 152, 255));

    /// <summary>
    /// The strips of a <paramref name="width"/> by <paramref name="height"/> window that the border
    /// draws, in device pixels relative to the window: top, bottom, left and right bands
    /// <paramref name="band"/> pixels deep, or the whole window when it is too small to have an
    /// empty middle.
    /// </summary>
    public static IReadOnlyList<Strip> Strips(int width, int height, int band)
    {
        if (width <= 0 || height <= 0) return [];
        if (width < 2 * band || height < 2 * band) return [new Strip(0, 0, width, height)];
        var strips = new List<Strip>(4)
        {
            new(0, 0, width, band),
            new(0, height - band, width, band),
        };
        if (height > 2 * band)
        {
            strips.Add(new Strip(0, band, band, height - 2 * band));
            strips.Add(new Strip(width - band, band, band, height - 2 * band));
        }

        return strips;
    }

    public readonly record struct Rgb(byte R, byte G, byte B);

    public readonly record struct Strip(int X, int Y, int Width, int Height);
}
