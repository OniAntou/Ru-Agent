using System;
using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace RuApp.Services;

/// <summary>
/// Grows a menu or picker out of the point that was pressed to open it. A presenter
/// opts in through its style; without a nearby press (keyboard, submenu) it grows
/// from its own top-left corner.
/// </summary>
public static class MenuMotion
{
    public const double OpenMilliseconds = 180;
    private const float FromScale = 0.92f;
    private const double PressReach = 96;
    private static Point? _press;

    public static readonly DependencyProperty GrowsFromPressProperty = DependencyProperty.RegisterAttached(
        "GrowsFromPress", typeof(bool), typeof(MenuMotion), new PropertyMetadata(false, OnGrowsFromPressChanged));

    public static bool GetGrowsFromPress(DependencyObject element) => (bool)element.GetValue(GrowsFromPressProperty);

    public static void SetGrowsFromPress(DependencyObject element, bool value) => element.SetValue(GrowsFromPressProperty, value);

    /// <summary>Remembers where the shell was last pressed, in window coordinates.</summary>
    public static void RecordPress(Point position) => _press = position;

    private static void OnGrowsFromPressChanged(DependencyObject element, DependencyPropertyChangedEventArgs change)
    {
        if (element is not FrameworkElement presenter) return;
        presenter.Loaded -= Grow;
        if (change.NewValue is true) presenter.Loaded += Grow;
    }

    private static void Grow(object sender, RoutedEventArgs e)
    {
        var presenter = (FrameworkElement)sender;
        if (!UiTiming.AnimationsEnabled) return;

        try
        {
            var corner = presenter.TransformToVisual(null).TransformPoint(default);
            presenter.CenterPoint = Origin(_press, corner, presenter.ActualWidth, presenter.ActualHeight);

            // UIElement animations, not the hand-out visual: the flyout shadow uses
            // UIElement.Translation, and the two cannot be mixed on one element.
            var compositor = CompositionTarget.GetCompositorForCurrentThread();
            var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 1f), new Vector2(0.3f, 1f));
            var duration = TimeSpan.FromMilliseconds(OpenMilliseconds);

            var scale = compositor.CreateVector3KeyFrameAnimation();
            scale.Target = "Scale";
            scale.InsertKeyFrame(0f, new Vector3(FromScale, FromScale, 1f));
            scale.InsertKeyFrame(1f, Vector3.One, ease);
            scale.Duration = duration;

            var fade = compositor.CreateScalarKeyFrameAnimation();
            fade.Target = "Opacity";
            fade.InsertKeyFrame(0f, 0f);
            fade.InsertKeyFrame(1f, 1f, ease);
            fade.Duration = duration;

            presenter.StartAnimation(scale);
            presenter.StartAnimation(fade);
        }
        catch (Exception error)
        {
            GuiDiagnosticWriter.AppendTraceLine($"[MenuMotion] open failed: {error.Message}");
        }
    }

    /// <summary>The point of the menu nearest to the press, in the menu's own coordinates.</summary>
    internal static Vector3 Origin(Point? press, Point corner, double width, double height)
    {
        if (press is not { } point) return Vector3.Zero;
        var x = Math.Clamp(point.X - corner.X, 0, Math.Max(0, width));
        var y = Math.Clamp(point.Y - corner.Y, 0, Math.Max(0, height));
        var away = Math.Max(Math.Abs(point.X - corner.X - x), Math.Abs(point.Y - corner.Y - y));
        return away > PressReach ? Vector3.Zero : new Vector3((float)x, (float)y, 0f);
    }
}
