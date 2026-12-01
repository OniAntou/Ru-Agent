using System.Text.Json.Nodes;
using RuAgent.Protocol;

namespace RuAgent.Broker.Tools.Computer;

/// <summary>
/// Executes <c>computer</c> actions (ADR 0031): session app grants, one controlling
/// run, screenshot-relative coordinates, target checks before every input event,
/// and the emergency stop. Policy decided whether the action may run at all; this
/// class decides which window it may reach.
/// </summary>
public sealed partial class ComputerUseService
{
    public static readonly TimeSpan OwnerIdleTimeout = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan SettleDelay = TimeSpan.FromMilliseconds(250);

    private readonly IDesktopController _desktop;
    private readonly IComputerStopHotkey _hotkey;
    private readonly IAgentCursor _cursor;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _actionGate = new(1, 1);
    private readonly object _gate = new();
    private readonly Dictionary<string, HashSet<string>> _grants = new(StringComparer.Ordinal);
    private readonly Dictionary<int, Shot> _shots = [];
    private readonly Dictionary<string, WindowShot> _windowShots = new(StringComparer.Ordinal);
    private string? _ownerRunId;
    private DateTimeOffset _ownerLastUse;
    private string? _stoppedRunId;
    private CancellationTokenSource? _inFlight;

    private sealed record Shot(PixelRect Monitor, int Width, int Height);

    public ComputerUseService(IDesktopController desktop, IComputerStopHotkey hotkey, TimeProvider? time = null, IAgentCursor? cursor = null)
    {
        _desktop = desktop ?? throw new ArgumentNullException(nameof(desktop));
        _hotkey = hotkey ?? throw new ArgumentNullException(nameof(hotkey));
        _time = time ?? TimeProvider.System;
        _cursor = cursor ?? AgentCursor.None;
        _hotkey.Pressed += OnStopPressed;
    }

    /// <summary>The run that currently controls the desktop, if any.</summary>
    public string? OwnerRunId
    {
        get { lock (_gate) return _ownerRunId; }
    }

    /// <summary>Raised with the controlling run's id when the user presses the stop hotkey.</summary>
    public event Action<string>? StopRequested;

    public IReadOnlySet<string> Grants(string sessionId)
    {
        lock (_gate)
        {
            return _grants.TryGetValue(sessionId, out var apps)
                ? new HashSet<string>(apps, StringComparer.Ordinal)
                : new HashSet<string>(StringComparer.Ordinal);
        }
    }

    public void RemoveSession(string sessionId)
    {
        lock (_gate) _grants.Remove(sessionId);
    }

    /// <summary>Ends a run's control so another run can take the desktop at once.</summary>
    public void ReleaseRun(string runId)
    {
        lock (_gate)
        {
            if (_ownerRunId == runId) ClearOwner();
            if (_stoppedRunId == runId) _stoppedRunId = null;
        }
    }

    public async ValueTask<ToolExecutionOutcome> ExecuteAsync(
        string runId,
        string sessionId,
        bool fullAccess,
        bool imageInputAccepted,
        JsonObject arguments,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        ArgumentNullException.ThrowIfNull(arguments);
        await _actionGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var inFlight = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            Acquire(runId, inFlight);
            try
            {
                // One action stays on one thread: the controller sets a per-thread DPI context.
                return await Task.Run(
                    () => Execute(sessionId, fullAccess, imageInputAccepted, arguments, inFlight.Token),
                    inFlight.Token).ConfigureAwait(false);
            }
            catch (ComputerUseException error)
            {
                return ToolExecutionOutcome.Failed(error.Code, error.Detail);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && IsStopped(runId))
            {
                return ToolExecutionOutcome.Failed("computer_stopped_by_user",
                    $"The user pressed {ComputerStopHotkey.Description} to stop computer use.");
            }
            finally
            {
                lock (_gate)
                {
                    if (_inFlight == inFlight) _inFlight = null;
                    if (_ownerRunId == runId) _ownerLastUse = _time.GetUtcNow();
                }
            }
        }
        catch (ComputerUseException error)
        {
            return ToolExecutionOutcome.Failed(error.Code, error.Detail);
        }
        finally
        {
            _actionGate.Release();
        }
    }

    private void Acquire(string runId, CancellationTokenSource inFlight)
    {
        if (!_hotkey.EnsureRegistered())
            throw new ComputerUseException("computer_stop_unavailable",
                $"The {ComputerStopHotkey.Description} stop hotkey could not be registered, so computer use stays off.");
        lock (_gate)
        {
            if (_stoppedRunId == runId)
                throw new ComputerUseException("computer_stopped_by_user",
                    $"The user pressed {ComputerStopHotkey.Description} to stop computer use for this run.");
            var now = _time.GetUtcNow();
            if (_ownerRunId is not null && _ownerRunId != runId && now - _ownerLastUse < OwnerIdleTimeout)
                throw new ComputerUseException("computer_busy", "Another run is controlling the desktop.");
            if (_ownerRunId != runId)
            {
                ClearOwner();
                _ownerRunId = runId;
            }

            _ownerLastUse = now;
            _inFlight = inFlight;
        }
    }

    private void ClearOwner()
    {
        if (_ownerRunId is not null) _cursor.Hide();
        _ownerRunId = null;
        _shots.Clear();
        _windowShots.Clear();
    }

    private bool IsStopped(string runId)
    {
        lock (_gate) return _stoppedRunId == runId;
    }

    private void OnStopPressed()
    {
        string? owner;
        lock (_gate)
        {
            owner = _ownerRunId;
            if (owner is null) return;
            _stoppedRunId = owner;
            _inFlight?.Cancel();
        }

        _cursor.Hide();

        StopRequested?.Invoke(owner);
    }

    private ToolExecutionOutcome Execute(
        string sessionId, bool fullAccess, bool imageInputAccepted, JsonObject arguments, CancellationToken cancellationToken)
    {
        if (!_desktop.IsInputDesktopAvailable())
            throw new ComputerUseException("computer_desktop_unavailable", "The desktop is locked or a secure prompt is showing.");
        var action = Text(arguments, "action");
        var background = IsBackground(action, arguments);
        return action switch
        {
            ComputerActions.List => List(sessionId, fullAccess),
            ComputerActions.RequestAccess => RequestAccess(sessionId, arguments, cancellationToken),
            ComputerActions.Screenshot when background => BackgroundScreenshot(sessionId, fullAccess, imageInputAccepted, arguments),
            ComputerActions.Screenshot => Screenshot(sessionId, fullAccess, imageInputAccepted, arguments),
            ComputerActions.Zoom => Zoom(sessionId, fullAccess, imageInputAccepted, arguments),
            ComputerActions.Inspect when background => BackgroundInspect(sessionId, fullAccess, arguments, cancellationToken),
            ComputerActions.Inspect => Inspect(sessionId, fullAccess, arguments, cancellationToken),
            ComputerActions.Batch => Batch(sessionId, fullAccess, imageInputAccepted, arguments, cancellationToken),
            ComputerActions.ClipboardRead => ClipboardRead(),
            _ => ExecuteStep(action, sessionId, fullAccess, arguments, cancellationToken),
        };
    }

    /// <summary>The actions a <c>batch</c> may run; each checks its target as a single call would.</summary>
    private ToolExecutionOutcome ExecuteStep(
        string? action, string sessionId, bool fullAccess, JsonObject arguments, CancellationToken cancellationToken) => action switch
    {
        _ when IsBackground(action, arguments) => BackgroundInput(action!, sessionId, fullAccess, arguments, cancellationToken),
        ComputerActions.Focus => Focus(sessionId, fullAccess, arguments),
        ComputerActions.Wait => Wait(sessionId, fullAccess, arguments, cancellationToken),
        ComputerActions.Click or ComputerActions.Move or ComputerActions.Scroll or ComputerActions.Drag =>
            Pointer(action, sessionId, fullAccess, arguments, cancellationToken),
        ComputerActions.Type or ComputerActions.Key => Keyboard(action, sessionId, fullAccess, arguments, cancellationToken),
        ComputerActions.ClipboardWrite => ClipboardWrite(arguments),
        _ => throw new ComputerUseException("computer_action_invalid", "Unknown computer action."),
    };

    /// <summary>
    /// Runs up to <see cref="ComputerLimits.MaxBatchSteps"/> input actions in one tool call (ADR 0031
    /// amendment 2026-11-25). The steps run inside this one action, under the same controlling run
    /// and stop hotkey, and each resolves and checks its target window exactly as a single call
    /// does; the batch stops at the first failure. The last step may be a screenshot (amendment
    /// 2026-12-01): its image is the batch's image, so an action and a look at its result cost one
    /// model step instead of two.
    /// </summary>
    private ToolExecutionOutcome Batch(
        string sessionId, bool fullAccess, bool imageInputAccepted, JsonObject arguments, CancellationToken cancellationToken)
    {
        if (arguments["steps"] is not JsonArray steps || steps.Count == 0 || steps.Count > ComputerLimits.MaxBatchSteps)
            throw new ComputerUseException("computer_arguments_invalid", $"batch needs steps: 1 to {ComputerLimits.MaxBatchSteps} actions.");
        var parsed = new List<(string Action, JsonObject Arguments)>(steps.Count);
        foreach (var item in steps)
        {
            if (item is not JsonObject step || Text(step, "action") is not { } stepAction || !ComputerActions.Batchable.Contains(stepAction))
                throw new ComputerUseException("computer_arguments_invalid",
                    "batch steps may use " + string.Join(", ", ComputerActions.Batchable) + "; request_access, zoom, inspect, list, clipboard_read and batch cannot be nested.");
            if (stepAction == ComputerActions.Screenshot && parsed.Count != steps.Count - 1)
                throw new ComputerUseException("computer_arguments_invalid", "screenshot may only be the last batch step.");
            parsed.Add((stepAction, step));
        }

        // A text-only model is refused before any input, not after the steps ran.
        if (!imageInputAccepted && parsed[^1].Action == ComputerActions.Screenshot)
            throw new ComputerUseException("image_unsupported_by_model",
                "The pinned model does not accept images; end the batch without a screenshot and use inspect.");

        var results = new JsonArray();
        ToolOutputImage? image = null;
        for (var index = 0; index < parsed.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (stepAction, stepArguments) = parsed[index];
            ToolExecutionOutcome step;
            try
            {
                step = stepAction == ComputerActions.Screenshot
                    ? IsBackground(stepAction, stepArguments)
                        ? BackgroundScreenshot(sessionId, fullAccess, imageInputAccepted, stepArguments)
                        : Screenshot(sessionId, fullAccess, imageInputAccepted, stepArguments)
                    : ExecuteStep(stepAction, sessionId, fullAccess, stepArguments, cancellationToken);
            }
            catch (ComputerUseException error)
            {
                throw new ComputerUseException(error.Code, $"Step {index + 1} ({stepAction}): {error.Detail}");
            }

            var output = step.Output.DeepClone() as JsonObject ?? new JsonObject();
            output["step"] = index + 1;
            results.Add(output);
            image = step.Image ?? image;
        }

        var batch = new JsonObject { ["action"] = ComputerActions.Batch, ["step_count"] = results.Count, ["steps"] = results };
        if (image is null)
            return ToolExecutionOutcome.Succeeded(batch, ToolVerificationStates.NotRequired, $"Ran {results.Count} computer steps.");
        batch["media_type"] = image.MediaType;
        return new ToolExecutionOutcome(ToolResultStatuses.Succeeded, batch, null,
            $"Ran {results.Count} computer steps; the last one's screenshot is attached.",
            ToolVerificationStates.NotRequired, Image: image);
    }

    private ToolExecutionOutcome ClipboardRead()
    {
        var text = _desktop.ReadClipboardText();
        var output = new JsonObject { ["action"] = ComputerActions.ClipboardRead };
        if (text is null)
        {
            output["empty"] = true;
            return ToolExecutionOutcome.Succeeded(output, ToolVerificationStates.NotRequired, "The clipboard holds no text.");
        }

        output["text"] = Bound(text, ComputerLimits.MaxClipboardChars);
        if (text.Length > ComputerLimits.MaxClipboardChars) output["truncated_from"] = text.Length;
        return ToolExecutionOutcome.Succeeded(output, ToolVerificationStates.NotRequired, "Read the clipboard text.");
    }

    private ToolExecutionOutcome ClipboardWrite(JsonObject arguments)
    {
        var text = Text(arguments, "text");
        if (string.IsNullOrEmpty(text) || text.Length > ComputerLimits.MaxClipboardChars)
            throw new ComputerUseException("computer_arguments_invalid", $"clipboard_write needs text of 1 to {ComputerLimits.MaxClipboardChars} characters.");
        _desktop.WriteClipboardText(text);
        return ToolExecutionOutcome.Succeeded(
            new JsonObject { ["action"] = ComputerActions.ClipboardWrite, ["characters"] = text.Length },
            ToolVerificationStates.NotRequired,
            "Clipboard text set.");
    }

    private ToolExecutionOutcome List(string sessionId, bool fullAccess)
    {
        var grants = Grants(sessionId);
        var ruHosts = _desktop.RuHostProcessIds();
        var monitors = new JsonArray(_desktop.Monitors().Select(monitor => (JsonNode)new JsonObject
        {
            ["monitor"] = monitor.Index,
            ["primary"] = monitor.Primary,
            ["width"] = monitor.Bounds.Width,
            ["height"] = monitor.Bounds.Height,
        }).ToArray());
        var apps = new JsonArray(_desktop.Windows()
            .GroupBy(window => window.AppName, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group =>
            {
                var granted = grants.Contains(group.Key);
                var isProtected = ComputerProtectedApps.IsProtected(group.Key) || group.Any(window => ruHosts.Contains(window.ProcessId));
                var entry = new JsonObject
                {
                    ["app"] = group.Key,
                    ["access"] = isProtected ? "protected"
                        : granted ? "granted" : fullAccess ? "full_access" : "not_granted",
                    ["windows"] = group.Count(),
                };
                // Titles carry content, so they appear only where the user granted access.
                if ((granted || fullAccess) && !isProtected)
                    entry["titles"] = new JsonArray(group.Select(window => (JsonNode)Bound(window.Title, 120)).Take(8).ToArray());
                return (JsonNode)entry;
            })
            .ToArray());
        return ToolExecutionOutcome.Succeeded(
            new JsonObject
            {
                ["monitors"] = monitors,
                ["apps"] = apps,
                ["granted"] = new JsonArray(grants.Order(StringComparer.Ordinal).Select(app => (JsonNode)app).ToArray()),
                ["stop_hotkey"] = ComputerStopHotkey.Description,
            },
            ToolVerificationStates.NotRequired,
            "Monitors and apps listed.");
    }

    private ToolExecutionOutcome RequestAccess(string sessionId, JsonObject arguments, CancellationToken cancellationToken)
    {
        var requested = (arguments["apps"] as JsonArray ?? [])
            .Select(item => ComputerProtectedApps.Normalize(item?.GetValue<string>()))
            .ToArray();
        if (requested.Length == 0 || requested.Any(app => app is null))
            throw new ComputerUseException("computer_apps_invalid", "apps must name executables such as notepad.exe.");
        if (requested.FirstOrDefault(ComputerProtectedApps.IsProtected) is { } protectedApp)
            throw new ComputerUseException("computer_app_protected", $"{protectedApp} can never be controlled.");
        var launch = arguments["launch"] is JsonValue launchValue && launchValue.TryGetValue<bool>(out var flag) && flag;
        if (launch && requested.FirstOrDefault(ComputerLaunchPolicy.IsLaunchRefused) is { } refused)
            throw new ComputerUseException("computer_launch_refused",
                $"{refused} is a shell, interpreter or script host, so computer use never starts it.");
        lock (_gate)
        {
            if (!_grants.TryGetValue(sessionId, out var apps))
                _grants[sessionId] = apps = new HashSet<string>(StringComparer.Ordinal);
            foreach (var app in requested) apps.Add(app!);
        }

        var running = _desktop.Windows().Select(window => window.AppName).ToHashSet(StringComparer.Ordinal);
        var missing = requested.Where(app => !running.Contains(app!)).Select(app => app!).ToList();
        var output = new JsonObject { ["granted"] = new JsonArray(requested.Select(app => (JsonNode)app!).ToArray()) };
        if (launch && missing.Count > 0)
        {
            var launched = new JsonArray();
            var failed = new JsonArray();
            foreach (var app in missing.ToArray())
            {
                if (_desktop.Launch(app) is { } reason)
                {
                    failed.Add(new JsonObject { ["app"] = app, ["reason"] = reason });
                    continue;
                }

                launched.Add(app);
            }

            // A started app needs a moment for its first window; wait for each, bounded.
            var deadline = Environment.TickCount64 + ComputerLimits.LaunchWaitMilliseconds;
            while (launched.Count > 0 && Environment.TickCount64 < deadline)
            {
                running = _desktop.Windows().Select(window => window.AppName).ToHashSet(StringComparer.Ordinal);
                if (launched.All(app => running.Contains(app!.GetValue<string>()))) break;
                cancellationToken.WaitHandle.WaitOne(200);
                cancellationToken.ThrowIfCancellationRequested();
            }

            missing = requested.Where(app => !running.Contains(app!)).Select(app => app!).ToList();
            output["launched"] = launched;
            if (failed.Count > 0) output["launch_failed"] = failed;
        }

        output["not_running"] = new JsonArray(missing.Select(app => (JsonNode)app).ToArray());
        return ToolExecutionOutcome.Succeeded(output, ToolVerificationStates.NotRequired,
            launch ? "Computer access granted and apps started for this session." : "Computer access granted for this session.");
    }

    private ToolExecutionOutcome Focus(string sessionId, bool fullAccess, JsonObject arguments)
    {
        var app = RequiredApp(arguments, ComputerActions.Focus);
        var target = BringAppToFront(sessionId, fullAccess, app);
        Thread.Sleep(SettleDelay);
        return ToolExecutionOutcome.Succeeded(
            new JsonObject { ["action"] = ComputerActions.Focus, ["app"] = app, ["title"] = Bound(target.Title, 120) },
            ToolVerificationStates.NotRequired,
            $"Brought {app} to the front.");
    }

    /// <summary>A granted, unprotected app's top window: the only window an <c>app</c> argument may name.</summary>
    private DesktopWindow GrantedTopWindow(string sessionId, bool fullAccess, string app)
    {
        if (ComputerProtectedApps.IsProtected(app))
            throw new ComputerUseException("computer_app_protected", $"{app} can never be controlled.");
        if (!fullAccess && !Grants(sessionId).Contains(app))
            throw new ComputerUseException("computer_app_not_granted", $"{app} has no access in this session; call request_access with it first.");
        var window = _desktop.TopWindowOf(app)
            ?? throw new ComputerUseException("computer_app_not_running", $"{app} has no window.");
        return RequireTarget(window, Grants(sessionId), fullAccess);
    }

    private DesktopWindow BringAppToFront(string sessionId, bool fullAccess, string app)
    {
        var target = GrantedTopWindow(sessionId, fullAccess, app);
        if (!_desktop.BringToForeground(target.Handle))
            throw new ComputerUseException("computer_focus_refused", $"Windows did not bring {app} to the front; ask the user to switch to it.");
        return target;
    }

    private static string RequiredApp(JsonObject arguments, string action) =>
        ComputerProtectedApps.Normalize(Text(arguments, "app"))
        ?? throw new ComputerUseException("computer_arguments_invalid", $"{action} needs app, an executable name such as notepad.exe.");

    private ToolExecutionOutcome Screenshot(string sessionId, bool fullAccess, bool imageInputAccepted, JsonObject arguments)
    {
        if (!imageInputAccepted)
            throw new ComputerUseException("image_unsupported_by_model",
                "The pinned model does not accept images. Use action=inspect with a granted app to read its visible UI elements and clickable coordinates; list, focus, type, key and wait also work without images.");
        var monitor = FindMonitor(arguments);
        var (pixels, masked) = CaptureMasked(sessionId, fullAccess, monitor);
        var (width, height) = ComputerGeometry.ScreenshotSize(monitor.Bounds, ComputerLimits.MaxScreenshotEdge);
        var png = ScreenshotEncoder.EncodePng(pixels, monitor.Bounds.Width, monitor.Bounds.Height, width, height);
        while (png.Length > ToolOutputImage.MaximumBytes && width > 320)
        {
            (width, height) = (width * 3 / 4, Math.Max(1, height * 3 / 4));
            png = ScreenshotEncoder.EncodePng(pixels, monitor.Bounds.Width, monitor.Bounds.Height, width, height);
        }

        lock (_gate) _shots[monitor.Index] = new Shot(monitor.Bounds, width, height);
        var output = new JsonObject
        {
            ["monitor"] = monitor.Index,
            ["width"] = width,
            ["height"] = height,
            ["masked"] = masked,
            ["media_type"] = "image/png",
        };
        return new ToolExecutionOutcome(ToolResultStatuses.Succeeded, output, null, "Screenshot captured.",
            ToolVerificationStates.NotRequired, Image: new ToolOutputImage("image/png", png));
    }

    /// <summary>
    /// Captures a monitor and, in standard, blacks out every pixel outside the visible part of a
    /// granted window. A window that moves, opens or closes during the capture must not show
    /// through, so only pixels the window lists before and after the capture both allow remain.
    /// </summary>
    private (byte[] Pixels, bool Masked) CaptureMasked(string sessionId, bool fullAccess, DesktopMonitor monitor)
    {
        var before = fullAccess ? null : _desktop.Windows();
        var pixels = _desktop.Capture(monitor.Bounds);
        if (fullAccess) return (pixels, false);
        var after = _desktop.Windows();
        var grants = Grants(sessionId);
        var ruHosts = _desktop.RuHostProcessIds();
        bool Allowed(DesktopWindow window) => grants.Contains(window.AppName)
            && !ComputerProtectedApps.IsProtected(window.AppName) && !ruHosts.Contains(window.ProcessId);
        ComputerGeometry.MaskOutside(pixels, monitor.Bounds, ComputerGeometry.VisibleAllowedRegions(before!, Allowed, monitor.Bounds));
        ComputerGeometry.MaskOutside(pixels, monitor.Bounds, ComputerGeometry.VisibleAllowedRegions(after, Allowed, monitor.Bounds));
        return (pixels, true);
    }

    /// <summary>
    /// Returns one region of a monitor's latest screenshot at up to full physical resolution
    /// (ADR 0031 amendment 2026-11-25), masked like a screenshot. The region is given in that
    /// screenshot's pixels and the screenshot frame is kept, so pointer coordinates stay in it.
    /// </summary>
    private ToolExecutionOutcome Zoom(string sessionId, bool fullAccess, bool imageInputAccepted, JsonObject arguments)
    {
        if (!imageInputAccepted)
            throw new ComputerUseException("image_unsupported_by_model",
                "The pinned model does not accept images. Use action=inspect with a granted app to read its visible UI elements.");
        var monitor = FindMonitor(arguments);
        Shot shot;
        lock (_gate)
        {
            if (!_shots.TryGetValue(monitor.Index, out shot!))
                throw new ComputerUseException("computer_screenshot_required",
                    $"Take a screenshot of monitor {monitor.Index} first; the zoom region is in pixels of that screenshot.");
        }

        if (shot.Monitor != monitor.Bounds)
            throw new ComputerUseException("computer_display_changed", "The monitor layout changed; take a new screenshot.");
        int x = Int(arguments, "x"), y = Int(arguments, "y"), w = Int(arguments, "w"), h = Int(arguments, "h");
        if (w < ComputerLimits.MinZoomEdge || h < ComputerLimits.MinZoomEdge || x < 0 || y < 0 || x + w > shot.Width || y + h > shot.Height)
            throw new ComputerUseException("computer_point_outside_screenshot",
                $"The zoom region must lie inside the {shot.Width}x{shot.Height} screenshot and be at least {ComputerLimits.MinZoomEdge} px on each side.");

        // The region's physical pixels: scale the screenshot rectangle back to the monitor.
        var region = new PixelRect(
            monitor.Bounds.Left + (int)Math.Floor((double)x * monitor.Bounds.Width / shot.Width),
            monitor.Bounds.Top + (int)Math.Floor((double)y * monitor.Bounds.Height / shot.Height),
            monitor.Bounds.Left + (int)Math.Ceiling((double)(x + w) * monitor.Bounds.Width / shot.Width),
            monitor.Bounds.Top + (int)Math.Ceiling((double)(y + h) * monitor.Bounds.Height / shot.Height)).Intersect(monitor.Bounds);
        var (pixels, masked) = CaptureMasked(sessionId, fullAccess, monitor);
        var cropped = new byte[region.Width * region.Height * 4];
        for (var row = 0; row < region.Height; row++)
        {
            Buffer.BlockCopy(
                pixels,
                (((region.Top - monitor.Bounds.Top + row) * monitor.Bounds.Width) + (region.Left - monitor.Bounds.Left)) * 4,
                cropped,
                row * region.Width * 4,
                region.Width * 4);
        }

        var (width, height) = ComputerGeometry.ScreenshotSize(region, ComputerLimits.MaxScreenshotEdge);
        var png = ScreenshotEncoder.EncodePng(cropped, region.Width, region.Height, width, height);
        while (png.Length > ToolOutputImage.MaximumBytes && width > 320)
        {
            (width, height) = (width * 3 / 4, Math.Max(1, height * 3 / 4));
            png = ScreenshotEncoder.EncodePng(cropped, region.Width, region.Height, width, height);
        }

        var output = new JsonObject
        {
            ["action"] = ComputerActions.Zoom,
            ["monitor"] = monitor.Index,
            ["x"] = x,
            ["y"] = y,
            ["w"] = w,
            ["h"] = h,
            ["width"] = width,
            ["height"] = height,
            ["masked"] = masked,
            ["media_type"] = "image/png",
        };
        return new ToolExecutionOutcome(ToolResultStatuses.Succeeded, output, null,
            "Zoomed screenshot region captured; pointer coordinates stay in the screenshot's frame.",
            ToolVerificationStates.NotRequired, Image: new ToolOutputImage("image/png", png));
    }

    private ToolExecutionOutcome Pointer(
        string action, string sessionId, bool fullAccess, JsonObject arguments, CancellationToken cancellationToken)
    {
        var modifiers = Modifiers(arguments, action);
        return PointerCore(action, sessionId, fullAccess, arguments, modifiers, cancellationToken);
    }

    /// <summary>
    /// Presses modifiers only once the pointer's target passed every check: key events reach the
    /// foreground window, so the granted target is brought to the front first and must hold it
    /// (decision 4). The keys are released in a finally block, so none stays held after the
    /// action, a stop, a denial or a target change.
    /// </summary>
    private void HoldModifiers(IReadOnlyList<ushort> modifiers, DesktopWindow target)
    {
        if (_desktop.ForegroundWindow()?.Handle != target.Handle)
        {
            if (!_desktop.BringToForeground(target.Handle))
                throw new ComputerUseException("computer_focus_refused",
                    $"Windows did not bring {target.AppName} to the front, so its modifier keys were not pressed.");
            Thread.Sleep(SettleDelay);
        }

        var foreground = _desktop.ForegroundWindow();
        if (foreground?.Handle != target.Handle)
            throw new ComputerUseException("computer_focus_refused",
                $"{target.AppName} did not keep the keyboard focus, so its modifier keys were not pressed.");
        _desktop.SetModifiers(modifiers, down: true);
    }

    /// <summary>Parses <c>modifiers</c> such as <c>shift</c> or <c>ctrl+shift</c>; only ctrl, shift and alt may be held.</summary>
    private static IReadOnlyList<ushort> Modifiers(JsonObject arguments, string action)
    {
        if (Text(arguments, "modifiers") is not { } text) return [];
        if (action == ComputerActions.Move)
            throw new ComputerUseException("computer_arguments_invalid", "modifiers apply to click, drag and scroll.");
        var keys = new List<ushort>();
        foreach (var part in text.Split('+', StringSplitOptions.TrimEntries))
        {
            ushort key = part.ToLowerInvariant() switch
            {
                "ctrl" or "control" => KeyChord.Control,
                "shift" => KeyChord.Shift,
                "alt" => KeyChord.Alt,
                _ => throw new ComputerUseException("computer_arguments_invalid", "modifiers may combine ctrl, shift and alt, such as ctrl+shift."),
            };
            if (keys.Contains(key))
                throw new ComputerUseException("computer_arguments_invalid", "each modifier may appear once.");
            keys.Add(key);
        }

        return keys;
    }

    private ToolExecutionOutcome PointerCore(
        string action, string sessionId, bool fullAccess, JsonObject arguments, IReadOnlyList<ushort> modifiers,
        CancellationToken cancellationToken)
    {
        var monitor = FindMonitor(arguments);
        Shot shot;
        lock (_gate)
        {
            if (!_shots.TryGetValue(monitor.Index, out shot!))
                throw new ComputerUseException("computer_screenshot_required",
                    $"Take a screenshot of monitor {monitor.Index} first; coordinates are pixels of that screenshot.");
        }

        if (shot.Monitor != monitor.Bounds)
            throw new ComputerUseException("computer_display_changed", "The monitor layout changed; take a new screenshot.");
        var (x, y) = ComputerGeometry.ToPhysical(shot.Monitor, shot.Width, shot.Height, Int(arguments, "x"), Int(arguments, "y"));
        var grants = Grants(sessionId);
        nint AuthorizeTargetAt(int targetX, int targetY) =>
            RequireTarget(_desktop.RootWindowAt(targetX, targetY), grants, fullAccess).Handle;
        var target = RequireTarget(_desktop.RootWindowAt(x, y), grants, fullAccess);
        // Every argument and the drag destination are checked before any modifier goes down.
        (int DeltaX, int DeltaY) scroll = default;
        (int X, int Y) destination = default;
        if (action == ComputerActions.Scroll)
        {
            var amount = (OptionalInt(arguments, "amount") ?? 3) * 120;
            scroll = Text(arguments, "direction") switch
            {
                "up" => (0, amount),
                "down" => (0, -amount),
                "left" => (-amount, 0),
                "right" => (amount, 0),
                _ => throw new ComputerUseException("computer_arguments_invalid", "scroll needs direction up, down, left or right."),
            };
        }
        else if (action == ComputerActions.Drag)
        {
            destination = ComputerGeometry.ToPhysical(shot.Monitor, shot.Width, shot.Height,
                Int(arguments, "to_x"), Int(arguments, "to_y"));
            RequireTarget(_desktop.RootWindowAt(destination.X, destination.Y), grants, fullAccess);
        }

        cancellationToken.ThrowIfCancellationRequested();
        _cursor.Show(x, y, target.AppName, background: false, press: action == ComputerActions.Click);
        var holding = modifiers.Count > 0;
        if (holding) HoldModifiers(modifiers, target);
        try
        {
            switch (action)
            {
                case ComputerActions.Click:
                    _desktop.Click(x, y, Button(arguments), OptionalInt(arguments, "count") ?? 1, target.Handle);
                    break;
                case ComputerActions.Move:
                    _desktop.MovePointer(x, y);
                    break;
                case ComputerActions.Scroll:
                    _desktop.Scroll(x, y, scroll.DeltaX, scroll.DeltaY, AuthorizeTargetAt);
                    break;
                default:
                    _desktop.Drag(x, y, destination.X, destination.Y, AuthorizeTargetAt, cancellationToken);
                    _cursor.Show(destination.X, destination.Y, target.AppName, background: false, press: false);
                    break;
            }
        }
        finally
        {
            if (holding) _desktop.SetModifiers(modifiers, down: false);
        }

        return Done(action, target);
    }

    private ToolExecutionOutcome Keyboard(
        string action, string sessionId, bool fullAccess, JsonObject arguments, CancellationToken cancellationToken)
    {
        var grants = Grants(sessionId);
        var app = Text(arguments, "app") is null ? null : RequiredApp(arguments, action);
        if (app is not null)
        {
            BringAppToFront(sessionId, fullAccess, app);
            Thread.Sleep(SettleDelay);
        }

        var foreground = _desktop.ForegroundWindow();
        if (foreground is not null && IsProtectedWindow(foreground))
            throw new ComputerUseException("computer_app_protected",
                $"{foreground.AppName} has the keyboard focus and can never be controlled; pass app with {action}, or call focus first.");
        if (app is not null && foreground?.AppName != app)
            throw new ComputerUseException("computer_focus_refused", $"{app} did not keep the keyboard focus; ask the user to switch to it.");
        var target = RequireTarget(foreground, grants, fullAccess);
        if (action == ComputerActions.Type)
        {
            var text = Text(arguments, "text");
            if (string.IsNullOrEmpty(text) || text.Length > ComputerLimits.MaxTypeChars)
                throw new ComputerUseException("computer_arguments_invalid", $"type needs text of 1 to {ComputerLimits.MaxTypeChars} characters.");
            _desktop.TypeText(text, target.Handle, cancellationToken);
        }
        else
        {
            var chord = KeyChord.Parse(Text(arguments, "keys"));
            // The Windows key opens the shell, which belongs to Explorer.
            if (chord.UsesWindowsKey && !fullAccess && !grants.Contains("explorer.exe"))
                throw new ComputerUseException("computer_key_not_allowed", "The Windows key needs access to explorer.exe.");
            _desktop.PressChord(chord, target.Handle);
        }

        return Done(action, target);
    }

    private DesktopWindow RequireTarget(DesktopWindow? window, IReadOnlySet<string> grants, bool fullAccess)
    {
        if (window is null)
            throw new ComputerUseException("computer_target_unknown", "No window is at that point or in the foreground.");
        if (IsProtectedWindow(window))
            throw new ComputerUseException("computer_app_protected", $"{window.AppName} can never be controlled.");
        if (!fullAccess && !grants.Contains(window.AppName))
            throw new ComputerUseException("computer_app_not_granted",
                $"{window.AppName} has no access in this session; call request_access with it first.");
        if (_desktop.IsShieldedFromInput(window.ProcessId))
            throw new ComputerUseException("computer_target_elevated",
                $"{window.AppName} runs with higher rights than Ru, so Windows would ignore the input.");
        return window;
    }

    /// <summary>
    /// Reads the visible UI Automation elements of a granted app's window (ADR 0031,
    /// amended 2026-11-05). Only elements whose centre lies in the window's own visible
    /// region before and after the read are returned, so hidden tabs, covered parts and
    /// other windows never leak, matching what a masked screenshot shows. Coordinates
    /// use the monitor's screenshot frame, which this action establishes for pointer input.
    /// </summary>
    private ToolExecutionOutcome Inspect(string sessionId, bool fullAccess, JsonObject arguments, CancellationToken cancellationToken)
    {
        var window = GrantedTopWindow(sessionId, fullAccess, RequiredApp(arguments, ComputerActions.Inspect));
        var centreX = window.Bounds.Left + window.Bounds.Width / 2;
        var centreY = window.Bounds.Top + window.Bounds.Height / 2;
        var monitor = _desktop.Monitors().FirstOrDefault(candidate => candidate.Bounds.Contains(centreX, centreY))
            ?? throw new ComputerUseException("computer_window_not_visible",
                $"{window.AppName} has no window on a monitor; call focus with it first.");
        bool OwnWindow(DesktopWindow candidate) => candidate.Handle == window.Handle;
        var before = ComputerGeometry.VisibleAllowedRegions(_desktop.Windows(), OwnWindow, monitor.Bounds);
        if (before.Count == 0)
            throw new ComputerUseException("computer_window_not_visible",
                $"{window.AppName} is covered or minimized. Inspect it with mode=background, which reads a covered window without " +
                "taking the user's screen; call focus only when the user can spare it, and restore a minimized window that way.");
        var elements = _desktop.Elements(window.Handle, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var after = ComputerGeometry.VisibleAllowedRegions(_desktop.Windows(), OwnWindow, monitor.Bounds);

        Shot shot;
        lock (_gate)
        {
            // Reuse the latest screenshot's frame so its coordinates stay valid.
            if (!_shots.TryGetValue(monitor.Index, out shot!) || shot.Monitor != monitor.Bounds)
            {
                var (width, height) = ComputerGeometry.ScreenshotSize(monitor.Bounds, ComputerLimits.MaxScreenshotEdge);
                shot = new Shot(monitor.Bounds, width, height);
                _shots[monitor.Index] = shot;
            }
        }

        var listed = new JsonArray();
        var seen = new HashSet<(string, PixelRect)>();
        var visibleCount = 0;
        foreach (var element in elements)
        {
            if (element.Offscreen || element.Bounds.IsEmpty || !IsWorthListing(element)) continue;
            var x = element.Bounds.Left + element.Bounds.Width / 2;
            var y = element.Bounds.Top + element.Bounds.Height / 2;
            if (!before.Any(region => region.Contains(x, y)) || !after.Any(region => region.Contains(x, y))) continue;
            var name = Bound(element.Name.Trim(), ComputerLimits.MaxElementNameChars);
            if (!seen.Add((name, element.Bounds))) continue;
            visibleCount++;
            if (listed.Count >= ComputerLimits.MaxInspectElements) continue;
            var (shotX, shotY) = ComputerGeometry.ToShot(shot.Monitor, shot.Width, shot.Height, x, y);
            var entry = new JsonObject
            {
                ["role"] = element.Role,
                ["name"] = name,
                ["x"] = shotX,
                ["y"] = shotY,
                ["w"] = Math.Max(1, (int)Math.Round((double)element.Bounds.Width * shot.Width / shot.Monitor.Width)),
                ["h"] = Math.Max(1, (int)Math.Round((double)element.Bounds.Height * shot.Height / shot.Monitor.Height)),
            };
            if (!element.Enabled) entry["enabled"] = false;
            listed.Add(entry);
        }

        var output = new JsonObject
        {
            ["action"] = ComputerActions.Inspect,
            ["app"] = window.AppName,
            ["title"] = Bound(window.Title, 120),
            ["monitor"] = monitor.Index,
            ["width"] = shot.Width,
            ["height"] = shot.Height,
            ["elements"] = listed,
        };
        if (visibleCount > listed.Count) output["truncated_from"] = visibleCount;
        return ToolExecutionOutcome.Succeeded(output, ToolVerificationStates.NotRequired,
            $"Listed {listed.Count} visible elements of {window.AppName}.");
    }

    // Named elements carry meaning; unnamed ones matter only when they take input.
    private static bool IsWorthListing(DesktopElement element) =>
        !string.IsNullOrWhiteSpace(element.Name)
        || element.Role is "Edit" or "ComboBox" or "Button" or "CheckBox" or "RadioButton" or "Hyperlink" or "Document";

    private bool IsProtectedWindow(DesktopWindow window) =>
        ComputerProtectedApps.IsProtected(window.AppName) || _desktop.RuHostProcessIds().Contains(window.ProcessId);

    private ToolExecutionOutcome Wait(string sessionId, bool fullAccess, JsonObject arguments, CancellationToken cancellationToken)
    {
        var milliseconds = OptionalInt(arguments, "ms") ?? 1000;
        if (milliseconds is < ComputerLimits.MinWaitMilliseconds or > ComputerLimits.MaxWaitMilliseconds)
            throw new ComputerUseException("computer_arguments_invalid",
                $"ms must be between {ComputerLimits.MinWaitMilliseconds} and {ComputerLimits.MaxWaitMilliseconds}.");
        // The stop hotkey cancels this token, so a wait never outlives the user's stop.
        cancellationToken.WaitHandle.WaitOne(milliseconds);
        cancellationToken.ThrowIfCancellationRequested();
        var output = new JsonObject { ["action"] = ComputerActions.Wait, ["waited_ms"] = milliseconds };
        if (_desktop.ForegroundWindow() is { } foreground)
        {
            output["focused_app"] = foreground.AppName;
            // Titles carry content, so they appear only where the user granted access.
            if (!IsProtectedWindow(foreground) && (fullAccess || Grants(sessionId).Contains(foreground.AppName)))
                output["focused_title"] = Bound(foreground.Title, 120);
        }

        return ToolExecutionOutcome.Succeeded(output, ToolVerificationStates.NotRequired, $"Waited {milliseconds} ms.");
    }

    private static ToolExecutionOutcome Done(string action, DesktopWindow target)
    {
        Thread.Sleep(SettleDelay);
        return ToolExecutionOutcome.Succeeded(
            new JsonObject { ["action"] = action, ["app"] = target.AppName },
            ToolVerificationStates.NotRequired,
            $"Computer {action} sent to {target.AppName}.");
    }

    private DesktopMonitor FindMonitor(JsonObject arguments)
    {
        var index = OptionalInt(arguments, "monitor") ?? 0;
        return _desktop.Monitors().FirstOrDefault(monitor => monitor.Index == index)
            ?? throw new ComputerUseException("computer_monitor_invalid", $"There is no monitor {index}; call list to see monitors.");
    }

    private static PointerButton Button(JsonObject arguments) => Text(arguments, "button") switch
    {
        null or "left" => PointerButton.Left,
        "right" => PointerButton.Right,
        "middle" => PointerButton.Middle,
        _ => throw new ComputerUseException("computer_arguments_invalid", "button must be left, right or middle."),
    };

    private static string? Text(JsonObject arguments, string name) =>
        arguments[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static int? OptionalInt(JsonObject arguments, string name) =>
        arguments[name] is JsonValue value && value.TryGetValue<int>(out var number) ? number : null;

    private static int Int(JsonObject arguments, string name) =>
        OptionalInt(arguments, name) ?? throw new ComputerUseException("computer_arguments_invalid", $"{name} is required.");

    private static string Bound(string text, int max) => text.Length <= max ? text : text[..max];
}
