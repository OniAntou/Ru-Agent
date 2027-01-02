using System;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RuApp.Services;

namespace RuApp.Controls;

/// <summary>
/// The Nebula theme's moving sky, under the whole window. The shell says where the chat area
/// and greeting are, or that no sky is wanted; the sky then fades in or out and reports how
/// present it is so the panels above can thin to match. Animations off shows a still sky with
/// no meteors. A machine without a usable GPU path keeps the plain theme.
/// </summary>
public sealed class NebulaSky : Grid, IDisposable
{
    private const double FrameSeconds = 1.0 / 30;
    private const double CloudSeconds = 1.0 / 8;
    private const double FadeSeconds = 0.35;
    private const float CloudSpeed = 0.065f;
    private const float CloudSpan = 40; // the clouds drift this far, then drift back

    private readonly SwapChainPanel _panel = new();
    private readonly NebulaMeteors _meteors = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private NebulaRenderer? _renderer;
    private NebulaRenderer.Shaders? _shaders;
    private double _lastFrame, _lastClouds, _motion;
    private bool _running, _compiling, _failed, _disposed;
    private bool _windowVisible = true;

    public NebulaSky()
    {
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;
        Opacity = 0;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAccessibilityView(this, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        Children.Add(_panel);
        SizeChanged += (_, _) => Refresh();
    }

    /// <summary>Reads the layout to draw, or null when no sky is wanted.</summary>
    internal Func<NebulaLayout?>? LayoutProvider { get; set; }

    internal Func<Windows.UI.Color>? CanvasProvider { get; set; }

    /// <summary>From 0 (no sky) to 1 (fully shown).</summary>
    public double Presence { get; private set; }

    public event EventHandler? PresenceChanged;

    public void SetWindowVisible(bool visible)
    {
        _windowVisible = visible;
        Refresh();
    }

    /// <summary>Re-reads the layout and starts drawing if a sky is wanted.</summary>
    public void Refresh()
    {
        if (_disposed)
        {
            Stop();
            return;
        }

        if (!_windowVisible)
        {
            Release();
            return;
        }

        var wanted = !_failed && LayoutProvider?.Invoke() is not null;
        if (!wanted && Presence <= 0)
        {
            Release();
            return;
        }

        Visibility = Visibility.Visible;
        if (_shaders is null)
        {
            Compile();
            return;
        }

        // A still sky that is no longer wanted goes at once; a moving one fades out in the loop.
        if (!wanted && !UiTiming.AnimationsEnabled)
        {
            Release();
            return;
        }

        if (_running) return;
        _running = true;
        _lastFrame = _clock.Elapsed.TotalSeconds - FrameSeconds;
        CompositionTarget.Rendering += OnRendering;
    }

    private async void Compile()
    {
        if (_compiling) return;
        _compiling = true;
        try
        {
            _shaders = await NebulaRenderer.CompileAsync();
        }
        catch (Exception error)
        {
            Fail(error);
        }
        finally
        {
            _compiling = false;
        }

        Refresh();
    }

    private void OnRendering(object? sender, object e)
    {
        if (!UiTiming.AnimationsEnabled)
        {
            // One still frame without meteors, as soon as there is a layout to draw into.
            if (LayoutProvider?.Invoke() is null) Release();
            else if (Draw(still: true))
            {
                SetPresence(1);
                Stop();
            }

            return;
        }

        var now = _clock.Elapsed.TotalSeconds;
        var elapsed = now - _lastFrame;
        // A little early beats a whole composition frame late.
        if (elapsed < FrameSeconds - 0.004) return;
        _lastFrame = now;
        var step = (float)Math.Min(elapsed, 0.1);

        var wanted = LayoutProvider?.Invoke() is not null;
        if (wanted)
        {
            if (!Draw(still: false, step)) return;
            SetPresence(Math.Min(1, Presence + step / FadeSeconds));
        }
        else
        {
            SetPresence(Math.Max(0, Presence - step / FadeSeconds));
            if (Presence <= 0) Release();
        }
    }

    /// <summary>Draws one frame. False when the panel is not ready or the GPU path failed.</summary>
    private bool Draw(bool still, float step = 0)
    {
        if (_shaders is null || LayoutProvider?.Invoke() is not { } layout) return false;
        var scale = (float)(XamlRoot?.RasterizationScale ?? 1.0);
        var width = (int)Math.Round(ActualWidth * scale);
        var height = (int)Math.Round(ActualHeight * scale);
        if (width < 64 || height < 64 || !_panel.IsLoaded) return false;

        try
        {
            _renderer ??= new NebulaRenderer(_panel, _shaders, width, height);
            var canvas = CanvasProvider?.Invoke() ?? Microsoft.UI.Colors.Black;
            var resized = _renderer.Resize(width, height, scale, layout,
                new Vector4(canvas.R / 255f, canvas.G / 255f, canvas.B / 255f, 1));

            _motion += step;
            if (still || resized || _motion - _lastClouds >= CloudSeconds)
            {
                _lastClouds = _motion;
                _renderer.DrawClouds(PingPong((float)_motion * CloudSpeed, CloudSpan));
            }

            if (!still)
            {
                _meteors.Fit(layout.Origin, layout.Area);
                _meteors.Step(step);
            }

            _renderer.Present(still ? null : _meteors, layout.Calm);
            return true;
        }
        catch (Exception error) when (error is COMException or SharpGen.Runtime.SharpGenException or InvalidOperationException or InvalidCastException)
        {
            Fail(error);
            return false;
        }
    }

    internal static float PingPong(float value, float span)
    {
        var folded = value % (2 * span);
        return folded <= span ? folded : 2 * span - folded;
    }

    private void SetPresence(double presence)
    {
        if (presence == Presence) return;
        Presence = presence;
        Opacity = presence;
        PresenceChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Fail(Exception error)
    {
        // Remote session or driver trouble: the theme keeps its plain canvas for this launch.
        _failed = true;
        GuiDiagnosticWriter.AppendTraceLine($"[Nebula] Sky unavailable: {error.GetType().Name} 0x{error.HResult:X8}");
        Release();
    }

    private void Stop()
    {
        if (!_running) return;
        _running = false;
        CompositionTarget.Rendering -= OnRendering;
    }

    /// <summary>Stops drawing and frees the GPU objects; a theme that is not Nebula costs nothing.</summary>
    private void Release()
    {
        Stop();
        _renderer?.Dispose();
        _renderer = null;
        Visibility = Visibility.Collapsed;
        SetPresence(0);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        PresenceChanged = null;
        Release();
    }
}
