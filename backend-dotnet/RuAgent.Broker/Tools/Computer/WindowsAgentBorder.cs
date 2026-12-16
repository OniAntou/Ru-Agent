using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace RuAgent.Broker.Tools.Computer;

/// <summary>
/// The agent border on Windows (ADR 0073), after DSH's computer-use animator: a click-through,
/// no-activate tool window placed directly above the window Ru works in, drawn by
/// <see cref="AgentBorderRenderer"/>. It runs on its own message-loop thread like the agent cursor,
/// because the Host has no window or pump. WS_EX_TRANSPARENT keeps it out of hit testing, so
/// <c>WindowFromPoint</c>, input, the activity watch and <see cref="WindowsDesktopController.Windows"/>
/// all see through it; WDA_EXCLUDEFROMCAPTURE keeps it out of every screenshot, and a desktop that
/// refuses that never shows the border. WinEvent hooks on the target's process make it follow the
/// window as it moves, resizes, minimizes, closes or changes place in the z-order. It plays a
/// two-second entrance when it lights, stays <see cref="AgentBorder.Hold"/> after the last action
/// and fades over a second; with client-area animations off it appears and goes at once. A GPU or
/// desktop that refuses the border leaves computer use working without it. The window handling,
/// tracking and <see cref="PlaceAbove"/> are ported from DSH's WindowFeedback.cs and WindowBorder.cs
/// (MIT, Copyright (c) 2026 DeepSeek; the licence text is in Border/BorderColor.hlsli).
/// </summary>
public sealed class WindowsAgentBorder : IAgentBorder, IDisposable
{
    private const uint WmApp = 0x8000 + 0x53;
    private const uint WmTimer = 0x0113;
    private const uint WmClose = 0x0010;
    private const uint WmDestroy = 0x0002;
    private const uint WmNcHitTest = 0x0084;
    private const uint WmMouseActivate = 0x0021;
    private const nint FrameTimer = 1;
    private const nint HoldTimer = 2;
    private const uint EventObjectDestroy = 0x8001;

    private static int s_instances;
    private readonly bool _excludeFromCapture;
    // A class per instance: a second registration of one name would route its window to the first instance's procedure.
    private readonly string _className = $"RuAgentBorder{Interlocked.Increment(ref s_instances)}";
    private readonly object _gate = new();
    private readonly ConcurrentQueue<Command> _commands = new();
    private Thread? _thread;
    private nint _window;
    private bool _failed;
    private bool _disposed;

    // Overlay-thread state.
    private WndProc? _procedure;
    private WinEventProc? _events;
    private readonly List<nint> _hooks = [];
    private nint _target;
    private bool _background;
    private bool _lit;
    private bool _visible;
    private long _litAt;
    private long? _entranceStart;
    private long? _fadeStart;
    private byte _alpha = 255;
    private AgentBorderRenderer? _renderer;
    private Drawn? _drawn;
    private RECT? _placed;

    private sealed record Command(bool Show, nint Window, bool Background);

    private readonly record struct Drawn(int Width, int Height, double Scale, double Radius, bool Background);

    /// <param name="excludeFromCapture">
    /// Keeps the border out of screenshots. Only a visual check turns it off, to photograph the border.
    /// </param>
    public WindowsAgentBorder(bool excludeFromCapture = true) => _excludeFromCapture = excludeFromCapture;

    public void Show(nint window, bool background) => Send(new Command(true, window, background));

    public void Hide() => Send(new Command(false, 0, false));

    public void Prepare()
    {
        lock (_gate)
        {
            if (_disposed || _failed || _window != 0 || !OperatingSystem.IsWindows()) return;
        }

        ThreadPool.UnsafeQueueUserWorkItem(_ => AgentBorderRenderer.Prepare(), null);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            if (_window != 0) PostMessage(_window, WmClose, 0, 0);
        }
    }

    private void Send(Command command)
    {
        nint window;
        lock (_gate)
        {
            if (_disposed || _failed || !OperatingSystem.IsWindows()) return;
            if (_window == 0 && !command.Show) return;
            if (command.Show && command.Window == 0) return;
            if (_window == 0 && !Start()) return;
            window = _window;
        }

        _commands.Enqueue(command);
        PostMessage(window, WmApp, 0, 0);
    }

    /// <summary>Starts the overlay thread and waits until its window exists; false when Windows refused it.</summary>
    private bool Start()
    {
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() => Run(ready))
        {
            IsBackground = true,
            Name = "Ru agent border",
        };
        _thread.Start();
        ready.Wait();
        if (_window == 0) _failed = true;
        return _window != 0;
    }

    private void Run(ManualResetEventSlim ready)
    {
        nint window = 0;
        try
        {
            // Physical pixels, matching the window rectangles the border follows.
            SetThreadDpiAwarenessContext(-4);
            _procedure = Procedure;
            _events = OnWinEvent;
            var instance = GetModuleHandle(null);
            var windowClass = new WNDCLASSEX
            {
                cbSize = Marshal.SizeOf<WNDCLASSEX>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_procedure),
                hInstance = instance,
                lpszClassName = _className,
            };
            RegisterClassEx(ref windowClass);
            const uint Layered = 0x00080000, Transparent = 0x00000020, ToolWindow = 0x00000080,
                NoActivate = 0x08000000, NoRedirectionBitmap = 0x00200000;
            window = CreateWindowEx(Layered | Transparent | ToolWindow | NoActivate | NoRedirectionBitmap,
                _className, "Ru agent border", 0x80000000, 0, 0, 1, 1, 0, 0, instance, 0);
            if (window != 0)
            {
                // WDA_EXCLUDEFROMCAPTURE: screenshots, including Ru's own, never show the border. A
                // full-window glow in the model's screenshots would be worse than no border at all.
                if (!SetLayeredWindowAttributes(window, 0, 255, 2)
                    || _excludeFromCapture && !SetWindowDisplayAffinity(window, 0x11))
                {
                    DestroyWindow(window);
                    window = 0;
                }
                else
                {
                    SetTimer(window, HoldTimer, 1000, 0);
                }
            }
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or ExternalException)
        {
            window = 0;
        }
        finally
        {
            // Start holds the gate while it waits for this signal, which also publishes the handle.
            _window = window;
            ready.Set();
        }

        if (window == 0) return;
        // The first border should not wait for the shader compiler.
        AgentBorderRenderer.Prepare();
        while (GetMessage(out var message, 0, 0, 0) > 0)
        {
            TranslateMessage(ref message);
            DispatchMessage(ref message);
        }
    }

    private nint Procedure(nint window, uint message, nint wParam, nint lParam)
    {
        // An exception escaping a window procedure would end the Host process; the border is only
        // a display, so a failure turns it off for good and computer use carries on without it.
        try
        {
            return Handle(window, message, wParam, lParam);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Fail(window);
            return 0;
        }
    }

    private nint Handle(nint window, uint message, nint wParam, nint lParam)
    {
        switch (message)
        {
            case WmApp:
                while (_commands.TryDequeue(out var command)) Apply(window, command);
                return 0;
            case WmTimer when wParam == FrameTimer:
                Update(window);
                return 0;
            case WmTimer when wParam == HoldTimer:
                if (_lit && Environment.TickCount64 - _litAt > AgentBorder.Hold.TotalMilliseconds) Release(window);
                // A missed window event still catches up within a second.
                else if (_lit) Update(window);
                return 0;
            case WmNcHitTest:
                return -1; // HTTRANSPARENT
            case WmMouseActivate:
                return 3; // MA_NOACTIVATE
            case WmClose:
                DestroyWindow(window);
                return 0;
            case WmDestroy:
                Conceal(window);
                PostQuitMessage(0);
                return 0;
            default:
                return DefWindowProc(window, message, wParam, lParam);
        }
    }

    private void Apply(nint window, Command command)
    {
        if (!command.Show)
        {
            Release(window);
            return;
        }

        // Ru cannot act in a minimized window; one the user minimized to stop Ru (ADR 0068) stays unmarked.
        if (IsIconic(command.Window)) return;
        var dark = !_lit && _fadeStart is null;
        if (command.Window != _target)
        {
            Unhook();
            _target = command.Window;
            _drawn = null;
            Hook(_target);
        }

        // A border lit again while it fades comes back at once; one that moves to another window
        // keeps its settled look, so switching between two apps never replays the entrance.
        if (dark && Animated()) _entranceStart = Environment.TickCount64;
        _fadeStart = null;
        SetAlpha(window, 255);
        _lit = true;
        _litAt = Environment.TickCount64;
        _background = command.Background;
        Update(window);
    }

    /// <summary>The last hold ended: fade out, or go at once without animations or when nothing shows.</summary>
    private void Release(nint window)
    {
        if (!_lit) return;
        _lit = false;
        if (!_visible || !Animated())
        {
            Conceal(window);
            return;
        }

        _fadeStart = Environment.TickCount64;
        SetTimer(window, FrameTimer, 16, 0);
    }

    /// <summary>Places, draws and fades the border for this instant.</summary>
    private void Update(nint window)
    {
        if (_target == 0 || !_lit && _fadeStart is null) return;
        var now = Environment.TickCount64;
        if (!IsWindow(_target))
        {
            Conceal(window);
            return;
        }

        if (_fadeStart is { } fadeStart)
        {
            var faded = (now - fadeStart) / AgentBorder.FadeMilliseconds;
            if (faded >= 1)
            {
                Conceal(window);
                return;
            }

            SetAlpha(window, (byte)Math.Round(255 * (1 - faded)));
        }

        if (!Drawable(_target, out var bounds, out var scale))
        {
            // Minimized, cloaked or too small: a fading border is done; a lit one waits, unseen,
            // for the window to return.
            if (_fadeStart is not null)
            {
                Conceal(window);
                return;
            }

            if (_visible) ShowWindow(window, 0);
            _visible = false;
            _placed = null;
            KillTimer(window, FrameTimer);
            return;
        }

        if (_renderer is null)
        {
            _renderer = AgentBorderRenderer.Create(window);
            // The entrance starts with its first frame, not while the GPU got ready.
            now = Environment.TickCount64;
            if (_entranceStart is not null) _entranceStart = now;
        }

        var seconds = AgentBorder.EntranceSeconds;
        if (_entranceStart is { } start)
        {
            seconds = (now - start) / 1000.0;
            if (seconds >= AgentBorder.EntranceSeconds)
            {
                _entranceStart = null;
                seconds = AgentBorder.EntranceSeconds;
            }
        }

        var width = bounds.Right - bounds.Left;
        var height = bounds.Bottom - bounds.Top;
        var radius = Math.Min(CornerRadius(_target, bounds), Math.Min(width, height) / scale / 2);
        var drawn = new Drawn(width, height, scale, radius, _background);
        if (_drawn != drawn || _entranceStart is not null)
        {
            _renderer.Render(width, height, scale, radius, seconds, _background);
            _drawn = _entranceStart is null ? drawn : null;
        }

        PlaceAbove(window, _target, bounds);
        _visible = true;
        if (_entranceStart is not null || _fadeStart is not null) SetTimer(window, FrameTimer, 16, 0);
        else KillTimer(window, FrameTimer);
    }

    /// <summary>
    /// Puts the border directly above the target in z-order, so windows in front of the target
    /// cover the border too, and shows it there without activating it. After DSH's PlaceAbove.
    /// </summary>
    private void PlaceAbove(nint overlay, nint target, RECT bounds)
    {
        const nint Topmost = -1, NotTopmost = -2;
        var top = (GetWindowLongPtr(target, -20) & 0x8) != 0;
        if (((GetWindowLongPtr(overlay, -20) & 0x8) != 0) != top)
            SetWindowPos(overlay, top ? Topmost : NotTopmost, 0, 0, 0, 0, 0x0213);
        var above = GetWindow(target, 3); // GW_HWNDPREV
        if (above == overlay && _placed == bounds && IsWindowVisible(overlay)) return;
        var after = above;
        // Above the topmost band's lowest window the border would turn topmost; the top of its own band is the same place.
        if (!top && above != 0 && (GetWindowLongPtr(above, -20) & 0x8) != 0) after = 0;
        if (top && above == 0) after = Topmost;
        const uint NoActivate = 0x0010, ShowWindowFlag = 0x0040, NoOwnerZOrder = 0x0200, NoZOrder = 0x0004;
        SetWindowPos(overlay, after, bounds.Left, bounds.Top, bounds.Right - bounds.Left, bounds.Bottom - bounds.Top,
            NoActivate | ShowWindowFlag | NoOwnerZOrder | (above == overlay ? NoZOrder : 0));
        _placed = bounds;
    }

    private void OnWinEvent(nint hook, uint kind, nint window, int obj, int child, uint thread, uint time)
    {
        try
        {
            // Foreground and reorder events can move the target below another of its app's windows.
            var zOrder = kind is 0x0003 or 0x8004;
            if (!zOrder && (window != _target || obj != 0 || child != 0)) return;
            if (kind == EventObjectDestroy) Conceal(_window);
            else Update(_window);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Fail(_window);
        }
    }

    /// <summary>Follows the target's process: destroy to location change, cloak, minimize and foreground.</summary>
    private void Hook(nint target)
    {
        GetWindowThreadProcessId(target, out var process);
        if (process == 0) return;
        foreach (var (first, last) in new (uint, uint)[] { (0x8001, 0x800B), (0x8017, 0x8018), (0x0016, 0x0017), (0x0003, 0x0003) })
        {
            // WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS: delivered to this thread's message loop.
            var hook = SetWinEventHook(first, last, 0, _events!, process, 0, 0x0002);
            if (hook != 0) _hooks.Add(hook);
        }
    }

    private void Unhook()
    {
        foreach (var hook in _hooks) UnhookWinEvent(hook);
        _hooks.Clear();
    }

    /// <summary>Hides the border and lets go of its window, hooks and GPU resources.</summary>
    private void Conceal(nint window)
    {
        KillTimer(window, FrameTimer);
        if (_visible) ShowWindow(window, 0);
        _visible = false;
        _lit = false;
        _fadeStart = null;
        _entranceStart = null;
        _placed = null;
        _drawn = null;
        Unhook();
        _target = 0;
        _renderer?.Dispose();
        _renderer = null;
        SetAlpha(window, 255);
    }

    private void Fail(nint window)
    {
        lock (_gate) _failed = true;
        _commands.Clear();
        try
        {
            Conceal(window);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Already failing: the window is hidden below if nothing else worked.
            ShowWindow(window, 0);
        }
    }

    private void SetAlpha(nint window, byte alpha)
    {
        if (alpha == _alpha) return;
        if (SetLayeredWindowAttributes(window, 0, alpha, 2)) _alpha = alpha;
    }

    /// <summary>The target's visible frame in physical pixels and its monitor's scale; false when it cannot carry a border.</summary>
    private static bool Drawable(nint target, out RECT bounds, out double scale)
    {
        bounds = default;
        scale = 0;
        if (!IsWindowVisible(target) || IsIconic(target)) return false;
        if (DwmGetWindowAttribute(target, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return false;
        // DWMWA_EXTENDED_FRAME_BOUNDS: the frame the user sees, without the invisible resize border.
        if (DwmGetWindowAttribute(target, 9, out bounds, Marshal.SizeOf<RECT>()) != 0 && !GetWindowRect(target, out bounds)) return false;
        scale = GetDpiForMonitor(MonitorFromWindow(target, 2), 0, out var dpi, out _) == 0 && dpi > 0 ? dpi / 96.0 : 1;
        var minimum = AgentBorder.MinimumEdge * scale;
        return bounds.Right - bounds.Left >= minimum && bounds.Bottom - bounds.Top >= minimum;
    }

    /// <summary>
    /// The logical corner radius Windows 11 gives the window: none when maximized or filling its
    /// monitor, otherwise as its corner preference asks.
    /// </summary>
    private static double CornerRadius(nint target, RECT bounds)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) || IsZoomed(target)) return 0;
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (GetMonitorInfo(MonitorFromWindow(target, 2), ref info) && info.rcMonitor == bounds) return 0;
        _ = DwmGetWindowAttribute(target, 33, out int preference, sizeof(int));
        return preference switch
        {
            1 => 0, // DWMWCP_DONOTROUND
            3 => 4, // DWMWCP_ROUNDSMALL
            _ => 8,
        };
    }

    /// <summary>False when the user turned Windows' animations off; the border then neither enters nor fades.</summary>
    private static bool Animated() => !SystemParametersInfo(0x1042, 0, out var on, 0) || on; // SPI_GETCLIENTAREAANIMATION

    private delegate nint WndProc(nint window, uint message, nint wParam, nint lParam);

    private delegate void WinEventProc(nint hook, uint kind, nint window, int obj, int child, uint thread, uint time);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public int cbSize;
        public uint style;
        public nint lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public nint hInstance;
        public nint hIcon;
        public nint hCursor;
        public nint hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public nint hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public nint hwnd;
        public uint message;
        public nint wParam;
        public nint lParam;
        public uint time;
        public int ptX;
        public int ptY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private record struct RECT(int Left, int Top, int Right, int Bottom);

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")] private static extern nint SetThreadDpiAwarenessContext(nint context);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandle(string? name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ushort RegisterClassEx(ref WNDCLASSEX windowClass);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowEx(uint exStyle, string className, string title, uint style, int x, int y, int width, int height,
        nint parent, nint menu, nint instance, nint parameter);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);
    [DllImport("user32.dll")] private static extern nint DefWindowProc(nint window, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern int GetMessage(out MSG message, nint window, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG message);
    [DllImport("user32.dll")] private static extern nint DispatchMessage(ref MSG message);
    [DllImport("user32.dll")] private static extern void PostQuitMessage(int code);
    [DllImport("user32.dll")] private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(nint window, uint affinity);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(nint window, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] private static extern nint SetTimer(nint window, nint id, uint milliseconds, nint callback);
    [DllImport("user32.dll")] private static extern bool KillTimer(nint window, nint id);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint window);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern bool IsZoomed(nint window);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out RECT rect);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint command);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint window, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(nint monitor, ref MONITORINFO info);
    [DllImport("user32.dll")] private static extern bool SystemParametersInfo(uint action, uint parameter, out bool value, uint winIni);
    [DllImport("user32.dll")]
    private static extern nint SetWinEventHook(uint first, uint last, nint module, WinEventProc callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(nint monitor, int type, out uint dpiX, out uint dpiY);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out RECT value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);
}
