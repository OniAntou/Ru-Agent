using System.Globalization;

namespace RuApp.Services;

/// <summary>
/// Compact ages for sidebar rows: "just now" under a minute, then "30m",
/// "1h", "1d", and total days past a year ("365d", "1305d"). No absolute
/// date or clock time is shown.
/// </summary>
public static class SessionTimeFormatter
{
    public static string Format(string updatedAt, DateTimeOffset now, string fallback = "")
    {
        if (!DateTimeOffset.TryParse(updatedAt, out var updated))
        {
            return fallback;
        }

        var elapsed = now - updated;
        if (elapsed < TimeSpan.Zero)
        {
            // A clock skewed ahead of the Host must not produce a negative age.
            elapsed = TimeSpan.Zero;
        }

        if (elapsed < TimeSpan.FromMinutes(1))
        {
            return "just now";
        }

        if (elapsed < TimeSpan.FromHours(1))
        {
            return ((int)elapsed.TotalMinutes).ToString(CultureInfo.InvariantCulture) + "m";
        }

        if (elapsed < TimeSpan.FromDays(1))
        {
            return ((int)elapsed.TotalHours).ToString(CultureInfo.InvariantCulture) + "h";
        }

        return ((int)elapsed.TotalDays).ToString(CultureInfo.InvariantCulture) + "d";
    }

    /// <summary>
    /// How long a run took, at the precision the number actually carries: seconds under
    /// a minute, then minutes, then hours and minutes.
    /// </summary>
    /// <param name="duration">The measured span, or null when it was never measured.</param>
    /// <returns>
    /// A compact duration, or an empty string. An unreported duration is not zero
    /// seconds and must not be rendered as one.
    /// </returns>
    public static string FormatDuration(TimeSpan? duration)
    {
        if (duration is not { } span || span < TimeSpan.Zero)
        {
            return string.Empty;
        }

        if (span.TotalSeconds < 60)
        {
            return $"{(int)span.TotalSeconds}s";
        }

        if (span.TotalMinutes < 60)
        {
            return $"{(int)span.TotalMinutes}m";
        }

        return $"{(int)span.TotalHours}h {span.Minutes}m";
    }
}
