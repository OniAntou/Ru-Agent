using System.Runtime.InteropServices;

namespace RuAgent.Broker.Tools.Computer;

/// <summary>
/// A position in the watch's stream of the user's attributed input (ADR 0068 decision 1). A mark
/// from an earlier <see cref="IUserActivity.Start"/> belongs to another generation.
/// </summary>
public readonly record struct ActivityMark(long Generation, long Sequence);

/// <summary>
/// The user's own keyboard and mouse activity on the desktop. Foreground input waits for a quiet
/// interval (ADR 0067 decision 1), and input to an app fails when the user acted in that app since
/// Ru last observed it (ADR 0068 decision 1), so Ru's input never interleaves with the user's.
/// This is a courtesy, not a security boundary: grants and the stop hotkey remain the boundary.
/// </summary>
public interface IUserActivity
{
    /// <summary>Starts watching; false when Windows refused. Calling it again while watching returns true.</summary>
    bool Start();

    /// <summary>Stops watching. Safe to call when not watching.</summary>
    void Stop();

    /// <summary>
    /// Milliseconds since the user's latest keyboard or mouse input, or null when the watch is not
    /// running or can no longer tell the user's input from Ru's own.
    /// </summary>
    long? QuietMilliseconds();

    /// <summary>The current position in the user's attributed input, or null when the watch is not reporting.</summary>
    ActivityMark? Mark();

    /// <summary>
    /// Whether the user's key, button or wheel input reached a top-level window of
    /// <paramref name="processId"/> after <paramref name="mark"/>. True for a mark from an earlier
    /// start, because input during the gap is unknown; null when the watch is not reporting.
    /// </summary>
    bool? ActedSince(uint processId, ActivityMark mark);
}

/// <summary>An activity source that never works, so foreground input fails closed.</summary>
public sealed class UnavailableUserActivity : IUserActivity
{
    public static readonly UnavailableUserActivity Instance = new();

    public bool Start() => false;
    public void Stop() { }
    public long? QuietMilliseconds() => null;
    public ActivityMark? Mark() => null;
    public bool? ActedSince(uint processId, ActivityMark mark) => null;
}

/// <summary>
/// Marks Ru's own synthetic input. Every <c>SendInput</c> event carries <see cref="Value"/> in
/// its extra information, so the activity watch can tell it from the user's.
/// </summary>
public static class RuInputTag
{
    /// <summary>"RuAg"; raw input carries 32 bits of extra information on every architecture.</summary>
    public const uint Value = 0x52754167;

    private static long _lastInjected;

    /// <summary>The tick (Environment.TickCount64) of Ru's latest tagged injection, or 0.</summary>
    public static long LastInjected => Interlocked.Read(ref _lastInjected);

    public static void RecordInjection() => Interlocked.Exchange(ref _lastInjected, Environment.TickCount64);
}

/// <summary>
/// Watches the desktop through Raw Input with <c>RIDEV_INPUTSINK</c> on a message-only window and
/// its own thread. Raw Input is not a hook: it adds no input latency. An event counts as the
/// user's when a device sent it or it lacks Ru's tag. A key is attributed to the process of the
/// focused top-level window, a button press or wheel turn to the window that holds the mouse
/// capture or lies under the pointer (wheel turns follow the system's routing); pointer movement
/// alone is not attributed. Only times and process ids are kept; keys, positions and text are
/// never stored or logged.
/// </summary>
public sealed class WindowsUserActivity : IUserActivity, IDisposable
{
    /// <summary>
    /// How long a tagged injection may go unseen before the watch counts as broken: Ru's own
    /// input must show up in the watch, or the watch cannot be trusted to see the user's.
    /// </summary>
    private const long MissingTagMilliseconds = 2_000;
    private const uint WmInput = 0x00FF;
    private const uint WmQuit = 0x0012;
    private const uint RidInput = 0x10000003;
    private const uint RideVInputSink = 0x00000100;
    private const uint RideVRemove = 0x00000001;
    private const uint TypeMouse = 0;
    private const uint TypeKeyboard = 1;
    private static readonly nint MessageOnlyParent = -3;
    private const ushort ButtonPresses = 0x0001 | 0x0004 | 0x0010 | 0x0040 | 0x0100;
    private const ushort WheelTurns = 0x0400 | 0x0800;
    private const uint SpiGetMouseWheelRouting = 0x201C;
    private const uint WheelRoutingFocus = 0;
    private const uint WheelRoutingHybrid = 1;
    private const uint WheelRoutingPointer = 2;
    private const uint GaRoot = 2;

    private readonly object _gate = new();
    private Thread? _thread;
    private uint _threadId;
    private bool _running;
    private long _started;
    private long _lastUser;
    private long _lastTagged;
    private volatile bool _unreadable;
    private long _generation;
    private long _sequence;
    private readonly Dictionary<uint, long> _lastByProcess = [];
    // The watch thread records input under its own lock: Stop holds _gate while it joins that thread.
    private readonly object _inputGate = new();

    public bool Start()
    {
        lock (_gate)
        {
            if (_running) return true;
            if (!OperatingSystem.IsWindows()) return false;
            using var ready = new ManualResetEventSlim();
            var registered = false;
            _unreadable = false;
            _started = Environment.TickCount64;
            lock (_inputGate)
            {
                _generation++;
                _sequence = 0;
                _lastByProcess.Clear();
            }
            Interlocked.Exchange(ref _lastTagged, 0);
            Interlocked.Exchange(ref _lastUser, SeedLastUserInput());
            _thread = new Thread(() =>
            {
                _threadId = GetCurrentThreadId();
                var window = CreateWindowEx(0, "Message", null, 0, 0, 0, 0, 0, MessageOnlyParent, 0, 0, 0);
                registered = window != 0 && Register(RideVInputSink, window);
                ready.Set();
                if (!registered)
                {
                    if (window != 0) DestroyWindow(window);
                    return;
                }

                var buffer = Marshal.AllocHGlobal(128);
                try
                {
                    while (GetMessage(out var message, 0, 0, 0) > 0)
                    {
                        if (message.message == WmInput) Observe(message.lParam, buffer);
                        DispatchMessage(ref message);
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                    Register(RideVRemove, 0);
                    DestroyWindow(window);
                }
            })
            {
                IsBackground = true,
                Name = "Ru computer-use activity watch",
            };
            _thread.Start();
            ready.Wait();
            _running = registered;
            return registered;
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (!_running) return;
            PostThreadMessage(_threadId, WmQuit, 0, 0);
            // Raw Input registration is per process: the old thread must unregister before a new
            // Start registers, or its removal would cancel the new registration.
            _thread?.Join(TimeSpan.FromSeconds(2));
            _running = false;
        }
    }

    public long? QuietMilliseconds() =>
        Reporting() ? Math.Max(0, Environment.TickCount64 - Interlocked.Read(ref _lastUser)) : null;

    public ActivityMark? Mark()
    {
        if (!Reporting()) return null;
        lock (_inputGate) return new ActivityMark(_generation, _sequence);
    }

    public bool? ActedSince(uint processId, ActivityMark mark)
    {
        if (!Reporting()) return null;
        lock (_inputGate)
        {
            if (mark.Generation != _generation) return true;
            return _lastByProcess.TryGetValue(processId, out var last) && last > mark.Sequence;
        }
    }

    /// <summary>
    /// Whether the watch runs and can still tell the user's input from Ru's: Ru's own tagged input
    /// must show up in it, or it cannot be trusted to see the user's.
    /// </summary>
    private bool Reporting()
    {
        lock (_gate)
        {
            if (!_running || _unreadable) return false;
        }

        var injected = RuInputTag.LastInjected;
        return !(injected > _started && injected > Interlocked.Read(ref _lastTagged)
            && Environment.TickCount64 - injected > MissingTagMilliseconds);
    }

    public void Dispose() => Stop();

    /// <summary>
    /// The last input before the watch started, from GetLastInputInfo. That count includes Ru's own
    /// injections, so input no later than Ru's latest injection is not attributed to the user.
    /// </summary>
    private static long SeedLastUserInput()
    {
        // Input from before the watch started cannot be told apart from Ru's own, so it counts as
        // the user's: the first wait is at most UserQuietMilliseconds longer, never shorter. When
        // the time cannot be read, the start itself counts as activity.
        var now = Environment.TickCount64;
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref info)) return now;
        return now - unchecked((uint)now - info.dwTime);
    }

    private void Observe(nint rawInput, nint buffer)
    {
        var size = 128u;
        var headerSize = (uint)Marshal.SizeOf<RAWINPUTHEADER>();
        if (GetRawInputData(rawInput, RidInput, buffer, ref size, headerSize) == uint.MaxValue)
        {
            _unreadable = true;
            return;
        }

        var header = Marshal.PtrToStructure<RAWINPUTHEADER>(buffer);
        // RAWMOUSE carries its extra information at byte 20, RAWKEYBOARD at byte 12.
        uint extra;
        if (header.dwType == TypeMouse) extra = (uint)Marshal.ReadInt32(buffer, (int)headerSize + 20);
        else if (header.dwType == TypeKeyboard) extra = (uint)Marshal.ReadInt32(buffer, (int)headerSize + 12);
        else return;
        var now = Environment.TickCount64;
        if (header.hDevice == 0 && extra == RuInputTag.Value)
        {
            Interlocked.Exchange(ref _lastTagged, now);
            return;
        }

        Interlocked.Exchange(ref _lastUser, now);
        if (header.dwType == TypeKeyboard)
        {
            Attribute(FocusedWindow());
        }
        else
        {
            // RAWMOUSE's button flags sit at byte 4; movement alone sets none of them.
            var buttons = (ushort)Marshal.ReadInt16(buffer, (int)headerSize + 4);
            if ((buttons & ButtonPresses) != 0) Attribute(PointerWindow());
            if ((buttons & WheelTurns) == 0) return;
            if (!SystemParametersInfo(SpiGetMouseWheelRouting, 0, out var routing, 0)) routing = WheelRoutingHybrid;
            // Hybrid routing sends the wheel to the focus or the pointer depending on the app, so both count.
            if (routing != WheelRoutingPointer) Attribute(FocusedWindow());
            if (routing != WheelRoutingFocus) Attribute(PointerWindow());
        }
    }

    /// <summary>
    /// Records input for the process of the window itself and of its top-level root. A UWP app's
    /// root belongs to ApplicationFrameHost while its content window, and the app Ru resolves,
    /// belongs to the app's own process, so both must count.
    /// </summary>
    private void Attribute(nint window)
    {
        if (window == 0) return;
        var root = GetAncestor(window, GaRoot);
        var own = GetWindowThreadProcessId(window, out var process) != 0 ? process : 0;
        var top = root != 0 && GetWindowThreadProcessId(root, out var rootProcess) != 0 ? rootProcess : 0;
        lock (_inputGate)
        {
            var sequence = ++_sequence;
            if (own != 0) _lastByProcess[own] = sequence;
            if (top != 0) _lastByProcess[top] = sequence;
        }
    }

    private static nint FocusedWindow()
    {
        var info = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
        if (!GetGUIThreadInfo(0, ref info)) return GetForegroundWindow();
        return info.hwndFocus != 0 ? info.hwndFocus : info.hwndActive;
    }

    private static nint PointerWindow()
    {
        var info = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
        if (GetGUIThreadInfo(0, ref info) && info.hwndCapture != 0) return info.hwndCapture;
        var position = GetMessagePos();
        return WindowFromPoint(new POINT { x = (short)(position & 0xFFFF), y = (short)(position >> 16) });
    }

    private static bool Register(uint flags, nint target)
    {
        RAWINPUTDEVICE[] devices =
        [
            new() { usUsagePage = 1, usUsage = 2, dwFlags = flags, hwndTarget = target },
            new() { usUsagePage = 1, usUsage = 6, dwFlags = flags, hwndTarget = target },
        ];
        return RegisterRawInputDevices(devices, (uint)devices.Length, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICE
    {
        public ushort usUsagePage;
        public ushort usUsage;
        public uint dwFlags;
        public nint hwndTarget;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTHEADER
    {
        public uint dwType;
        public uint dwSize;
        public nint hDevice;
        public nint wParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int x;
        public int y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int left;
        public int top;
        public int right;
        public int bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GUITHREADINFO
    {
        public int cbSize;
        public uint flags;
        public nint hwndActive;
        public nint hwndFocus;
        public nint hwndCapture;
        public nint hwndMenuOwner;
        public nint hwndMoveSize;
        public nint hwndCaret;
        public RECT rcCaret;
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

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowEx(uint exStyle, string className, string? windowName, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);
    [DllImport("user32.dll")] private static extern uint GetRawInputData(nint rawInput, uint command, nint data, ref uint size, uint headerSize);
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
    [DllImport("user32.dll")] private static extern int GetMessage(out MSG message, nint handle, uint min, uint max);
    [DllImport("user32.dll")] private static extern nint DispatchMessage(ref MSG message);
    [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint threadId, uint message, nint wParam, nint lParam);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO info);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(POINT point);
    [DllImport("user32.dll")] private static extern uint GetMessagePos();
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint flags);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
    [DllImport("user32.dll")] private static extern bool SystemParametersInfo(uint action, uint parameter, out uint value, uint winIni);
}
