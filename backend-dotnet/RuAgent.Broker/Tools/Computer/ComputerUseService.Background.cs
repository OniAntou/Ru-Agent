using System.Text.Json.Nodes;
using RuAgent.Protocol;

namespace RuAgent.Broker.Tools.Computer;

/// <summary>
/// Background mode (ADR 0031 amendment 2026-12-01). A background action names one granted app and
/// reaches that app's top window only, covered or not, through window capture, UI Automation or
/// posted window messages: the user's pointer, keyboard and foreground window stay theirs.
/// Coordinates are pixels of the window's latest background screenshot or inspect frame, and the
/// window's handle, process and bounds must still match that frame. The grant, protected-app,
/// elevation and stop-hotkey rules are the same as in foreground mode; there is no fallback to
/// foreground input.
/// </summary>
public sealed partial class ComputerUseService
{
    private sealed record WindowShot(nint Handle, int ProcessId, PixelRect Bounds, int Width, int Height);

    /// <summary>
    /// Whether an action runs in background mode. An omitted <c>mode</c> means background for every
    /// action that has a background form (ADR 0067 decision 5); what exists only in foreground mode
    /// needs an explicit <c>mode=foreground</c>, so taking the user's pointer is always a choice.
    /// </summary>
    private static bool IsBackground(string? action, JsonObject arguments)
    {
        var mode = Text(arguments, "mode");
        if (arguments.ContainsKey("mode") && mode is not (ComputerModes.Foreground or ComputerModes.Background))
            throw new ComputerUseException("computer_arguments_invalid", "mode must be foreground or background.");
        if (ComputerActions.IsBackgroundOnly(action))
        {
            if (mode == ComputerModes.Foreground)
                throw new ComputerUseException("computer_arguments_invalid", $"{action} always runs in the background.");
            return true;
        }

        if (mode == ComputerModes.Background)
        {
            if (!ComputerActions.RunsInBackground(action))
                throw new ComputerUseException("computer_arguments_invalid",
                    "mode=background works with screenshot, inspect, click, scroll, type, key, set_value and perform.");
            return true;
        }

        if (mode == ComputerModes.Foreground) return false;
        if (ComputerActions.IsForegroundOnly(action))
            throw ForegroundRequired($"{action} exists only in foreground mode");
        if (action is ComputerActions.Click or ComputerActions.Scroll && arguments.ContainsKey("modifiers"))
            throw ForegroundRequired("modifiers exist only in foreground mode");
        return ComputerActions.DefaultMode(action, arguments.ContainsKey("app")) == ComputerModes.Background;
    }

    private static ComputerUseException ForegroundRequired(string what) => new("computer_foreground_required",
        $"{what}, which takes over the user's pointer and keyboard; nothing was sent. Prefer background input " +
        "(click, scroll, type, key or set_value with app); pass mode=foreground only when that cannot do the step.");

    /// <summary>The granted app's top window, which must be restored: a minimized window draws nothing.</summary>
    private DesktopWindow BackgroundTarget(string sessionId, bool fullAccess, string app)
    {
        var window = GrantedTopWindow(sessionId, fullAccess, app);
        if (_desktop.IsMinimized(window.Handle))
            throw Minimized(app, $"{app} is minimized, so it cannot be seen or used in the background; ask the user to restore it.");
        return window;
    }

    /// <summary>
    /// A minimized window. When Ru acted in that app earlier in the run, the user may have minimized
    /// it to stop Ru there (ADR 0068 decision 3), and the hint says so.
    /// </summary>
    private ComputerUseException Minimized(string app, string message) => new("computer_window_minimized",
        ActedIn(app)
            ? $"{app} was minimized after you acted in it: the user may have minimized it to stop you there. Leave it " +
              "minimized, do the rest of the task, and report this step as not done unless the user says to continue."
            : message);

    private ToolExecutionOutcome BackgroundScreenshot(string sessionId, bool fullAccess, bool imageInputAccepted, JsonObject arguments)
    {
        if (!imageInputAccepted)
            throw new ComputerUseException("image_unsupported_by_model",
                "The pinned model does not accept images. Use action=inspect with mode=background and app to read the window's UI elements.");
        var app = RequiredApp(arguments, ComputerActions.Screenshot);
        var target = BackgroundTarget(sessionId, fullAccess, app);
        // Only the granted window draws into this image, so nothing else needs masking.
        var mark = ObservationMark();
        var pixels = _desktop.CaptureWindow(target.Handle, target.Bounds);
        if (_desktop.WindowByHandle(target.Handle) is not { } after || after.Bounds != target.Bounds || after.ProcessId != target.ProcessId)
            throw new ComputerUseException("computer_target_changed", $"{app}'s window moved or closed during the capture; take a new screenshot.");
        var (png, width, height) = Encode(pixels, target.Bounds);

        lock (_gate) _windowShots[app] = new WindowShot(target.Handle, target.ProcessId, target.Bounds, width, height);
        var output = new JsonObject
        {
            ["mode"] = ComputerModes.Background,
            ["app"] = app,
            ["title"] = Bound(target.Title, 120),
            ["width"] = width,
            ["height"] = height,
            ["media_type"] = "image/png",
        };
        if (Observed(mark, [target.ProcessId])) output["user_acted"] = true;
        return new ToolExecutionOutcome(ToolResultStatuses.Succeeded, output, null,
            $"Background screenshot of {app}'s window captured; coordinates are pixels of this image.",
            ToolVerificationStates.NotRequired, Image: new ToolOutputImage("image/png", png));
    }

    /// <summary>
    /// Lists the UI Automation elements of the granted window that are not offscreen, covered or
    /// not: the whole window belongs to the granted app, so covered parts reveal nothing else.
    /// </summary>
    private ToolExecutionOutcome BackgroundInspect(string sessionId, bool fullAccess, JsonObject arguments, CancellationToken cancellationToken)
    {
        var app = RequiredApp(arguments, ComputerActions.Inspect);
        var target = BackgroundTarget(sessionId, fullAccess, app);
        var mark = ObservationMark();
        var elements = _desktop.Elements(target.Handle, cancellationToken, ListingCandidates(target.Bounds.Contains));
        cancellationToken.ThrowIfCancellationRequested();
        WindowShot frame;
        lock (_gate)
        {
            // Reuse the latest background screenshot's frame so its coordinates stay valid.
            if (!_windowShots.TryGetValue(app, out frame!) || frame.Handle != target.Handle || frame.Bounds != target.Bounds)
            {
                var (width, height) = ComputerGeometry.ScreenshotSize(target.Bounds, ComputerLimits.MaxScreenshotEdge);
                frame = new WindowShot(target.Handle, target.ProcessId, target.Bounds, width, height);
                _windowShots[app] = frame;
            }
        }

        var output = new JsonObject
        {
            ["action"] = ComputerActions.Inspect,
            ["mode"] = ComputerModes.Background,
            ["app"] = app,
            ["title"] = Bound(target.Title, 120),
            ["width"] = frame.Width,
            ["height"] = frame.Height,
        };
        ListElements(output, app, target.Handle, elements, target.Bounds.Contains, frame.Bounds, frame.Width, frame.Height,
            ChangesOnly(arguments));
        if (Observed(mark, [target.ProcessId])) output["user_acted"] = true;
        return ToolExecutionOutcome.Succeeded(output, ToolVerificationStates.NotRequired,
            $"Listed elements of {app}'s window in the background.");
    }

    private ToolExecutionOutcome BackgroundInput(
        string action, string sessionId, bool fullAccess, JsonObject arguments, CancellationToken cancellationToken)
    {
        var defaulted = !arguments.ContainsKey("mode");
        var app = defaulted && Text(arguments, "app") is null
            ? throw new ComputerUseException("computer_arguments_invalid",
                $"{action} runs in the background by default and needs app, an executable name such as notepad.exe. " +
                "mode=foreground takes over the user's pointer and keyboard instead.")
            : RequiredApp(arguments, action);
        if (arguments.ContainsKey("modifiers"))
            throw new ComputerUseException("computer_background_unsupported",
                "modifiers need foreground mode: background input cannot hold keys without pressing them on the user's keyboard.");
        // Every argument is read before any input is sent.
        var text = action is ComputerActions.Type or ComputerActions.SetValue ? Text(arguments, "text") : null;
        if (action == ComputerActions.Type && (string.IsNullOrEmpty(text) || text.Length > ComputerLimits.MaxTypeChars))
            throw new ComputerUseException("computer_arguments_invalid", $"type needs text of 1 to {ComputerLimits.MaxTypeChars} characters.");
        if (action == ComputerActions.SetValue && (text is null || text.Length > ComputerLimits.MaxTypeChars))
            throw new ComputerUseException("computer_arguments_invalid", $"set_value needs text of 0 to {ComputerLimits.MaxTypeChars} characters.");
        var chord = action == ComputerActions.Key ? KeyChord.Parse(Text(arguments, "keys")) : null;
        // A posted key cannot hold ctrl, shift or alt: the app would read the user's real modifier state.
        if (chord is not null && (chord.Modifiers.Count > 0 || chord.UsesWindowsKey))
            throw defaulted
                ? ForegroundRequired("Key combinations with ctrl, shift, alt or the Windows key exist only in foreground mode")
                : new ComputerUseException("computer_background_unsupported",
                    "Key combinations with ctrl, shift, alt or the Windows key need foreground mode; background mode presses single keys.");
        var (operation, number) = action == ComputerActions.Perform ? PerformArguments(arguments) : default;
        var scroll = action == ComputerActions.Scroll ? ScrollSteps(arguments) : default;
        var button = action == ComputerActions.Click ? Button(arguments) : PointerButton.Left;
        var count = OptionalInt(arguments, "count") ?? 1;
        if (action == ComputerActions.Click && count is < 1 or > 3)
            throw new ComputerUseException("computer_arguments_invalid", "count must be 1, 2 or 3.");

        var target = BackgroundTarget(sessionId, fullAccess, app);
        (int X, int Y) point = default;
        // type and key may name their field by a point; the other actions need one.
        var pointed = action is ComputerActions.Click or ComputerActions.Scroll or ComputerActions.SetValue
            || arguments.ContainsKey("x") || arguments.ContainsKey("y");
        var element = Text(arguments, "element");
        DesktopElement? named = null;
        if (arguments.ContainsKey("element"))
        {
            // An inspected element names its own point, covered or not (ADR 0067 decision 2).
            (_, point.X, point.Y, named) = ElementPoint(sessionId, fullAccess, arguments, action, background: true, cancellationToken);
            if (operation is not null) CheckOperation(app, element!, named, operation, number);
            _cursor.Show(point.X, point.Y, app, background: true,
                press: action is ComputerActions.Click or ComputerActions.SetValue or ComputerActions.Perform);
        }
        else if (pointed)
        {
            WindowShot? frame;
            lock (_gate) _windowShots.TryGetValue(app, out frame);
            if (frame is null)
                throw new ComputerUseException("computer_screenshot_required",
                    $"Take a background screenshot or inspect of {app} first; coordinates are pixels of that frame.");
            if (frame.Handle != target.Handle || frame.ProcessId != target.ProcessId || frame.Bounds != target.Bounds)
                throw new ComputerUseException("computer_display_changed",
                    $"{app}'s window moved, resized or was replaced; take a new background screenshot.");
            int shotX = Int(arguments, "x"), shotY = Int(arguments, "y");
            if (shotX >= frame.Width || shotY >= frame.Height)
                throw new ComputerUseException("computer_point_outside_screenshot",
                    $"The point must lie inside the {frame.Width}x{frame.Height} background frame of {app}.");
            point = ComputerGeometry.ToPhysical(frame.Bounds, frame.Width, frame.Height, shotX, shotY);
            _cursor.Show(point.X, point.Y, app, background: true, press: action is ComputerActions.Click or ComputerActions.SetValue);
        }

        RequireUserAway(target);
        cancellationToken.ThrowIfCancellationRequested();
        var before = _desktop.ForegroundWindow();
        string via;
        bool? restored;
        try
        {
            via = action switch
            {
                ComputerActions.Click => _desktop.BackgroundClick(target.Handle, point.X, point.Y, button, count, cancellationToken),
                ComputerActions.Scroll => _desktop.BackgroundScroll(target.Handle, point.X, point.Y, scroll.X, scroll.Y, cancellationToken),
                ComputerActions.SetValue => _desktop.BackgroundSetValue(target.Handle, point.X, point.Y, text!, cancellationToken),
                ComputerActions.Type => _desktop.BackgroundType(target.Handle, pointed ? point : null, text!, cancellationToken),
                ComputerActions.Key => _desktop.BackgroundKey(target.Handle, pointed ? point : null, chord!, cancellationToken),
                ComputerActions.Perform => _desktop.Perform(target.Handle, named!, operation!, number, cancellationToken),
                _ => throw new ComputerUseException("computer_arguments_invalid", $"{action} does not run in the background."),
            };
        }
        finally
        {
            // At once, and also when the action failed: the user's keystrokes must not reach the app.
            restored = ReturnFocus(before, target);
        }

        Thread.Sleep(SettleDelay);
        // An app may raise itself only once it handles the action, after the call returned.
        restored = ReturnFocus(before, target) ?? restored;
        var output = new JsonObject
        {
            ["action"] = action,
            ["mode"] = ComputerModes.Background,
            ["app"] = app,
            ["via"] = via,
        };
        if (element is not null) output["element"] = element;
        if (operation is not null) output["operation"] = operation;
        if (restored is { } handedBack)
        {
            output["focus_taken"] = true;
            output["focus_restored"] = handedBack;
        }

        return ToolExecutionOutcome.Succeeded(output, ToolVerificationStates.NotRequired,
            $"Computer {action} sent to {app} in the background.");
    }

    /// <summary>
    /// Some apps raise themselves when UI Automation acts on them (a WinForms button, the UWP
    /// Calculator). Background mode must not keep the user's focus, so it is handed back to the
    /// window that held it. Returns null when the app did not take the focus, otherwise whether
    /// Windows let Ru hand it back.
    /// </summary>
    private bool? ReturnFocus(DesktopWindow? before, DesktopWindow target)
    {
        if (before is null || before.ProcessId == target.ProcessId) return null;
        if (_desktop.ForegroundWindow() is not { } after || after.ProcessId != target.ProcessId) return null;
        return _desktop.BringToForeground(before.Handle);
    }

    /// <summary>The operation <c>perform</c> runs and its number (ADR 0068 decision 2), read before any input.</summary>
    private static (string Operation, double? Value) PerformArguments(JsonObject arguments)
    {
        var operation = Text(arguments, "operation");
        if (operation is null || !ComputerOperations.All.Contains(operation))
            throw new ComputerUseException("computer_arguments_invalid",
                "perform needs operation, one of " + string.Join(", ", ComputerOperations.All) + ".");
        if (!arguments.ContainsKey("element"))
            throw new ComputerUseException("computer_arguments_invalid", "perform needs element, an id from inspect, and app.");
        double? value = arguments["value"] is JsonValue number && number.TryGetValue<double>(out var read) && double.IsFinite(read)
            ? read
            : null;
        if (arguments.ContainsKey("value") && value is null)
            throw new ComputerUseException("computer_arguments_invalid", "value must be a finite number.");
        if (operation == ComputerOperations.SetRange && value is null)
            throw new ComputerUseException("computer_arguments_invalid", "set_range needs value, a number within the element's min and max.");
        if (operation != ComputerOperations.SetRange && value is not null)
            throw new ComputerUseException("computer_arguments_invalid", "value works only with operation=set_range.");
        return (operation, value);
    }

    /// <summary>
    /// Checks the operation against what the element offers now. <c>select</c> stands for the other
    /// selection operations, and an expandable element offers expand and collapse whatever its state.
    /// </summary>
    private static void CheckOperation(string app, string id, DesktopElement element, string operation, double? value)
    {
        var offered = element.Actions?.Operations ?? [];
        var needed = operation switch
        {
            ComputerOperations.AddToSelection or ComputerOperations.RemoveFromSelection => ComputerOperations.Select,
            ComputerOperations.Expand or ComputerOperations.Collapse when element.Actions?.Expanded is not null =>
                offered.Contains(ComputerOperations.Expand) ? ComputerOperations.Expand : ComputerOperations.Collapse,
            _ => operation,
        };
        if (!offered.Contains(needed))
            throw new ComputerUseException("computer_operation_unsupported",
                $"Element {id} of {app} does not offer {operation}" + (offered.Count > 0 ? $"; it offers {string.Join(", ", offered)}." : "."));
        if (value is { } number && (number < element.Actions!.Minimum || number > element.Actions.Maximum))
            throw new ComputerUseException("computer_arguments_invalid",
                $"value must lie between {element.Actions.Minimum} and {element.Actions.Maximum} for element {id}.");
    }

    private static (int X, int Y) ScrollSteps(JsonObject arguments)
    {
        var amount = OptionalInt(arguments, "amount") ?? 3;
        if (amount is < 1 or > ComputerLimits.MaxScrollAmount)
            throw new ComputerUseException("computer_arguments_invalid", $"amount must be 1 to {ComputerLimits.MaxScrollAmount}.");
        return Text(arguments, "direction") switch
        {
            "up" => (0, -amount),
            "down" => (0, amount),
            "left" => (-amount, 0),
            "right" => (amount, 0),
            _ => throw new ComputerUseException("computer_arguments_invalid", "scroll needs direction up, down, left or right."),
        };
    }
}
