using System;
using System.Collections.Generic;

namespace RuApp.Services;

public readonly record struct ShimmerGradientStop(float Offset, Windows.UI.Color Color);

/// <summary>
/// WinUI-free geometry and palette plan for the Composition shimmer prototype.
/// It keeps the existing aurora palette, sweep period and beam width semantics.
/// </summary>
public static class AgentShimmerPlan
{
    public const double SweepTravel = 1.7;
    public const double BeamRadius = AgentActivityPalette.BeamRadius;
    public const double ThinkingSweepSpan = 360;
    public const int StopCount = 17;

    public static TimeSpan Period => TimeSpan.FromSeconds(UiTiming.ActivityWavePeriodSeconds);

    public static IReadOnlyList<ShimmerGradientStop> Stops(Windows.UI.Color baseColor)
    {
        var stops = new List<ShimmerGradientStop>(StopCount);
        for (int index = 0; index < StopCount; index++)
        {
            float offset = index / (float)(StopCount - 1);
            double distance = (offset - 0.5) * SweepTravel;
            stops.Add(new ShimmerGradientStop(offset, AgentActivityPalette.SampleAuroraColor(distance, 0, baseColor)));
        }
        return stops;
    }

    /// <summary>Gradient start/end vector at phase 0..1 for one unit of sweep width.</summary>
    public static (float StartX, float EndX, float Y) GradientVector(double phase, double unitWidth, bool relative)
    {
        double span = SweepTravel * unitWidth;
        double center = (-BeamRadius + SweepTravel * phase) * unitWidth;
        return ((float)(center - span / 2), (float)(center + span / 2), relative ? 0.5f : 0f);
    }

    /// <summary>Full beam width in pixels for the fixed-span thinking layer.</summary>
    public static double BeamWidth(double span) => BeamRadius * 2 * span;
}
