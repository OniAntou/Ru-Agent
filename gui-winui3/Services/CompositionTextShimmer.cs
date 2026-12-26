using System;
using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;

namespace RuApp.Services;

/// <summary>
/// Prototype Composition shimmer for one activity-row label: a translating linear
/// gradient is masked by the TextBlock's rendered glyphs through a VisualSurface,
/// so the sweep runs without a UI-thread timer. The legacy timer/brush path remains
/// in ChatView.AgentFeed as the fallback until this is visually accepted.
/// </summary>
public sealed class CompositionTextShimmer : IDisposable
{
    private readonly TextBlock _text;
    private readonly FrameworkElement _host;
    private readonly Compositor _compositor;
    private readonly CompositionLinearGradientBrush _gradient;
    private readonly CompositionVisualSurface _surface;
    private readonly CompositionSurfaceBrush _surfaceBrush;
    private readonly CompositionMaskBrush _mask;
    private readonly SpriteVisual _sprite;
    private readonly List<CompositionColorGradientStop> _colorStops = new();
    private readonly double _unitWidth;
    private readonly bool _relative;
    private XamlRoot? _root;
    private Vector2 _lastSize = new(-1, -1);
    private Vector2 _lastOffset = new(float.NaN, float.NaN);
    private bool _disposed;

    private CompositionTextShimmer(TextBlock text, FrameworkElement host, bool fixedSpan)
    {
        _text = text;
        _host = host;
        _relative = !fixedSpan;
        _unitWidth = fixedSpan ? AgentShimmerPlan.ThinkingSweepSpan : 1.0;
        var visual = ElementCompositionPreview.GetElementVisual(text);
        _compositor = visual.Compositor;

        _gradient = _compositor.CreateLinearGradientBrush();
        _gradient.MappingMode = _relative ? CompositionMappingMode.Relative : CompositionMappingMode.Absolute;
        _gradient.ExtendMode = CompositionGradientExtendMode.Clamp;
        var baseColor = ResolveBaseColor();
        foreach (var stop in AgentShimmerPlan.Stops(baseColor))
        {
            var compositionStop = _compositor.CreateColorGradientStop(stop.Offset, stop.Color);
            _colorStops.Add(compositionStop);
            _gradient.ColorStops.Append(compositionStop);
        }

        var (start0, end0, y) = AgentShimmerPlan.GradientVector(0, _unitWidth, _relative);
        var (start1, end1, _) = AgentShimmerPlan.GradientVector(1, _unitWidth, _relative);
        _gradient.StartPoint = new Vector2(start0, y);
        _gradient.EndPoint = new Vector2(end0, y);
        AnimateGradientPoint("StartPoint", start0, start1, y);
        AnimateGradientPoint("EndPoint", end0, end1, y);

        _surface = _compositor.CreateVisualSurface();
        _surface.SourceVisual = visual;
        _surface.SourceOffset = Vector2.Zero;
        _surfaceBrush = _compositor.CreateSurfaceBrush(_surface);
        _surfaceBrush.Stretch = CompositionStretch.Fill;
        _mask = _compositor.CreateMaskBrush();
        _mask.Source = _gradient;
        _mask.Mask = _surfaceBrush;
        _sprite = _compositor.CreateSpriteVisual();
        _sprite.Brush = _mask;
        ElementCompositionPreview.SetElementChildVisual(host, _sprite);

        text.Foreground = ResolveBaseBrush(baseColor);
        text.SizeChanged += OnTextSizeChanged;
        host.SizeChanged += OnHostSizeChanged;
        host.LayoutUpdated += OnHostLayoutUpdated;
        text.ActualThemeChanged += OnThemeChanged;
        _root = text.XamlRoot;
        if (_root is not null) _root.Changed += OnXamlRootChanged;
        UpdateBounds();
    }

    /// <summary>Starts the prototype for one activity label, or returns false for legacy fallback.</summary>
    public static bool TryStart(TextBlock text, out CompositionTextShimmer? shimmer)
    {
        shimmer = null;
        if (text.Parent is not FrameworkElement host || !text.IsLoaded) return false;
        try
        {
            shimmer = new CompositionTextShimmer(text, host, fixedSpan: false);
            return true;
        }
        catch (Exception error)
        {
            GuiDiagnosticWriter.AppendTraceLine($"[Shimmer] start failed: {error.GetType().Name}");
            shimmer?.Dispose();
            shimmer = null;
            return false;
        }
    }

    private void AnimateGradientPoint(string property, float x0, float x1, float y)
    {
        var animation = _compositor.CreateVector2KeyFrameAnimation();
        animation.InsertKeyFrame(0f, new Vector2(x0, y));
        animation.InsertKeyFrame(1f, new Vector2(x1, y));
        animation.Duration = AgentShimmerPlan.Period;
        animation.IterationBehavior = AnimationIterationBehavior.Forever;
        _gradient.StartAnimation(property, animation);
    }

    private void UpdateBounds()
    {
        if (_disposed) return;
        double width = _text.ActualWidth;
        double height = _text.ActualHeight;
        if (width <= 0 || height <= 0) return;
        Windows.Foundation.Point point;
        try
        {
            point = _text.TransformToVisual(_host).TransformPoint(new Windows.Foundation.Point(0, 0));
        }
        catch (ArgumentException)
        {
            return;
        }

        var size = new Vector2((float)width, (float)height);
        var offset = new Vector2((float)point.X, (float)point.Y);
        if (size != _lastSize)
        {
            _lastSize = size;
            _surface.SourceSize = size;
            _sprite.Size = size;
        }
        if (offset != _lastOffset)
        {
            _lastOffset = offset;
            _sprite.Offset = new Vector3(offset.X, offset.Y, 0f);
        }
    }

    private void ApplyTheme()
    {
        var baseColor = ResolveBaseColor();
        _text.Foreground = ResolveBaseBrush(baseColor);
        var stops = AgentShimmerPlan.Stops(baseColor);
        int count = Math.Min(_colorStops.Count, stops.Count);
        for (int index = 0; index < count; index++)
        {
            _colorStops[index].Color = stops[index].Color;
        }
    }

    private void OnTextSizeChanged(object sender, SizeChangedEventArgs e) => UpdateBounds();
    private void OnHostSizeChanged(object sender, SizeChangedEventArgs e) => UpdateBounds();
    private void OnHostLayoutUpdated(object? sender, object e) => UpdateBounds();
    private void OnThemeChanged(FrameworkElement sender, object args) => ApplyTheme();
    private void OnXamlRootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => UpdateBounds();

    private static Windows.UI.Color ResolveBaseColor()
    {
        var brush = Application.Current?.Resources.TryGetValue("RuMutedBrush", out var value) == true
            ? value as SolidColorBrush
            : null;
        return brush?.Color ?? Windows.UI.Color.FromArgb(255, 157, 163, 174);
    }

    private static Brush ResolveBaseBrush(Windows.UI.Color fallback) =>
        Application.Current?.Resources.TryGetValue("RuMutedBrush", out var value) == true && value is Brush brush
            ? brush
            : new SolidColorBrush(fallback);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            _text.SizeChanged -= OnTextSizeChanged;
            _host.SizeChanged -= OnHostSizeChanged;
            _host.LayoutUpdated -= OnHostLayoutUpdated;
            _text.ActualThemeChanged -= OnThemeChanged;
            if (_root is not null)
            {
                _root.Changed -= OnXamlRootChanged;
                _root = null;
            }

            _gradient.StopAnimation("StartPoint");
            _gradient.StopAnimation("EndPoint");
            ElementCompositionPreview.SetElementChildVisual(_host, null!);
            _sprite.Dispose();
            _mask.Dispose();
            _surfaceBrush.Dispose();
            _surface.Dispose();
            _gradient.Dispose();
        }
        catch (Exception error)
        {
            GuiDiagnosticWriter.AppendTraceLine($"[Shimmer] dispose failed: {error.GetType().Name}");
        }
    }
}
