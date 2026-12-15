namespace RuAgent.Broker.Tools.Computer;

public enum PointerButton
{
    Left,
    Right,
    Middle,
}

/// <summary>
/// One UI Automation element as the controller read it (ADR 0031, amended 2026-11-05).
/// <paramref name="RuntimeId"/> identifies it across reads of the same window while it exists
/// (ADR 0067 decision 2); null when the app did not report one. <paramref name="Actions"/> is
/// read only when the caller asked for it (ADR 0068 decision 2).
/// </summary>
public sealed record DesktopElement(
    string Role, string Name, PixelRect Bounds, bool Offscreen, bool Enabled, string? RuntimeId = null, ElementActions? Actions = null);

/// <summary>
/// The UI Automation operations an element offers now, in <see cref="RuAgent.Protocol.ComputerOperations"/>
/// names, and the state they act on. Selection items list <c>select</c>, which stands for
/// add_to_selection and remove_from_selection too; an expandable element lists only the one of
/// expand and collapse that applies.
/// </summary>
public sealed record ElementActions(
    IReadOnlyList<string> Operations, bool? Toggled = null, bool? Expanded = null,
    double? Minimum = null, double? Maximum = null, double? Value = null);

/// <summary>
/// The operating-system seam for computer use. Coordinates are physical
/// virtual-desktop pixels. Implementations are called on one thread per action.
/// </summary>
public interface IDesktopController
{
    /// <summary>False while the session is locked or a secure desktop is shown.</summary>
    bool IsInputDesktopAvailable();

    /// <summary>Monitors with the primary one first, then left to right, top to bottom.</summary>
    IReadOnlyList<DesktopMonitor> Monitors();

    /// <summary>Visible, uncloaked, non-minimized top-level windows from the top of the z-order down.</summary>
    IReadOnlyList<DesktopWindow> Windows();

    /// <summary>A top-down 32-bit BGRA copy of the given rectangle.</summary>
    byte[] Capture(PixelRect bounds);

    DesktopWindow? RootWindowAt(int x, int y);

    DesktopWindow? ForegroundWindow();

    /// <summary>The topmost window of an app in z-order, minimized windows included.</summary>
    DesktopWindow? TopWindowOf(string appName);

    /// <summary>Restores and activates a window; true when it is the foreground window afterwards.</summary>
    bool BringToForeground(nint handle);

    /// <summary>True when the process runs at a higher integrity than Ru, which Windows silently shields from input.</summary>
    bool IsShieldedFromInput(int processId);

    void MovePointer(int x, int y);

    /// <summary>Clicks; before each click the root window under the point must still be <paramref name="expectedRoot"/>.</summary>
    void Click(int x, int y, PointerButton button, int count, nint expectedRoot);

    /// <summary>
    /// Drags while resolving authorization for each pointer event. The callback may return
    /// different roots along the path when both applications have separate session grants.
    /// </summary>
    void Drag(int fromX, int fromY, int toX, int toY, Func<int, int, nint> authorizeTargetAt,
        CancellationToken cancellationToken);

    /// <summary>Scrolls while resolving authorization immediately before every pointer event.</summary>
    void Scroll(int x, int y, int deltaX, int deltaY, Func<int, int, nint> authorizeTargetAt);

    /// <summary>Types; before each character the foreground root window must still be <paramref name="expectedRoot"/>.</summary>
    void TypeText(string text, nint expectedRoot, CancellationToken cancellationToken);

    /// <summary>Presses a chord when the foreground root window is still <paramref name="expectedRoot"/>.</summary>
    void PressChord(KeyChord chord, nint expectedRoot);

    /// <summary>
    /// The UI Automation elements of one top-level window in its control view, unfiltered:
    /// the caller decides which are visible and allowed. Bounds are physical pixels.
    /// </summary>
    /// <param name="readActions">
    /// Elements for which <see cref="DesktopElement.Actions"/> is read; null reads none. It runs on
    /// the reader's thread, so it must only read what it captured.
    /// </param>
    IReadOnlyList<DesktopElement> Elements(nint window, CancellationToken cancellationToken, Func<DesktopElement, bool>? readActions = null);

    /// <summary>
    /// Processes whose windows host Ru's terminal UI: every ancestor of a running Ru CLI,
    /// except the shell and system processes. Their windows are never targets.
    /// </summary>
    IReadOnlySet<int> RuHostProcessIds();

    /// <summary>
    /// Presses (<paramref name="down"/>) or releases modifier keys around one pointer action
    /// (ADR 0031 amendment 2026-11-25). Callers release in a finally block, so no key stays held
    /// across actions.
    /// </summary>
    void SetModifiers(IReadOnlyList<ushort> keys, bool down) =>
        throw new ComputerUseException("computer_unavailable", "This desktop cannot hold modifier keys.");

    /// <summary>
    /// Starts an installed application by its executable name with no arguments; the caller has
    /// already refused protected and launch-refused apps. Returns null when it started, otherwise
    /// a short reason.
    /// </summary>
    string? Launch(string appName) => "This desktop cannot start applications.";

    /// <summary>The clipboard's Unicode text, or null when it holds no text.</summary>
    string? ReadClipboardText() =>
        throw new ComputerUseException("computer_unavailable", "This desktop has no clipboard.");

    /// <summary>Replaces the clipboard with Unicode text.</summary>
    void WriteClipboardText(string text) =>
        throw new ComputerUseException("computer_unavailable", "This desktop has no clipboard.");

    // Background mode (ADR 0031 amendment 2026-12-01). These act on one top-level window whether or
    // not other windows cover it, and never move the user's pointer or send keyboard input to the
    // foreground window. Each returns how the input reached the app, such as ui_automation:invoke or
    // window_message, and throws computer_background_unsupported when the app accepts neither.

    /// <summary>The window with this handle as it is now, or null when it closed or is hidden.</summary>
    DesktopWindow? WindowByHandle(nint handle) => null;

    bool IsMinimized(nint handle) => false;

    /// <summary>A top-down BGRA copy of <paramref name="bounds"/> as the window draws itself, covered or not.</summary>
    byte[] CaptureWindow(nint handle, PixelRect bounds) => throw BackgroundInput.Unsupported("capture a covered window");

    /// <summary>Clicks the element at a physical point inside the window.</summary>
    string BackgroundClick(nint window, int x, int y, PointerButton button, int count, CancellationToken cancellationToken) =>
        throw BackgroundInput.Unsupported("click in the background");

    /// <summary>Scrolls the scrollable element at a physical point by whole steps (positive is down or right).</summary>
    string BackgroundScroll(nint window, int x, int y, int stepsX, int stepsY, CancellationToken cancellationToken) =>
        throw BackgroundInput.Unsupported("scroll in the background");

    /// <summary>Replaces the value of the editable element at a physical point.</summary>
    string BackgroundSetValue(nint window, int x, int y, string text, CancellationToken cancellationToken) =>
        throw BackgroundInput.Unsupported("set values in the background");

    /// <summary>Types into the control at a physical point, or into the window's focused control when there is none.</summary>
    string BackgroundType(nint window, (int X, int Y)? point, string text, CancellationToken cancellationToken) =>
        throw BackgroundInput.Unsupported("type in the background");

    /// <summary>Presses one key without modifiers in the control at a point, or in the window's focused control.</summary>
    string BackgroundKey(nint window, (int X, int Y)? point, KeyChord chord, CancellationToken cancellationToken) =>
        throw BackgroundInput.Unsupported("press keys in the background");

    /// <summary>
    /// Runs one UI Automation operation on <paramref name="element"/>, found again in the window by
    /// its runtime id (or its role, name and bounds). Fails with <c>computer_element_stale</c> when
    /// it is gone and <c>computer_operation_unsupported</c> when it no longer offers the operation.
    /// </summary>
    string Perform(nint window, DesktopElement element, string operation, double? value, CancellationToken cancellationToken) =>
        throw BackgroundInput.Unsupported("run UI Automation operations");
}

/// <summary>Named failures shared by background-mode implementations (ADR 0031 amendment 2026-12-01).</summary>
public static class BackgroundInput
{
    public static ComputerUseException Unsupported(string what) => new("computer_background_unsupported",
        $"This app cannot {what} without taking over the pointer and keyboard. Foreground mode does that, so prefer " +
        "set_value or the browser tool where they apply.");
}
