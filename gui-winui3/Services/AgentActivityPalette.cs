namespace RuApp.Services;

/// <summary>
/// Pure Color-Wave palette extracted from ChatView (slice 2).
/// No UI, no I/O. Business logic unchanged.
/// </summary>
public static class AgentActivityPalette
{
    public const double BeamRadius = 0.40;
    public const double TintBlend = 0.80;

    public static Windows.UI.Color SampleSidebarAuroraColor(double u, double center, Windows.UI.Color baseColor)
    {
        var wave = SampleAuroraColor(u, center, baseColor);
        // Keep the sidebar wave gentle over light backgrounds so dark session names stay crisp.
        return baseColor.R + baseColor.G + baseColor.B < 384 ? LerpColor(baseColor, wave, 0.5) : wave;
    }

    public static Windows.UI.Color SampleAuroraColor(double u, double center, Windows.UI.Color baseColor)
    {
        double dist = Math.Abs(u - center);
        if (dist >= BeamRadius)
        {
            return baseColor;
        }

        // Smooth bell-shaped intensity around the beam center
        double intensity = (1.0 - Math.Cos((1.0 - dist / BeamRadius) * Math.PI)) / 2.0;

        // Calm Silver palette, adapted to theme luminance:
        // Dark theme (light ink): soft silver halo (#CBD5E1) -> luminous white peak (#F8FAFC)
        // Light theme (dark ink): cool slate halo (#475569) -> crisp ink peak (#0F172A)
        bool isDarkInk = baseColor.R + baseColor.G + baseColor.B < 384;
        var edge = isDarkInk
            ? Windows.UI.Color.FromArgb(255, 71, 85, 105)
            : Windows.UI.Color.FromArgb(255, 203, 213, 225);
        var peak = isDarkInk
            ? Windows.UI.Color.FromArgb(255, 15, 23, 42)
            : Windows.UI.Color.FromArgb(255, 248, 250, 252);

        double t = dist / BeamRadius;
        var tint = LerpColor(peak, edge, t);
        return LerpColor(baseColor, tint, intensity * TintBlend);
    }

    public static Windows.UI.Color LerpColor(Windows.UI.Color from, Windows.UI.Color to, double progress)
    {
        double smooth = (1.0 - Math.Cos(progress * Math.PI)) / 2.0;
        byte r = (byte)(from.R + (to.R - from.R) * smooth);
        byte g = (byte)(from.G + (to.G - from.G) * smooth);
        byte b = (byte)(from.B + (to.B - from.B) * smooth);
        return Windows.UI.Color.FromArgb(255, r, g, b);
    }
}
