using System.Diagnostics;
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
    private readonly IAgentBorder _border;
    private readonly IUserActivity _activity;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _actionGate = new(1, 1);
    private readonly object _gate = new();
    private readonly Dictionary<string, HashSet<string>> _grants = new(StringComparer.Ordinal);
    private readonly Dictionary<int, Shot> _shots = [];
    private readonly Dictionary<string, WindowShot> _windowShots = new(StringComparer.Ordinal);
    // Foreground window frames: a screenshot with mode=foreground and app (ADR 0067 decision 4).
    private readonly Dictionary<string, WindowShot> _foregroundShots = new(StringComparer.Ordinal);
    private string? _ownerRunId;
    private DateTimeOffset _ownerLastUse;
    private string? _stoppedRunId;
    private CancellationTokenSource? _inFlight;
    // Ends control when the owning run's lease is revoked, so the border and cursor go with the run (ADR 0073).
    private CancellationTokenRegistration _ownerEnded;
    // The mode of the action or batch step in progress, which colours the border (ADR 0073).
    private bool _actingInBackground;

    private sealed record Shot(PixelRect Monitor, int Width, int Height);

    /// <param name="activity">
    /// The user's keyboard and mouse activity (ADR 0067 decision 1). Without one, foreground input
    /// fails with <c>computer_activity_unavailable</c>.
    /// </param>
    /// <param name="border">The glowing border around the window Ru works in (ADR 0073).</param>
    public ComputerUseService(
        IDesktopController desktop, IComputerStopHotkey hotkey, TimeProvider? time = null, IAgentCursor? cursor = null,
        IUserActivity? activity = null, IAgentBorder? border = null)
    {
        _desktop = desktop ?? throw new ArgumentNullException(nameof(desktop));
        _hotkey = hotkey ?? throw new ArgumentNullException(nameof(hotkey));
        _time = time ?? TimeProvider.System;
        _cursor = cursor ?? AgentCursor.None;
        _border = border ?? AgentBorder.None;
        _activity = activity ?? UnavailableUserActivity.Instance;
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

    /// <param name="runEnded">
    /// Cancelled when the run's lease ends. Control ends with it, so the border and cursor do not
    /// outlive the run (ADR 0073).
    /// </param>
    public async ValueTask<ToolExecutionOutcome> ExecuteAsync(
        string runId,
        string sessionId,
        bool fullAccess,
        bool imageInputAccepted,
        JsonObject arguments,
        CancellationToken cancellationToken,
        CancellationToken runEnded = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        ArgumentNullException.ThrowIfNull(arguments);
        await _actionGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var inFlight = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            Acquire(runId, inFlight);
            WatchRunEnd(runId, runEnded);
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
                    if (_ownerRunId == runId)
                    {
                        _ownerLastUse = _time.GetUtcNow();
                        ArmIdleTimer();
                    }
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
                _border.Prepare();
            }

            _ownerLastUse = now;
            _inFlight = inFlight;
        }
    }

    /// <summary>Ends the owner's control when its run ends; registered once per owner.</summary>
    private void WatchRunEnd(string runId, CancellationToken runEnded)
    {
        if (!runEnded.CanBeCanceled) return;
        lock (_gate)
        {
            if (_ownerRunId != runId || _ownerEnded.Token.CanBeCanceled) return;
            // A token that already ended runs the callback here, which takes the reentrant gate.
            _ownerEnded = runEnded.Register(() =>
            {
                lock (_gate)
                {
                    if (_ownerRunId == runId) ClearOwner();
                }
            });
        }
    }

    private void ClearOwner()
    {
        if (_ownerRunId is not null)
        {
            _cursor.Hide();
            _border.Hide();
        }

        // Unregister never waits for a callback that is running, which would deadlock on the gate.
        _ownerEnded.Unregister();
        _ownerEnded = default;
        _ownerRunId = null;
        _shots.Clear();
        _windowShots.Clear();
        _foregroundShots.Clear();
        _elementMaps.Clear();
        ForgetActivity();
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
        _border.Hide();

        StopRequested?.Invoke(owner);
    }

    private ToolExecutionOutcome Execute(
        string sessionId, bool fullAccess, bool imageInputAccepted, JsonObject arguments, CancellationToken cancellationToken)
    {
        if (!_desktop.IsInputDesktopAvailable())
            throw new ComputerUseException("computer_desktop_unavailable", "The desktop is locked or a secure prompt is showing.");
        var action = Text(arguments, "action");
        // The watch starts when the run takes the desktop, before its first observation (ADR 0068).
        lock (_gate) EnsureWatch();
        CheckElementArguments(action, arguments);
        var background = IsBackground(action, arguments);
        _actingInBackground = background;
        return action switch
        {
            ComputerActions.List => List(sessionId, fullAccess),
            ComputerActions.RequestAccess => RequestAccess(sessionId, arguments, cancellationToken),
            ComputerActions.Screenshot when background => BackgroundScreenshot(sessionId, fullAccess, imageInputAccepted, arguments),
            ComputerActions.Screenshot => ForegroundScreenshot(sessionId, fullAccess, imageInputAccepted, arguments),
            ComputerActions.Zoom => Zoom(imageInputAccepted, arguments),
            ComputerActions.Inspect when background => BackgroundInspect(sessionId, fullAccess, arguments, cancellationToken),
            ComputerActions.Inspect => Inspect(sessionId, fullAccess, arguments, cancellationToken),
            ComputerActions.Batch => Batch(sessionId, fullAccess, imageInputAccepted, arguments, cancellationToken),
            ComputerActions.ClipboardRead => ClipboardRead(),
            _ => ExecuteStep(action, sessionId, fullAccess, arguments, cancellationToken),
        };
    }

    /// <summary>
    /// Refuses <c>element</c> on an action that does not act on one and <c>changes</c> outside
    /// inspect, so neither is silently ignored (ADR 0067 decisions 2 and 3). Returns true to sit in a switch guard.
    /// </summary>
    private static bool CheckElementArguments(string? action, JsonObject arguments)
    {
        if (arguments.ContainsKey("element") && !ComputerActions.TakesElement(action))
            throw new ComputerUseException("computer_arguments_invalid", "element works with click, scroll, set_value and perform.");
        if ((arguments.ContainsKey("operation") || arguments.ContainsKey("value")) && action != ComputerActions.Perform)
            throw new ComputerUseException("computer_arguments_invalid", "operation and value work only with perform.");
        if (arguments.ContainsKey("changes") && action != ComputerActions.Inspect)
            throw new ComputerUseException("computer_arguments_invalid", "changes works only with inspect.");
        return true;
    }

    /// <summary>The actions a <c>batch</c> may run; each checks its target as a single call would.</summary>
    private ToolExecutionOutcome ExecuteStep(
        string? action, string sessionId, bool fullAccess, JsonObject arguments, CancellationToken cancellationToken) => action switch
    {
        _ when !CheckElementArguments(action, arguments) => throw new UnreachableException(),
        _ when IsBackground(action, arguments) => BackgroundInput(action!, sessionId, fullAccess, arguments, cancellationToken),
        ComputerActions.Focus => Focus(sessionId, fullAccess, arguments, cancellationToken),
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
                _actingInBackground = IsBackground(stepAction, stepArguments);
                step = stepAction == ComputerActions.Screenshot
                    ? IsBackground(stepAction, stepArguments)
                        ? BackgroundScreenshot(sessionId, fullAccess, imageInputAccepted, stepArguments)
                        : ForegroundScreenshot(sessionId, fullAccess, imageInputAccepted, stepArguments)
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
            // A started app can take the foreground, so it waits for the user like foreground input.
            AwaitUserQuiet(cancellationToken);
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

    private ToolExecutionOutcome Focus(string sessionId, bool fullAccess, JsonObject arguments, CancellationToken cancellationToken)
    {
        var app = RequiredApp(arguments, ComputerActions.Focus);
        GrantedTopWindow(sessionId, fullAccess, app);
        AwaitUserQuiet(cancellationToken);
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

    /// <summary>
    /// A foreground screenshot: the whole monitor, or with <c>app</c> the bounds of that granted
    /// app's top window (ADR 0067 decision 4).
    /// </summary>
    private ToolExecutionOutcome ForegroundScreenshot(string sessionId, bool fullAccess, bool imageInputAccepted, JsonObject arguments)
    {
        if (!imageInputAccepted)
            throw new ComputerUseException("image_unsupported_by_model",
                "The pinned model does not accept images. Use action=inspect with a granted app to read its UI elements and their ids; list, type, key, set_value and wait also work without images.");
        return Text(arguments, "app") is null ? Screenshot(arguments) : WindowScreenshot(sessionId, fullAccess, arguments);
    }

    /// <summary>A PNG of BGRA pixels at most <see cref="ComputerLimits.MaxScreenshotEdge"/> on its long edge and within the image byte limit.</summary>
    private static (byte[] Png, int Width, int Height) Encode(byte[] pixels, PixelRect source)
    {
        var (width, height) = ComputerGeometry.ScreenshotSize(source, ComputerLimits.MaxScreenshotEdge);
        var png = ScreenshotEncoder.EncodePng(pixels, source.Width, source.Height, width, height);
        while (png.Length > ToolOutputImage.MaximumBytes && width > 320)
        {
            (width, height) = (width * 3 / 4, Math.Max(1, height * 3 / 4));
            png = ScreenshotEncoder.EncodePng(pixels, source.Width, source.Height, width, height);
        }

        return (png, width, height);
    }

    /// <summary>
    /// Captures the bounds of a granted app's top window from the screen, not masked: a window
    /// that covers it shows, as in a monitor screenshot (ADR 0067 decision 4). The image becomes
    /// that app's foreground frame for pointer actions that name it.
    /// </summary>
    private ToolExecutionOutcome WindowScreenshot(string sessionId, bool fullAccess, JsonObject arguments)
    {
        var app = RequiredApp(arguments, ComputerActions.Screenshot);
        var target = GrantedTopWindow(sessionId, fullAccess, app);
        if (_desktop.IsMinimized(target.Handle)) throw Minimized(app, $"{app} is minimized, so its window shows nothing; ask the user to restore it.");
        var region = OnScreen(target.Bounds);
        if (region.IsEmpty)
            throw new ComputerUseException("computer_window_not_visible", $"{app}'s window is not on a monitor.");
        var mark = ObservationMark();
        var (png, width, height) = Encode(_desktop.Capture(region), region);
        lock (_gate) _foregroundShots[app] = new WindowShot(target.Handle, target.ProcessId, region, width, height);
        var output = new JsonObject
        {
            ["mode"] = ComputerModes.Foreground,
            ["app"] = app,
            ["title"] = Bound(target.Title, 120),
            ["width"] = width,
            ["height"] = height,
            ["media_type"] = "image/png",
        };
        if (Observed(mark, [target.ProcessId])) output["user_acted"] = true;
        return new ToolExecutionOutcome(ToolResultStatuses.Succeeded, output, null,
            $"Screenshot of {app}'s window captured; pointer actions that name app={app} use pixels of this image.",
            ToolVerificationStates.NotRequired, Image: new ToolOutputImage("image/png", png));
    }

    /// <summary>The part of a window that lies within the monitors' bounding box.</summary>
    private PixelRect OnScreen(PixelRect bounds)
    {
        var monitors = _desktop.Monitors();
        if (monitors.Count == 0) return default;
        var desktop = new PixelRect(
            monitors.Min(monitor => monitor.Bounds.Left), monitors.Min(monitor => monitor.Bounds.Top),
            monitors.Max(monitor => monitor.Bounds.Right), monitors.Max(monitor => monitor.Bounds.Bottom));
        var region = bounds.Intersect(desktop);
        return region.IsEmpty ? default : region;
    }

    /// <summary>
    /// Captures one whole monitor in every preset (amendment 2026-12-02, owner's choice: standard
    /// no longer blacks out apps without access). Grants still decide which windows input reaches.
    /// </summary>
    private ToolExecutionOutcome Screenshot(JsonObject arguments)
    {
        var monitor = FindMonitor(arguments);
        var mark = ObservationMark();
        var (png, width, height) = Encode(_desktop.Capture(monitor.Bounds), monitor.Bounds);
        // A monitor screenshot observes every app with a window on it (ADR 0068 decision 1).
        Observed(mark, _desktop.Windows().Where(window => !window.Bounds.Intersect(monitor.Bounds).IsEmpty)
            .Select(window => window.ProcessId).ToList());
        lock (_gate)
        {
            _shots[monitor.Index] = new Shot(monitor.Bounds, width, height);
            // The latest image sets the frame: pointer coordinates now belong to this monitor shot,
            // so a window frame from before it can no longer be used by mistake.
            _foregroundShots.Clear();
        }
        var output = new JsonObject
        {
            ["monitor"] = monitor.Index,
            ["width"] = width,
            ["height"] = height,
            ["media_type"] = "image/png",
        };
        return new ToolExecutionOutcome(ToolResultStatuses.Succeeded, output, null, "Screenshot captured.",
            ToolVerificationStates.NotRequired, Image: new ToolOutputImage("image/png", png));
    }

    /// <summary>
    /// Returns one region of a monitor's latest screenshot at up to full physical resolution
    /// (ADR 0031 amendment 2026-11-25), captured like a screenshot. The region is given in that
    /// screenshot's pixels and the screenshot frame is kept, so pointer coordinates stay in it.
    /// </summary>
    private ToolExecutionOutcome Zoom(bool imageInputAccepted, JsonObject arguments)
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
        var pixels = _desktop.Capture(monitor.Bounds);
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

        var (png, width, height) = Encode(cropped, region);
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

    /// <summary>
    /// Maps foreground pointer coordinates to physical pixels: with <c>app</c>, in that app's
    /// foreground window frame (ADR 0067 decision 4); otherwise in the monitor's latest screenshot
    /// or inspect frame. The frame must still match the screen.
    /// </summary>
    private Func<int, int, (int X, int Y)> ForegroundFrame(JsonObject arguments)
    {
        if (Text(arguments, "app") is not null)
        {
            var app = RequiredApp(arguments, Text(arguments, "action") ?? "pointer");
            WindowShot? frame;
            lock (_gate) _foregroundShots.TryGetValue(app, out frame);
            if (frame is null)
                throw new ComputerUseException("computer_screenshot_required",
                    $"With app, foreground coordinates are pixels of a screenshot taken with mode=foreground and app={app}, " +
                    "and none is current. For coordinates from a monitor screenshot or inspect, omit app or pass element.");
            var now = _desktop.TopWindowOf(app);
            if (now is null || now.Handle != frame.Handle || now.ProcessId != frame.ProcessId || OnScreen(now.Bounds) != frame.Bounds)
                throw new ComputerUseException("computer_display_changed",
                    $"{app}'s window moved, resized or was replaced; take a new screenshot with mode=foreground and app={app}.");
            return (x, y) => ComputerGeometry.ToPhysical(frame.Bounds, frame.Width, frame.Height, x, y);
        }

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
        return (x, y) => ComputerGeometry.ToPhysical(shot.Monitor, shot.Width, shot.Height, x, y);
    }

    private ToolExecutionOutcome PointerCore(
        string action, string sessionId, bool fullAccess, JsonObject arguments, IReadOnlyList<ushort> modifiers,
        CancellationToken cancellationToken)
    {
        // An element names its own point; coordinates need a frame (ADR 0067 decision 2).
        var element = Text(arguments, "element");
        Func<int, int, (int X, int Y)>? toPhysical = null;
        int x, y;
        if (arguments.ContainsKey("element"))
        {
            (_, x, y, _) = ElementPoint(sessionId, fullAccess, arguments, action, background: false, cancellationToken);
        }
        else
        {
            toPhysical = ForegroundFrame(arguments);
            (x, y) = toPhysical(Int(arguments, "x"), Int(arguments, "y"));
        }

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
            destination = toPhysical!(Int(arguments, "to_x"), Int(arguments, "to_y"));
            var end = RequireTarget(_desktop.RootWindowAt(destination.X, destination.Y), grants, fullAccess);
            if (end.ProcessId != target.ProcessId) RequireUserAway(end);
        }

        RequireUserAway(target);
        AwaitUserQuiet(cancellationToken);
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

        return Done(action, target, element);
    }

    private ToolExecutionOutcome Keyboard(
        string action, string sessionId, bool fullAccess, JsonObject arguments, CancellationToken cancellationToken)
    {
        var grants = Grants(sessionId);
        var app = Text(arguments, "app") is null ? null : RequiredApp(arguments, action);
        // Every argument is checked before the wait and before the app is brought forward.
        string? text = null;
        KeyChord? chord = null;
        if (action == ComputerActions.Type)
        {
            text = Text(arguments, "text");
            if (string.IsNullOrEmpty(text) || text.Length > ComputerLimits.MaxTypeChars)
                throw new ComputerUseException("computer_arguments_invalid", $"type needs text of 1 to {ComputerLimits.MaxTypeChars} characters.");
        }
        else
        {
            chord = KeyChord.Parse(Text(arguments, "keys"));
        }

        // The app the keys will reach: the named app, or the window that has the focus now.
        var intended = app is not null ? GrantedTopWindow(sessionId, fullAccess, app) : _desktop.ForegroundWindow();
        if (intended is not null && !IsProtectedWindow(intended))
        {
            // Without app the focused window must be granted before it is checked or counted.
            if (app is null) RequireTarget(intended, grants, fullAccess);
            RequireUserAway(intended);
        }
        AwaitUserQuiet(cancellationToken);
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
        if (text is not null)
        {
            _desktop.TypeText(text, target.Handle, cancellationToken);
        }
        else
        {
            // The Windows key opens the shell, which belongs to Explorer.
            if (chord!.UsesWindowsKey && !fullAccess && !grants.Contains("explorer.exe"))
                throw new ComputerUseException("computer_key_not_allowed", "The Windows key needs access to explorer.exe.");
            _desktop.PressChord(chord, target.Handle);
        }

        return Done(action, target, element: null);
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
        // Every action and observation of a window passes here: the border marks it (ADR 0073).
        _border.Show(window.Handle, _actingInBackground);
        return window;
    }

    /// <summary>
    /// Reads the visible UI Automation elements of a granted app's window (ADR 0031,
    /// amended 2026-11-05). Only elements whose centre lies in the window's own visible
    /// region before and after the read are returned, so hidden tabs, covered parts and
    /// other windows never leak into an app's element list. Coordinates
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
                $"{window.AppName} is covered or minimized. Inspect it in the background (omit mode), which reads a covered window without " +
                "taking the user's screen; focus with mode=foreground only when the user can spare it.");
        var mark = ObservationMark();
        var elements = _desktop.Elements(window.Handle, cancellationToken,
            ListingCandidates((x, y) => before.Any(region => region.Contains(x, y))));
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

            // Inspect reports monitor-frame coordinates, so the app's window frame is dropped.
            _foregroundShots.Remove(window.AppName);
        }

        var output = new JsonObject
        {
            ["action"] = ComputerActions.Inspect,
            ["mode"] = ComputerModes.Foreground,
            ["app"] = window.AppName,
            ["title"] = Bound(window.Title, 120),
            ["monitor"] = monitor.Index,
            ["width"] = shot.Width,
            ["height"] = shot.Height,
        };
        ListElements(output, window.AppName, window.Handle, elements,
            (x, y) => before.Any(region => region.Contains(x, y)) && after.Any(region => region.Contains(x, y)),
            shot.Monitor, shot.Width, shot.Height, ChangesOnly(arguments));
        if (Observed(mark, [window.ProcessId])) output["user_acted"] = true;
        return ToolExecutionOutcome.Succeeded(output, ToolVerificationStates.NotRequired,
            $"Listed visible elements of {window.AppName}.");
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
        // A named app is checked before the wait, so a wrong name fails at once.
        var app = Text(arguments, "app") is null ? null : RequiredApp(arguments, ComputerActions.Wait);
        var watched = app is null ? null : GrantedTopWindow(sessionId, fullAccess, app);
        cancellationToken.WaitHandle.WaitOne(milliseconds);
        cancellationToken.ThrowIfCancellationRequested();
        var output = new JsonObject { ["action"] = ComputerActions.Wait, ["waited_ms"] = milliseconds };
        if (watched is not null)
        {
            // Reports without moving the baseline: input still needs a new look after the user acted.
            output["app"] = watched.AppName;
            if (UserActedSinceLook(watched) is { } acted) output["user_acted"] = acted;
        }
        if (_desktop.ForegroundWindow() is { } foreground)
        {
            output["focused_app"] = foreground.AppName;
            // Titles carry content, so they appear only where the user granted access.
            if (!IsProtectedWindow(foreground) && (fullAccess || Grants(sessionId).Contains(foreground.AppName)))
                output["focused_title"] = Bound(foreground.Title, 120);
        }

        return ToolExecutionOutcome.Succeeded(output, ToolVerificationStates.NotRequired, $"Waited {milliseconds} ms.");
    }

    private static ToolExecutionOutcome Done(string action, DesktopWindow target, string? element)
    {
        Thread.Sleep(SettleDelay);
        var output = new JsonObject { ["action"] = action, ["mode"] = ComputerModes.Foreground, ["app"] = target.AppName };
        if (element is not null) output["element"] = element;
        return ToolExecutionOutcome.Succeeded(output, ToolVerificationStates.NotRequired, $"Computer {action} sent to {target.AppName}.");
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
