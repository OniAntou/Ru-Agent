using Windows.System;

namespace RuApp.Services;

/// <summary>Decides follow behaviour from one observed transcript viewport.</summary>
public static class ChatScrollPolicy
{
    /// <summary>Within this distance the viewport counts as resting on the bottom.</summary>
    public const double AtBottomTolerance = 1.0;

    public static bool IsConsistent(double offset, double maximum) =>
        double.IsFinite(offset) && double.IsFinite(maximum) && offset >= 0 && maximum >= 0 && offset <= maximum;

    public static bool IsAtBottom(double offset, double maximum) =>
        IsConsistent(offset, maximum) && maximum - offset <= AtBottomTolerance;

    /// <summary>
    /// Automatic following requires an explicit reader follow intent. Being close to
    /// the bottom is not enough: after a small upward scroll the reader stays parked
    /// until they actually return to the bottom.
    /// </summary>
    public static bool CanFollow(double offset, double maximum, bool following) =>
        following && IsConsistent(offset, maximum) && maximum > 0;

    public static bool FollowAfterViewChange(double offset, double maximum, bool following) =>
        !IsConsistent(offset, maximum) || maximum == 0 ? following : following || IsAtBottom(offset, maximum);

    public static double RestoreAnchorOffset(double offset, double currentY, double savedY, double maximum) =>
        Math.Clamp(offset + currentY - savedY, 0, maximum);

    /// <summary>
    /// One frame-rate independent exponential step toward the tail. The time constant
    /// makes the approach look identical at 60Hz, 120Hz or an uneven frame cadence.
    /// </summary>
    public static double AdvanceFollowOffset(double offset, double maximum, double elapsedSeconds, double tauSeconds)
    {
        if (!IsConsistent(offset, maximum) || maximum <= offset) return offset;
        if (!double.IsFinite(elapsedSeconds) || elapsedSeconds <= 0) return offset;
        if (!double.IsFinite(tauSeconds) || tauSeconds <= 0) return maximum;
        double factor = 1.0 - Math.Exp(-elapsedSeconds / tauSeconds);
        return Math.Min(maximum, offset + (maximum - offset) * factor);
    }

    /// <summary>Only keys that move the viewport away from the newest row stop following.</summary>
    public static bool StopsFollowOnKey(VirtualKey key) =>
        key is VirtualKey.Up or VirtualKey.PageUp or VirtualKey.Home;

    /// <summary>Wheel up scrolls away; wheel down at the bottom must keep following.</summary>
    public static bool StopsFollowOnWheelDelta(int delta) => delta > 0;
}
