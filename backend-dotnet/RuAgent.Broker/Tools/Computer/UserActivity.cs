using System.Runtime.InteropServices;

namespace RuAgent.Broker.Tools.Computer;

/// <summary>
/// The user's own keyboard and mouse activity on the desktop (ADR 0067 decision 1). Foreground
/// input waits for a quiet interval, so Ru's synthetic input never interleaves with the user's.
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
}

/// <summary>An activity source that never works, so foreground input fails closed.</summary>
public sealed class UnavailableUserActivity : IUserActivity
{
    public static readonly UnavailableUserActivity Instance = new();

    public bool Start() => false;
    public void Stop() { }
    public long? QuietMilliseconds() => null;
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
/// user's when a device sent it or it lacks Ru's tag. Only the time of the latest such event is
/// kept; keys, positions and text are never stored or logged.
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

    private readonly object _gate = new();
    private Thread? _thread;
    private uint _threadId;
    private bool _running;
    private long _started;
    private long _lastUser;
    private long _lastTagged;
    private volatile bool _unreadable;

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

    public long? QuietMilliseconds()
    {
        lock (_gate)
        {
            if (!_running || _unreadable) return null;
        }

        var now = Environment.TickCount64;
        var injected = RuInputTag.LastInjected;
        if (injected > _started && injected > Interlocked.Read(ref _lastTagged) && now - injected > MissingTagMilliseconds)
            return null;
        return Math.Max(0, now - Interlocked.Read(ref _lastUser));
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
        if (header.hDevice == 0 && extra == RuInputTag.Value) Interlocked.Exchange(ref _lastTagged, now);
        else Interlocked.Exchange(ref _lastUser, now);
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
}
