using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace RuAgent.Broker.Tools.Computer;

/// <summary>
/// The agent cursor on Windows (ADR 0031 amendment 2026-12-01): a layered, click-through,
/// no-activate, topmost tool window on its own message-loop thread, like the stop hotkey, because
/// the Host has no window or pump. WS_EX_TRANSPARENT keeps it out of hit testing, so
/// <c>WindowFromPoint</c>, input and <see cref="WindowsDesktopController.Windows"/> all see through
/// it; WDA_EXCLUDEFROMCAPTURE keeps it out of every screenshot. It glides to each new point, rings
/// on a click and hides after <see cref="IdleHide"/> without actions. A desktop that refuses the
/// window leaves computer use working without it.
/// </summary>
public sealed class WindowsAgentCursor : IAgentCursor, IDisposable
{
    public static readonly TimeSpan IdleHide = TimeSpan.FromSeconds(20);
    private const double GlideMilliseconds = 180;
    private const double RingMilliseconds = 380;
    private const uint WmApp = 0x8000 + 0x52;
    private const uint WmTimer = 0x0113;
    private const uint WmClose = 0x0010;
    private const uint WmDestroy = 0x0002;
    private const nint FrameTimer = 1;
    private const nint IdleTimer = 2;

    private readonly object _gate = new();
    private readonly ConcurrentQueue<Command> _commands = new();
    private Thread? _thread;
    private nint _window;
    private bool _failed;
    private bool _disposed;

    // Overlay-thread state.
    private WndProc? _procedure;
    private bool _visible;
    private double _x, _y, _fromX, _fromY, _toX, _toY;
    private long _glideStart, _ringStart = -1, _lastActivity;
    private string _app = "";
    private bool _background;
    private double _scale;
    private AgentCursorImage? _image;

    private sealed record Command(bool Show, int X, int Y, string App, bool Background, bool Press);

    public void Show(int x, int y, string app, bool background, bool press) =>
        Send(new Command(true, x, y, app, background, press));

    public void Hide() => Send(new Command(false, 0, 0, "", false, false));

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
            Name = "Ru agent cursor",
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
            // Physical pixels, matching the coordinates computer use resolves.
            SetThreadDpiAwarenessContext(-4);
            _procedure = Procedure;
            var instance = GetModuleHandle(null);
            var windowClass = new WNDCLASSEX
            {
                cbSize = Marshal.SizeOf<WNDCLASSEX>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_procedure),
                hInstance = instance,
                lpszClassName = "RuAgentCursor",
            };
            RegisterClassEx(ref windowClass);
            const uint Layered = 0x00080000, Transparent = 0x00000020, Topmost = 0x00000008, ToolWindow = 0x00000080, NoActivate = 0x08000000;
            window = CreateWindowEx(Layered | Transparent | Topmost | ToolWindow | NoActivate,
                "RuAgentCursor", "Ru agent cursor", 0x80000000, 0, 0, 1, 1, 0, 0, instance, 0);
            if (window != 0)
            {
                // WDA_EXCLUDEFROMCAPTURE: screenshots, including Ru's own, never show the cursor.
                SetWindowDisplayAffinity(window, 0x11);
                SetTimer(window, IdleTimer, 1000, 0);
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
        while (GetMessage(out var message, 0, 0, 0) > 0)
        {
            TranslateMessage(ref message);
            DispatchMessage(ref message);
        }
    }

    private nint Procedure(nint window, uint message, nint wParam, nint lParam)
    {
        // An exception escaping a window procedure would end the Host process; the cursor is only
        // a display, so a failure turns it off for good and computer use carries on without it.
        try
        {
            return Handle(window, message, wParam, lParam);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            lock (_gate) _failed = true;
            _commands.Clear();
            ShowWindow(window, 0);
            _visible = false;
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
                Frame(window);
                return 0;
            case WmTimer when wParam == IdleTimer:
                if (_visible && Environment.TickCount64 - _lastActivity > IdleHide.TotalMilliseconds) Conceal(window);
                return 0;
            case WmClose:
                DestroyWindow(window);
                return 0;
            case WmDestroy:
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
            Conceal(window);
            return;
        }

        var now = Environment.TickCount64;
        _lastActivity = now;
        var scale = ScaleAt(command.X, command.Y);
        if (_image is null || scale != _scale || command.App != _app || command.Background != _background)
        {
            _scale = scale;
            _app = command.App;
            _background = command.Background;
            // The colour tells the mode, so the tag names only the app.
            _image = AgentCursorArt.Render(scale, command.Background, Label(_app, scale));
        }

        if (_visible)
        {
            (_fromX, _fromY) = (_x, _y);
            _glideStart = now;
        }
        else
        {
            (_fromX, _fromY, _x, _y) = (command.X, command.Y, command.X, command.Y);
            _glideStart = now - (long)GlideMilliseconds;
        }

        (_toX, _toY) = (command.X, command.Y);
        if (command.Press) _ringStart = now;
        Draw(window, now);
        if (!_visible)
        {
            ShowWindow(window, 4); // SW_SHOWNOACTIVATE
            _visible = true;
        }

        // Another topmost window may have risen since; the cursor stays above it, without activating.
        SetWindowPos(window, -1, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
        SetTimer(window, FrameTimer, 15, 0);
    }

    private void Frame(nint window)
    {
        var now = Environment.TickCount64;
        if (!Draw(window, now)) KillTimer(window, FrameTimer);
    }

    /// <summary>Draws the cursor for this instant; false once nothing is moving.</summary>
    private bool Draw(nint window, long now)
    {
        if (_image is null) return false;
        var glide = Math.Clamp((now - _glideStart) / GlideMilliseconds, 0, 1);
        var eased = 1 - Math.Pow(1 - glide, 3);
        _x = _fromX + (_toX - _fromX) * eased;
        _y = _fromY + (_toY - _fromY) * eased;
        var ring = _ringStart < 0 ? 1 : (now - _ringStart) / RingMilliseconds;
        if (ring >= 1) _ringStart = -1;
        var pixels = ring < 1 ? AgentCursorArt.WithRing(_image, _scale, _background, ring) : _image.Bgra;
        Present(window, pixels, _image, (int)Math.Round(_x) - _image.TipX, (int)Math.Round(_y) - _image.TipY);
        return glide < 1 || ring < 1;
    }

    private void Conceal(nint window)
    {
        KillTimer(window, FrameTimer);
        ShowWindow(window, 0);
        _visible = false;
        _ringStart = -1;
    }

    private static void Present(nint window, byte[] pixels, AgentCursorImage image, int left, int top)
    {
        var screen = GetDC(0);
        var memory = CreateCompatibleDC(screen);
        var info = new BITMAPINFOHEADER
        {
            biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = image.Width,
            biHeight = -image.Height,
            biPlanes = 1,
            biBitCount = 32,
        };
        var bitmap = CreateDIBSection(screen, ref info, 0, out var bits, 0, 0);
        try
        {
            if (bitmap == 0) return;
            Marshal.Copy(pixels, 0, bits, pixels.Length);
            var previous = SelectObject(memory, bitmap);
            var position = new POINT { X = left, Y = top };
            var size = new SIZE { cx = image.Width, cy = image.Height };
            var source = new POINT();
            // AC_SRC_OVER with per-pixel alpha (AC_SRC_ALPHA), drawn with ULW_ALPHA.
            var blend = new BLENDFUNCTION { BlendOp = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
            UpdateLayeredWindow(window, screen, ref position, ref size, memory, ref source, 0, ref blend, 2);
            SelectObject(memory, previous);
        }
        finally
        {
            if (bitmap != 0) DeleteObject(bitmap);
            DeleteDC(memory);
            ReleaseDC(0, screen);
        }
    }

    /// <summary>Renders the name tag's text with GDI and keeps its coverage as alpha.</summary>
    private static AgentCursorLabel? Label(string text, double scale)
    {
        if (text.Length == 0) return null;
        if (text.Length > 48) text = text[..48];
        var screen = GetDC(0);
        var memory = CreateCompatibleDC(screen);
        // ANTIALIASED_QUALITY gives grey coverage rather than ClearType's coloured fringes.
        var font = CreateFont(-(int)Math.Round(11 * scale), 0, 0, 0, 600, 0, 0, 0, 1, 0, 0, 4, 0, "Segoe UI");
        var oldFont = SelectObject(memory, font);
        try
        {
            if (!GetTextExtentPoint32(memory, text, text.Length, out var extent) || extent.cx <= 0 || extent.cy <= 0) return null;
            var info = new BITMAPINFOHEADER
            {
                biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = extent.cx,
                biHeight = -extent.cy,
                biPlanes = 1,
                biBitCount = 32,
            };
            var bitmap = CreateDIBSection(screen, ref info, 0, out var bits, 0, 0);
            if (bitmap == 0) return null;
            try
            {
                var previous = SelectObject(memory, bitmap);
                SetBkMode(memory, 1);
                SetTextColor(memory, 0x00FFFFFF);
                TextOut(memory, 0, 0, text, text.Length);
                GdiFlush();
                SelectObject(memory, previous);
                var raw = new byte[extent.cx * extent.cy * 4];
                Marshal.Copy(bits, raw, 0, raw.Length);
                var alpha = new byte[extent.cx * extent.cy];
                for (var index = 0; index < alpha.Length; index++)
                    alpha[index] = Math.Max(raw[index * 4], Math.Max(raw[index * 4 + 1], raw[index * 4 + 2]));
                return new AgentCursorLabel(alpha, extent.cx, extent.cy);
            }
            finally
            {
                DeleteObject(bitmap);
            }
        }
        finally
        {
            SelectObject(memory, oldFont);
            DeleteObject(font);
            DeleteDC(memory);
            ReleaseDC(0, screen);
        }
    }

    private static double ScaleAt(int x, int y)
    {
        var monitor = MonitorFromPoint(new POINT { X = x, Y = y }, 2);
        try
        {
            return GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 && dpi > 0 ? dpi / 96.0 : 1;
        }
        catch (DllNotFoundException)
        {
            return 1;
        }
    }

    private delegate nint WndProc(nint window, uint message, nint wParam, nint lParam);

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
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE
    {
        public int cx;
        public int cy;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BLENDFUNCTION
    {
        public byte BlendOp;
        public byte BlendFlags;
        public byte SourceConstantAlpha;
        public byte AlphaFormat;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public int biSize;
        public int biWidth;
        public int biHeight;
        public short biPlanes;
        public short biBitCount;
        public int biCompression;
        public int biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public int biClrUsed;
        public int biClrImportant;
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
    [DllImport("user32.dll")] private static extern nint SetTimer(nint window, nint id, uint milliseconds, nint callback);
    [DllImport("user32.dll")] private static extern bool KillTimer(nint window, nint id);
    [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(nint window, nint screen, ref POINT position, ref SIZE size,
        nint source, ref POINT sourcePoint, uint key, ref BLENDFUNCTION blend, uint flags);
    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint hdc);
    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(POINT point, uint flags);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(nint monitor, int type, out uint dpiX, out uint dpiY);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint hdc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint hdc);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint hdc, ref BITMAPINFOHEADER info, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint hdc, nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateFont(int height, int width, int escapement, int orientation, int weight, uint italic, uint underline,
        uint strikeOut, uint charSet, uint outputPrecision, uint clipPrecision, uint quality, uint pitchAndFamily, string face);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] private static extern bool GetTextExtentPoint32(nint hdc, string text, int length, out SIZE size);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] private static extern bool TextOut(nint hdc, int x, int y, string text, int length);
    [DllImport("gdi32.dll")] private static extern int SetBkMode(nint hdc, int mode);
    [DllImport("gdi32.dll")] private static extern uint SetTextColor(nint hdc, uint color);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();
}
