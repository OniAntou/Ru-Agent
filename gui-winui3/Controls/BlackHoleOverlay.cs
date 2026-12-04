using System;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace RuApp.Controls;

/// <summary>
/// The New Chat easter egg. The window is snapshotted and handed to a GPU shader
/// (<see cref="BlackHoleShader"/>) that renders it as the sky behind a black hole: a speck
/// appears and bends the interface around itself, the camera falls toward it while the whole UI
/// spirals in and is swallowed and the accretion disk flares up, it throbs, collapses to a point,
/// goes still and dark, then blasts, and the window returns behind one slow shock front.
/// Purely visual: the real controls are untouched underneath, input is held off while it plays,
/// and it is skipped when Windows animations are off or the GPU path is unavailable.
/// </summary>
public sealed class BlackHoleOverlay : Grid
{
    // Timeline, in seconds. Slow and deliberate: one continuous fall, a held breath while the
    // disk dies down, a moment of black, then a blast that gives the window back behind its front.
    private const float FormedAt = 1.4f;
    private const float CriticalAt = 5.0f;  // the fall ends and the stillness begins
    private const float CollapseAt = 5.9f;  // the hole draws away to a point
    private const float BlackAt = 6.25f;    // nothing at all
    private const float ExplodeAt = 6.5f;
    private const float ShockSeconds = 2.0f;
    private const float Total = 9.0f;

    private const float TanHalf = 0.4663f; // tan(25°): a 50° vertical field of view
    private const float StartDistance = 1400f;
    private const float ApproachDistance = 240f;
    private const float ClosestDistance = 20f;
    private const float StillDistance = 19f; // the camera barely drifts during the stillness

    public BlackHoleOverlay()
    {
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAccessibilityView(this, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
    }

    public bool IsPlaying { get; private set; }

    /// <summary>Starts compiling the shaders early, so a burst of clicks finds them ready.</summary>
    public static void Prepare() => _ = BlackHoleRenderer.CompileAsync();

    public async Task PlayAsync(FrameworkElement scene)
    {
        if (IsPlaying || !new Windows.UI.ViewManagement.UISettings().AnimationsEnabled) return;
        IsPlaying = true;
        BlackHoleRenderer? renderer = null;
        try
        {
            // Let a New Chat navigation from the same burst settle before the window is captured.
            await Task.Delay(250);
            var shaders = await BlackHoleRenderer.CompileAsync();
            var capture = new RenderTargetBitmap();
            await capture.RenderAsync(scene);
            var snapshot = (await capture.GetPixelsAsync()).ToArray();
            if (capture.PixelWidth < 64 || capture.PixelHeight < 64) return;

            var scale = (float)(scene.XamlRoot?.RasterizationScale ?? 1.0);
            var width = Math.Max(64, (int)Math.Round(scene.ActualWidth * scale));
            var height = Math.Max(64, (int)Math.Round(scene.ActualHeight * scale));

            var panel = new SwapChainPanel();
            var loaded = new TaskCompletionSource();
            panel.Loaded += (_, _) => loaded.TrySetResult();
            Background = new SolidColorBrush(Colors.Transparent); // swallow clicks while it plays
            IsHitTestVisible = true;
            Visibility = Visibility.Visible;
            Children.Add(panel);
            await loaded.Task;

            renderer = new BlackHoleRenderer(panel, shaders, snapshot, capture.PixelWidth, capture.PixelHeight, width, height, scale, scale);
            await RunAsync(renderer);
        }
        catch (Exception error) when (error is COMException or SharpGen.Runtime.SharpGenException or InvalidOperationException)
        {
            // No GPU path (remote session, driver trouble): the easter egg simply does not play.
            RuApp.Services.GuiDiagnosticWriter.AppendTraceLine($"[BlackHole] Skipped: {error.GetType().Name} 0x{error.HResult:X8}");
        }
        finally
        {
            renderer?.Dispose();
            Children.Clear();
            Background = null;
            IsHitTestVisible = false;
            Visibility = Visibility.Collapsed;
            IsPlaying = false;
        }
    }

    /// <summary>Renders on every composition frame until the timeline ends.</summary>
    private Task RunAsync(BlackHoleRenderer renderer)
    {
        var done = new TaskCompletionSource();
        var clock = Stopwatch.StartNew();
        float phase = 0, wavePhase = 0, story = 0, last = 0;
        renderer.Render(Frame(renderer, 0, 0, 0));

        void OnFrame(object? sender, object e)
        {
            var now = (float)clock.Elapsed.TotalSeconds;
            var dt = Math.Min(now - last, 0.05f);
            last = now;
            story += dt;
            if (story >= Total)
            {
                done.TrySetResult();
                return;
            }

            // The disk spins up as the hole feeds, then almost stops for the stillness.
            var feeding = Smooth(0.3f, CriticalAt, story);
            var calm = 1 - 0.9f * Smooth(CriticalAt, CollapseAt, story);
            phase += dt * (0.8f + 2.0f * feeding) * calm;
            wavePhase += dt * (4 + 8 * feeding) * calm;
            try
            {
                renderer.Render(Frame(renderer, story, phase, wavePhase));
            }
            catch (Exception error)
            {
                done.TrySetException(error);
            }
        }

        var frames = 0;
        CompositionTarget.Rendering += OnFrame;
        CompositionTarget.Rendering += Count;
        return Finish();

        void Count(object? sender, object e) => frames++;

        async Task Finish()
        {
            try
            {
                await done.Task;
            }
            finally
            {
                CompositionTarget.Rendering -= OnFrame;
                CompositionTarget.Rendering -= Count;
                RuApp.Services.GuiDiagnosticWriter.AppendTraceLine(
                    $"[BlackHole] {frames / Math.Max(clock.Elapsed.TotalSeconds, 0.001):0} fps at {renderer.Width}x{renderer.Height}");
            }
        }
    }

    /// <summary>The whole effect as a function of time: camera, disk, suction, blast.</summary>
    private BlackHoleRenderer.Scene Frame(BlackHoleRenderer renderer, float t, float phase, float wavePhase)
    {
        var resolution = new Vector2(renderer.Width, renderer.Height);
        var dive = Dive(t);
        var cameraDistance = t switch
        {
            // A speck that hardly moves.
            < FormedAt => LogLerp(StartDistance, ApproachDistance, EaseInOut(t / FormedAt)),
            // One unbroken fall, only ever gaining speed.
            < CriticalAt => LogLerp(ApproachDistance, ClosestDistance, MathF.Pow((t - FormedAt) / (CriticalAt - FormedAt), 1.8f)),
            < CollapseAt => LogLerp(ClosestDistance, StillDistance, (t - CriticalAt) / (CollapseAt - CriticalAt)),
            < BlackAt => LogLerp(StillDistance, 9000, MathF.Pow((t - CollapseAt) / (BlackAt - CollapseAt), 2.6f)),
            _ => 1e6f,
        };

        var since = t - ExplodeAt;
        var maxShock = resolution.Length() * 0.5f + 260;
        var travelled = Math.Clamp(since / ShockSeconds, 0, 1);
        var shock = since >= 0 ? maxShock * (1 - (1 - travelled) * (1 - travelled)) : -1;
        // The light swells and fades; it does not pop.
        var flash = since < 0 ? 0 : 0.75f * Smooth(0, 0.14f, since) * MathF.Exp(-MathF.Max(since - 0.14f, 0) * 2.6f);

        // A low rumble deep in the fall, silence in the stillness, one heavy jolt at the blast.
        var shake = (since < 0
            ? 0.9f * Smooth(2.5f, CriticalAt, t) * (1 - Smooth(CriticalAt, CriticalAt + 0.4f, t))
            : 6f * MathF.Exp(-since * 4f)) * (renderer.Height / 900f);

        var stillness = Smooth(CriticalAt, CollapseAt, t);
        var shadowAngle = 5.196f / MathF.Max(cameraDistance, 6);
        return new BlackHoleRenderer.Scene
        {
            Resolution = resolution,
            Center = resolution / 2,
            Time = t,
            TanHalf = TanHalf,
            CameraDistance = cameraDistance,
            HoleOn = since < 0 ? 1 : 0,
            Disk = since < 0 ? Smooth(0.9f, 4.4f, t) : 0,
            Heat = since < 0 ? 0.4f * Smooth(3.8f, CriticalAt, t) * (1 - stillness) : 0,
            Pull = MathF.Pow(Smooth(1.5f, CollapseAt, t), 2.0f),
            Swirl = 3.4f * MathF.Pow(Smooth(0.9f, CriticalAt, t), 1.5f),
            Phase = phase,
            Flash = flash,
            Shock = shock,
            MaxShock = maxShock,
            ShadowPx = MathF.Tan(shadowAngle) / TanHalf * renderer.Height * 0.5f,
            ShakeOffset = new Vector2(
                MathF.Sin(t * 29.3f) + 0.5f * MathF.Sin(t * 17.9f + 1.7f),
                MathF.Sin(t * 23.7f + 0.6f) + 0.5f * MathF.Sin(t * 13.1f + 2.3f)) / 1.5f * shake,
            Fade = Smooth(Total - 0.45f, Total - 0.05f, t),

            // Camera: one slow turn and bank in a single direction while sinking toward the disk.
            Elevation = 0.36f - 0.18f * dive,
            Azimuth = 0.8f * dive,
            Roll = -0.05f - 0.17f * dive,

            Jets = since < 0 ? Smooth(3.9f, CriticalAt, t) * (1 - stillness) : 0,
            Waves = since < 0 ? 0.4f * Smooth(1.8f, CriticalAt, t) * (1 - stillness) : 0,
            WavePhase = wavePhase,
            Tear = Smooth(2.8f, CriticalAt + 0.2f, t),
            Streak = since < 0 ? 0.25f * Smooth(1.0f, 4.0f, t) * (1 - stillness) : 0,
            Rebuild = since >= 0 ? since : -1,
            Shatter = since < 0 ? Smooth(2.8f, CriticalAt, t) : 0,
            // Everything sinks toward black, and is black for a beat before the blast.
            Dim = since >= 0 ? 0 : 0.55f * stillness + 0.45f * Smooth(CollapseAt, BlackAt, t),
        };
    }

    /// <summary>How far through the fall the camera is: from rest, accelerating until the hole turns unstable.</summary>
    private static float Dive(float t) => MathF.Pow(Math.Clamp(t / CriticalAt, 0, 1), 1.6f);

    private static float LogLerp(float from, float to, float t) => MathF.Exp(MathF.Log(from) + (MathF.Log(to) - MathF.Log(from)) * t);

    private static float EaseOut(float t) => 1 - MathF.Pow(1 - Math.Clamp(t, 0, 1), 3);

    private static float EaseInOut(float t)
    {
        t = Math.Clamp(t, 0, 1);
        return t < 0.5f ? 4 * t * t * t : 1 - MathF.Pow(-2 * t + 2, 3) / 2;
    }

    private static float Smooth(float edge0, float edge1, float x)
    {
        var t = Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3 - 2 * t);
    }
}
