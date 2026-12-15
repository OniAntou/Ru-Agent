using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using RuAgent.Protocol;

namespace RuAgent.Broker.Tools.Computer;

/// <summary>
/// Background mode (ADR 0031 amendment 2026-12-01): window capture with <c>PrintWindow</c>, input
/// through UI Automation patterns, and window messages posted to classic Win32 controls. None of
/// these move the user's pointer, press keys on the user's keyboard state or need the window to be
/// uncovered. Measured on Windows 11, each window fully covered by another process's window:
/// Notepad, Paint, Calculator and Edge captured correctly; UI Automation set text in Notepad, a
/// WinForms box and an Edge page and invoked buttons in Calculator, WinForms and Edge; posted
/// characters reached Notepad's editor and posted characters and keys a WinForms box, while
/// Calculator ignored posted clicks and Edge's page ignored posted characters and keys, so those
/// hosts are refused by name. A posted message that an unlisted app ignores is still reported as
/// window_message: posted, not confirmed.
/// </summary>
public sealed partial class WindowsDesktopController
{
    private const int InvokePatternId = 10000;
    private const int ValuePatternId = 10002;
    private const int ScrollPatternId = 10004;
    private const int ExpandCollapsePatternId = 10005;
    private const int SelectionItemPatternId = 10010;
    private const int TogglePatternId = 10015;
    private const int RangeValuePatternId = 10003;
    private const int ScrollItemPatternId = 10017;
    private const int MaxCandidatesRead = 4000;

    // Input windows that ignore posted pointer and key messages, so posting would report input
    // that never arrived. Measured: Calculator's CoreWindow ignored posted clicks, and Edge's
    // Chrome_WidgetWin_1 window, whose only child is a transparent Intermediate D3D Window, ignored
    // posted characters and keys while UI Automation invoked its buttons and set its fields. The
    // other Chromium classes (also used by Electron apps) and the WinUI hosts share those input stacks.
    private static readonly HashSet<string> MessageDeafClasses = new(StringComparer.Ordinal)
    {
        "Chrome_WidgetWin_0",
        "Chrome_WidgetWin_1",
        "Chrome_RenderWidgetHostHWND",
        "Intermediate D3D Window",
        "Windows.UI.Core.CoreWindow",
        "ApplicationFrameInputSinkWindow",
        "Microsoft.UI.Content.DesktopChildSiteBridge",
        "InputSiteWindowClass",
        "Windows.UI.Input.InputSite.WindowClass",
    };

    public DesktopWindow? WindowByHandle(nint handle)
    {
        using var dpi = DpiScope.Enter();
        return handle != 0 && IsWindow(handle) && IsWindowVisible(handle) ? Describe(handle, new()) : null;
    }

    public bool IsMinimized(nint handle) => IsIconic(handle);

    public byte[] CaptureWindow(nint handle, PixelRect bounds)
    {
        using var dpi = DpiScope.Enter();
        if (bounds.IsEmpty || !GetWindowRect(handle, out var rect))
            throw new ComputerUseException("computer_capture_failed", "The window could not be read.");
        var full = ToRect(rect);
        var screen = GetDC(0);
        if (screen == 0) throw new ComputerUseException("computer_capture_failed", "The window could not be read.");
        var memory = CreateCompatibleDC(screen);
        try
        {
            var info = new BITMAPINFO
            {
                biSize = Marshal.SizeOf<BITMAPINFO>(),
                biWidth = full.Width,
                biHeight = -full.Height,
                biPlanes = 1,
                biBitCount = 32,
            };
            var bitmap = CreateDIBSection(screen, ref info, 0, out var bits, 0, 0);
            if (bitmap == 0) throw new ComputerUseException("computer_capture_failed", "The capture buffer could not be created.");
            try
            {
                var previous = SelectObject(memory, bitmap);
                // PW_RENDERFULLCONTENT asks DWM for the composed window, so covered and
                // DirectComposition content draws as it would on screen.
                var printed = PrintWindow(handle, memory, 2);
                SelectObject(memory, previous);
                if (!printed) throw new ComputerUseException("computer_capture_failed", "The window did not draw itself.");
                // The caller's bounds are the DWM frame; the window rectangle adds invisible resize borders.
                var result = new byte[bounds.Width * bounds.Height * 4];
                var overlap = bounds.Intersect(full);
                for (var row = overlap.Top; row < overlap.Bottom; row++)
                {
                    Marshal.Copy(
                        bits + (((row - full.Top) * full.Width) + (overlap.Left - full.Left)) * 4,
                        result,
                        (((row - bounds.Top) * bounds.Width) + (overlap.Left - bounds.Left)) * 4,
                        overlap.Width * 4);
                }

                return result;
            }
            finally
            {
                DeleteObject(bitmap);
            }
        }
        finally
        {
            DeleteDC(memory);
            ReleaseDC(0, screen);
        }
    }

    public string BackgroundClick(nint window, int x, int y, PointerButton button, int count, CancellationToken cancellationToken)
    {
        if (button == PointerButton.Left && count == 1 && OperatingSystem.IsWindows())
        {
            var via = AtPoint(window, x, y, Activate, cancellationToken);
            if (via is not null) return via;
        }

        using var dpi = DpiScope.Enter();
        var target = MessageTargetAt(window, x, y, "click");
        var (down, up, doubled, held) = button switch
        {
            PointerButton.Right => (0x0204u, 0x0205u, 0x0206u, 0x0002),
            PointerButton.Middle => (0x0207u, 0x0208u, 0x0209u, 0x0010),
            _ => (0x0201u, 0x0202u, 0x0203u, 0x0001),
        };
        var point = ClientPoint(target, x, y);
        Post(window, target, 0x0200, 0, point);
        for (var index = 0; index < count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Post(window, target, index == 1 ? doubled : down, held, point);
            Post(window, target, up, 0, point);
        }

        return "window_message";
    }

    public string BackgroundScroll(nint window, int x, int y, int stepsX, int stepsY, CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsWindows())
        {
            var via = ScrollAt(window, x, y, stepsX, stepsY, cancellationToken);
            if (via is not null) return via;
        }

        using var dpi = DpiScope.Enter();
        var target = MessageTargetAt(window, x, y, "scroll");
        // Wheel messages carry screen coordinates; positive wheel deltas scroll up and right.
        var point = (nint)((y << 16) | (x & 0xFFFF));
        for (var step = 0; step < Math.Abs(stepsY); step++)
            Post(window, target, 0x020A, (nint)((stepsY > 0 ? -120 : 120) << 16), point);
        for (var step = 0; step < Math.Abs(stepsX); step++)
            Post(window, target, 0x020E, (nint)((stepsX > 0 ? 120 : -120) << 16), point);
        return "window_message";
    }

    public string BackgroundSetValue(nint window, int x, int y, string text, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows()) throw BackgroundInput.Unsupported("set values in the background");
        return SetValueAt(window, x, y, text, cancellationToken)
            ?? throw new ComputerUseException("computer_background_unsupported",
                "No editable field that UI Automation can set is at that point; inspect the window with mode=background to find one. " +
                "Foreground mode takes over the user's pointer and keyboard.");
    }

    public string BackgroundType(nint window, (int X, int Y)? point, string text, CancellationToken cancellationToken)
    {
        using var dpi = DpiScope.Enter();
        var target = point is { } at ? MessageTargetAt(window, at.X, at.Y, "type") : FocusedControl(window, "type");
        foreach (var character in text)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (character == '\r') continue;
            Post(window, target, 0x0102, character == '\n' ? '\r' : character, 1);
        }

        return "window_message";
    }

    public string BackgroundKey(nint window, (int X, int Y)? point, KeyChord chord, CancellationToken cancellationToken)
    {
        // ComputerUseService refuses chords with modifiers before any input.
        using var dpi = DpiScope.Enter();
        var target = point is { } at ? MessageTargetAt(window, at.X, at.Y, "press keys") : FocusedControl(window, "press keys");
        var scan = MapVirtualKey(chord.Key, 0);
        var data = 1 | (nint)(scan << 16) | (IsExtended(chord.Key) ? 1 << 24 : 0);
        Post(window, target, 0x0100, chord.Key, data);
        Post(window, target, 0x0101, chord.Key, data | unchecked((nint)0xC0000000u));
        return "window_message";
    }

    public string Perform(nint window, DesktopElement element, string operation, double? value, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows()) throw BackgroundInput.Unsupported("run UI Automation operations");
        var x = element.Bounds.Left + element.Bounds.Width / 2;
        var y = element.Bounds.Top + element.Bounds.Height / 2;
        return PerformAt(window, x, y, element, operation, value, cancellationToken)
            ?? throw new ComputerUseException("computer_element_stale",
                "The element is gone from the window; inspect the app again and use an id from that list.");
    }

    [SupportedOSPlatform("windows")]
    private static string? PerformAt(nint window, int x, int y, DesktopElement element, string operation, double? value,
        CancellationToken cancellationToken) =>
        AtPoint(window, x, y, candidate => Same(candidate, element) ? Operate(candidate, operation, value) : null, cancellationToken);

    /// <summary>Whether a live element is the one read earlier: by runtime id, or by role, name and bounds.</summary>
    [SupportedOSPlatform("windows")]
    private static bool Same(IUIAutomationElement candidate, DesktopElement element)
    {
        try
        {
            if (element.RuntimeId is { } id)
                return candidate.GetCurrentPropertyValue(RuntimeIdPropertyId) is int[] { Length: > 0 } ids && string.Join('.', ids) == id;
            return Bounds(candidate) == element.Bounds && (candidate.GetCurrentPropertyValue(NamePropertyId) as string ?? "") == element.Name;
        }
        catch (COMException)
        {
            return false;
        }
    }

    /// <summary>Runs one named operation (ADR 0068 decision 2); the element is the one the caller named.</summary>
    [SupportedOSPlatform("windows")]
    private static string Operate(IUIAutomationElement element, string operation, double? value)
    {
        var via = "ui_automation:" + operation;
        switch (operation)
        {
            case ComputerOperations.Invoke when Pattern<IUIAutomationInvokePattern>(element, InvokePatternId) is { } invoke:
                return Use(invoke, () => invoke.Invoke(), via);
            case ComputerOperations.Toggle when Pattern<IUIAutomationTogglePattern>(element, TogglePatternId) is { } toggle:
                return Use(toggle, () => toggle.Toggle(), via);
            case ComputerOperations.Select or ComputerOperations.AddToSelection or ComputerOperations.RemoveFromSelection
                when Pattern<IUIAutomationSelectionItemPattern>(element, SelectionItemPatternId) is { } item:
                return Use(item, () =>
                {
                    if (operation == ComputerOperations.Select) item.Select();
                    else if (operation == ComputerOperations.AddToSelection) item.AddToSelection();
                    else item.RemoveFromSelection();
                }, via);
            case ComputerOperations.Expand or ComputerOperations.Collapse
                when Pattern<IUIAutomationExpandCollapsePattern>(element, ExpandCollapsePatternId) is { } expand:
                return Use(expand, () => { if (operation == ComputerOperations.Expand) expand.Expand(); else expand.Collapse(); }, via);
            case ComputerOperations.ScrollIntoView when Pattern<IUIAutomationScrollItemPattern>(element, ScrollItemPatternId) is { } scroll:
                return Use(scroll, () => scroll.ScrollIntoView(), via);
            case ComputerOperations.SetRange when value is { } number
                && Pattern<IUIAutomationRangeValuePattern>(element, RangeValuePatternId) is { } range:
                return Use(range, () => range.SetValue(number), via);
            default:
                throw new ComputerUseException("computer_operation_unsupported",
                    $"The element no longer offers {operation}; inspect the app again to see what it offers now.");
        }
    }

    [SupportedOSPlatform("windows")]
    private static string? ScrollAt(nint window, int x, int y, int stepsX, int stepsY, CancellationToken cancellationToken) =>
        AtPoint(window, x, y, element => ScrollElement(element, stepsX, stepsY), cancellationToken);

    [SupportedOSPlatform("windows")]
    private static string? SetValueAt(nint window, int x, int y, string text, CancellationToken cancellationToken) =>
        AtPoint(window, x, y, element => SetElementValue(element, text), cancellationToken);

    /// <summary>
    /// Finds every element of the window's own control view whose bounds contain the point, then
    /// offers them to <paramref name="act"/> from the smallest (the innermost control) outwards.
    /// Only the target window's subtree is read, so no other window can be reached.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static string? AtPoint(nint window, int x, int y, Func<IUIAutomationElement, string?> act, CancellationToken cancellationToken) =>
        OnAutomationThread(
            () =>
            {
                var automation = (IUIAutomation)new CUIAutomation();
                var condition = automation.ControlViewCondition;
                var candidates = new List<(IUIAutomationElement Element, long Area, int Depth)>();
                try
                {
                    var root = automation.ElementFromHandle(window);
                    if (Bounds(root) is { } rootBounds && rootBounds.Contains(x, y))
                        candidates.Add((root, (long)rootBounds.Width * rootBounds.Height, 0));
                    else
                        Marshal.ReleaseComObject(root);
                    if (candidates.Count > 0)
                    {
                        var read = 0;
                        Collect(candidates[0].Element, condition, 1, x, y, candidates, ref read, cancellationToken);
                    }

                    foreach (var candidate in candidates.OrderBy(item => item.Area).ThenByDescending(item => item.Depth))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (act(candidate.Element) is { } via) return via;
                    }

                    return null;
                }
                catch (COMException)
                {
                    throw new ComputerUseException("computer_background_failed", "The window's UI changed during the action; take a new background screenshot.");
                }
                finally
                {
                    foreach (var candidate in candidates) Marshal.ReleaseComObject(candidate.Element);
                    Marshal.Release(condition);
                    Marshal.ReleaseComObject(automation);
                }
            },
            new ComputerUseException("computer_background_timeout",
                "The app did not answer UI Automation in time; the action may still have happened, so take a new background screenshot."),
            new ComputerUseException("computer_background_failed", "UI Automation could not act on the window."),
            cancellationToken);

    [SupportedOSPlatform("windows")]
    private static void Collect(IUIAutomationElement parent, nint condition, int depth, int x, int y,
        List<(IUIAutomationElement Element, long Area, int Depth)> candidates, ref int read, CancellationToken cancellationToken)
    {
        if (depth >= MaxWalkDepth || read >= MaxCandidatesRead) return;
        var children = parent.FindAll(TreeScopeChildren, condition);
        try
        {
            var count = children.Length;
            for (var index = 0; index < count && read < MaxCandidatesRead; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                read++;
                IUIAutomationElement child;
                try
                {
                    child = children.GetElement(index);
                }
                catch (COMException)
                {
                    continue;
                }

                var keep = false;
                try
                {
                    if (child.GetCurrentPropertyValue(IsOffscreenPropertyId) is true) continue;
                    var bounds = Bounds(child);
                    // Controls lie inside their parents, so only subtrees under the point are read;
                    // an element without bounds may still hold controls that have them.
                    if (bounds is { } rect && !rect.Contains(x, y)) continue;
                    if (bounds is { } kept)
                    {
                        candidates.Add((child, (long)kept.Width * kept.Height, depth));
                        keep = true;
                    }

                    Collect(child, condition, depth + 1, x, y, candidates, ref read, cancellationToken);
                }
                catch (COMException)
                {
                    // A child that vanished mid-read is skipped with its subtree.
                }
                finally
                {
                    if (!keep) Marshal.ReleaseComObject(child);
                }
            }
        }
        finally
        {
            Marshal.ReleaseComObject(children);
        }
    }

    private static PixelRect? Bounds(IUIAutomationElement element)
    {
        if (element.GetCurrentPropertyValue(BoundingRectanglePropertyId) is not double[] { Length: 4 } rect
            || double.IsInfinity(rect[0]) || rect[2] <= 0 || rect[3] <= 0)
            return null;
        return new PixelRect(
            (int)Math.Round(rect[0]), (int)Math.Round(rect[1]),
            (int)Math.Round(rect[0] + rect[2]), (int)Math.Round(rect[1] + rect[3]));
    }

    /// <summary>What a left click means to an accessible control, in the order a click would do it.</summary>
    [SupportedOSPlatform("windows")]
    private static string? Activate(IUIAutomationElement element)
    {
        if (Pattern<IUIAutomationInvokePattern>(element, InvokePatternId) is { } invoke)
            return Use(invoke, () => invoke.Invoke(), "ui_automation:invoke");
        if (Pattern<IUIAutomationTogglePattern>(element, TogglePatternId) is { } toggle)
            return Use(toggle, () => toggle.Toggle(), "ui_automation:toggle");
        if (Pattern<IUIAutomationSelectionItemPattern>(element, SelectionItemPatternId) is { } select)
            return Use(select, () => select.Select(), "ui_automation:select");
        if (Pattern<IUIAutomationExpandCollapsePattern>(element, ExpandCollapsePatternId) is { } expand)
        {
            // 0 is collapsed; a click opens a collapsed control and closes an open one.
            var collapsed = expand.CurrentExpandCollapseState() == 0;
            return Use(expand, () => { if (collapsed) expand.Expand(); else expand.Collapse(); },
                collapsed ? "ui_automation:expand" : "ui_automation:collapse");
        }

        return null;
    }

    [SupportedOSPlatform("windows")]
    private static string? ScrollElement(IUIAutomationElement element, int stepsX, int stepsY)
    {
        if (Pattern<IUIAutomationScrollPattern>(element, ScrollPatternId) is not { } scroll) return null;
        try
        {
            if (stepsY != 0 && scroll.CurrentVerticallyScrollable() == 0 || stepsX != 0 && scroll.CurrentHorizontallyScrollable() == 0)
                return null;
            // One wheel notch scrolls about three lines; a small increment is one line.
            const int SmallDecrement = 1, NoAmount = 2, SmallIncrement = 4;
            for (var step = 0; step < Math.Abs(stepsY) * 3; step++)
                scroll.Scroll(NoAmount, stepsY > 0 ? SmallIncrement : SmallDecrement);
            for (var step = 0; step < Math.Abs(stepsX) * 3; step++)
                scroll.Scroll(stepsX > 0 ? SmallIncrement : SmallDecrement, NoAmount);
            return "ui_automation:scroll";
        }
        catch (COMException)
        {
            // The view reached its end; the steps before it were applied.
            return "ui_automation:scroll";
        }
        finally
        {
            Marshal.ReleaseComObject(scroll);
        }
    }

    [SupportedOSPlatform("windows")]
    private static string? SetElementValue(IUIAutomationElement element, string text)
    {
        if (Pattern<IUIAutomationValuePattern>(element, ValuePatternId) is not { } value) return null;
        if (value.CurrentIsReadOnly() != 0)
        {
            Marshal.ReleaseComObject(value);
            return null;
        }

        return Use(value, () => value.SetValue(text), "ui_automation:set_value");
    }

    [SupportedOSPlatform("windows")]
    private static T? Pattern<T>(IUIAutomationElement element, int patternId) where T : class
    {
        object? raw;
        try
        {
            raw = element.GetCurrentPattern(patternId);
        }
        catch (COMException)
        {
            return null;
        }

        if (raw is T typed) return typed;
        if (raw is not null) Marshal.ReleaseComObject(raw);
        return null;
    }

    [SupportedOSPlatform("windows")]
    private static string Use(object pattern, Action act, string via)
    {
        try
        {
            act();
            return via;
        }
        catch (COMException error)
        {
            throw new ComputerUseException("computer_background_failed",
                $"The control refused the action (0x{error.HResult:X8}); it may be disabled. Take a new background screenshot.");
        }
        finally
        {
            Marshal.ReleaseComObject(pattern);
        }
    }

    /// <summary>The innermost visible child window under a physical point, for posted pointer messages.</summary>
    private static nint MessageTargetAt(nint window, int x, int y, string what)
    {
        var current = window;
        for (var depth = 0; depth < 32; depth++)
        {
            var point = new POINT { X = x, Y = y };
            if (!ScreenToClient(current, ref point)) break;
            // Skip invisible, disabled and transparent children.
            var child = ChildWindowFromPointEx(current, point, 0x0001 | 0x0002 | 0x0004);
            if (child == 0 || child == current) break;
            current = child;
        }

        RefuseDeafHost(current, what);
        return current;
    }

    /// <summary>
    /// The window's own keyboard focus. A thread that is not in the foreground may have none, so the
    /// caller can name the control by a point instead.
    /// </summary>
    private static nint FocusedControl(nint window, string what)
    {
        var thread = GetWindowThreadProcessId(window, out _);
        var info = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
        var focus = thread != 0 && GetGUIThreadInfo(thread, ref info) ? info.hwndFocus : 0;
        if (focus == 0 || GetAncestor(focus, 2) != window)
            throw new ComputerUseException("computer_background_unsupported",
                "The window has no focused control to " + what + " into; pass x and y of the field, use set_value, or use foreground mode.");
        RefuseDeafHost(focus, what);
        return focus;
    }

    private static void RefuseDeafHost(nint handle, string what)
    {
        var name = new StringBuilder(256);
        GetClassName(handle, name, name.Capacity);
        var hostClass = name.ToString();
        if (!MessageDeafClasses.Contains(hostClass)) return;
        // The next step the model takes follows this text, so it names the pointer-free route first.
        throw new ComputerUseException("computer_background_unsupported", hostClass.StartsWith("Chrome_", StringComparison.Ordinal)
            || hostClass == "Intermediate D3D Window"
            ? $"This is a Chromium window, which ignores background input, so Ru cannot {what} there without the pointer. " +
              "For a website use the browser tool, which never touches the user's pointer; for a field in the browser's own " +
              "toolbar use set_value; foreground mode takes over the user's pointer and keyboard."
            : $"This app's {hostClass} window ignores background input, so Ru cannot {what} there without the pointer. " +
              "Use set_value for a field; foreground mode takes over the user's pointer and keyboard.");
    }

    private static nint ClientPoint(nint target, int x, int y)
    {
        var point = new POINT { X = x, Y = y };
        ScreenToClient(target, ref point);
        return (nint)((point.Y << 16) | (point.X & 0xFFFF));
    }

    /// <summary>Posts one message after checking that the control still belongs to the target window.</summary>
    private static void Post(nint window, nint target, uint message, nint wParam, nint lParam)
    {
        if (!IsWindow(target) || GetAncestor(target, 2) != window)
            throw new ComputerUseException("computer_target_changed",
                "The target window changed during the action; take a new background screenshot before continuing.");
        if (!PostMessage(target, message, wParam, lParam))
            throw new ComputerUseException("computer_input_blocked", "Windows did not accept the message for the window.");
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

    [DllImport("user32.dll")] private static extern bool PrintWindow(nint handle, nint hdc, uint flags);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint handle);
    [DllImport("user32.dll")] private static extern bool ScreenToClient(nint handle, ref POINT point);
    [DllImport("user32.dll")] private static extern nint ChildWindowFromPointEx(nint parent, POINT point, uint flags);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool PostMessage(nint handle, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint handle, StringBuilder name, int max);
    [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint code, uint mapType);

    [ComImport, Guid("fb377fbe-8ea6-46d5-9c73-6499642d3059"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationInvokePattern
    {
        void Invoke();
    }

    [ComImport, Guid("94cf8058-9b8d-4ab9-8bfd-4cd0a33c8c70"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationTogglePattern
    {
        void Toggle();
    }

    [ComImport, Guid("a8efa66a-0fda-421a-9194-38021f3578ea"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationSelectionItemPattern
    {
        void Select();
        void AddToSelection();
        void RemoveFromSelection();
    }

    [ComImport, Guid("b488300f-d015-4f19-9c29-bb595e3645ef"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationScrollItemPattern
    {
        void ScrollIntoView();
    }

    /// <summary>IUIAutomationRangeValuePattern, slot 3.</summary>
    [ComImport, Guid("59213f4f-7346-49e5-b120-80555987a148"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationRangeValuePattern
    {
        void SetValue(double value);
    }

    /// <summary>IUIAutomationExpandCollapsePattern, slots 3 to 5.</summary>
    [ComImport, Guid("619be086-1f4e-4ee4-bafa-210128738730"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationExpandCollapsePattern
    {
        void Expand();
        void Collapse();
        int CurrentExpandCollapseState();
    }

    /// <summary>IUIAutomationValuePattern, slots 3 to 5.</summary>
    [ComImport, Guid("a94cd8b1-0844-4cd6-9d2d-640537ab39e9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationValuePattern
    {
        void SetValue([MarshalAs(UnmanagedType.BStr)] string value);
        [return: MarshalAs(UnmanagedType.BStr)]
        string CurrentValue();
        int CurrentIsReadOnly();
    }

    /// <summary>IUIAutomationScrollPattern, slots 3 to 12.</summary>
    [ComImport, Guid("88f4d42a-e881-459d-a77c-73bbbb7e02dc"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationScrollPattern
    {
        void Scroll(int horizontal, int vertical);
        void SetScrollPercent(double horizontal, double vertical);
        double CurrentHorizontalScrollPercent();
        double CurrentVerticalScrollPercent();
        double CurrentHorizontalViewSize();
        double CurrentVerticalViewSize();
        int CurrentHorizontallyScrollable();
        int CurrentVerticallyScrollable();
    }
}
