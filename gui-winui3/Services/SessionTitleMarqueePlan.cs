namespace RuApp.Services;

internal readonly record struct SessionTitleMarqueeKeyFrame(double Seconds, double OffsetX);

/// <summary>
/// Geometry and timing for a hovered sidebar title that is wider than its slot.
/// Kept free of XAML so the hover speed, end holds and loop can be verified
/// without a window; <c>MainWindow.SessionTitleMarquee</c> turns these frames into
/// a storyboard and owns the element lifecycle.
/// </summary>
internal static class SessionTitleMarqueePlan
{
    public const double HoverDelayMilliseconds = 300;
    public const double ScrollPixelsPerSecond = 62;
    public const double MinimumScrollSeconds = 0.55;
    public const double MaximumScrollSeconds = 3.8;
    public const double EndHoldSeconds = 1.1;
    public const double StartHoldSeconds = 0.7;
    public const double OverflowTolerancePixels = 0.5;

    public static bool NeedsScroll(double measuredWidth, double viewportWidth) =>
        double.IsFinite(measuredWidth) && double.IsFinite(viewportWidth)
        && measuredWidth - viewportWidth > OverflowTolerancePixels;

    public static IReadOnlyList<SessionTitleMarqueeKeyFrame> KeyFrames(double overflow)
    {
        if (!double.IsFinite(overflow) || overflow <= 0) return Array.Empty<SessionTitleMarqueeKeyFrame>();
        double scroll = Math.Clamp(overflow / ScrollPixelsPerSecond, MinimumScrollSeconds, MaximumScrollSeconds);
        double end = scroll;
        double endHold = scroll + EndHoldSeconds;
        double returned = endHold + scroll;
        double cycle = returned + StartHoldSeconds;
        return
        [
            new(0, 0),
            new(end, -overflow),
            new(endHold, -overflow),
            new(returned, 0),
            new(cycle, 0),
        ];
    }
}
