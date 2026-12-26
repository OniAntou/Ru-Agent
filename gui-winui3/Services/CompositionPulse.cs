using System;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;

namespace RuApp.Services;

/// <summary>
/// A small composition-only opacity pulse for running indicators. It runs on the
/// composition thread, so no UI-thread timer or gradient-brush repaint is needed.
/// </summary>
public static class CompositionPulse
{
    public const float DefaultLowOpacity = 0.45f;

    public static void Start(UIElement element, TimeSpan period, float lowOpacity = DefaultLowOpacity)
    {
        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(element);
            var compositor = visual.Compositor;
            var pulse = compositor.CreateScalarKeyFrameAnimation();
            var ease = compositor.CreateCubicBezierEasingFunction(
                new System.Numerics.Vector2(0.4f, 0f),
                new System.Numerics.Vector2(0.6f, 1f));
            pulse.InsertKeyFrame(0f, 1f);
            pulse.InsertKeyFrame(0.5f, lowOpacity, ease);
            pulse.InsertKeyFrame(1f, 1f);
            pulse.Duration = period > TimeSpan.Zero ? period : TimeSpan.FromSeconds(1);
            pulse.IterationBehavior = AnimationIterationBehavior.Forever;
            visual.StartAnimation("Opacity", pulse);
        }
        catch (Exception error)
        {
            GuiDiagnosticWriter.AppendTraceLine($"[Pulse] start failed: {error.GetType().Name}");
        }
    }

    public static void Stop(UIElement element)
    {
        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(element);
            visual.StopAnimation("Opacity");
            visual.Opacity = 1f;
        }
        catch (Exception error)
        {
            GuiDiagnosticWriter.AppendTraceLine($"[Pulse] stop failed: {error.GetType().Name}");
        }
    }
}
