namespace RuAgent.Protocol;

/// <summary>The <c>computer</c> tool's actions (ADR 0031).</summary>
public static class ComputerActions
{
    public const string List = "list";
    public const string RequestAccess = "request_access";
    public const string Screenshot = "screenshot";
    public const string Click = "click";
    public const string Move = "move";
    public const string Drag = "drag";
    public const string Scroll = "scroll";
    public const string Type = "type";
    public const string Key = "key";
    public const string Focus = "focus";
    public const string Inspect = "inspect";
    public const string Wait = "wait";

    // ADR 0031 amendment 2026-11-25.
    public const string Zoom = "zoom";
    public const string Batch = "batch";
    public const string ClipboardRead = "clipboard_read";
    public const string ClipboardWrite = "clipboard_write";

    // ADR 0031 amendment 2026-12-01: background mode.
    public const string SetValue = "set_value";

    // ADR 0068 decision 2.
    public const string Perform = "perform";

    public static IReadOnlyList<string> All { get; } =
        [List, RequestAccess, Focus, Screenshot, Zoom, Inspect, Click, Move, Drag, Scroll, Type, Key, SetValue, Perform, Wait, Batch, ClipboardRead, ClipboardWrite];

    /// <summary>
    /// Actions a <c>batch</c> step may name. request_access and clipboard_read carry their own
    /// approval, so they stay separate tool calls. A screenshot may only be the last step (ADR 0031
    /// amendment 2026-12-01): its image is the batch's one image.
    /// </summary>
    public static IReadOnlyList<string> Batchable { get; } =
        [Focus, Click, Move, Drag, Scroll, Type, Key, SetValue, Perform, Wait, ClipboardWrite, Screenshot];

    /// <summary>Actions that only observe; they never send input.</summary>
    public static bool IsObservation(string? action) => action is List or Screenshot or Zoom or Inspect or Wait or ClipboardRead;

    /// <summary>
    /// Actions whose optional or required <c>app</c> names the window they act on. A foreground
    /// screenshot or pointer action that names <c>app</c> uses that app's window frame (ADR 0067
    /// decision 4). A wait that names <c>app</c> reports whether the user acted in it.
    /// </summary>
    public static bool NamesApp(string? action) =>
        action is Focus or Inspect or Type or Key or SetValue or Perform or Screenshot or Click or Move or Drag or Scroll or Wait;

    /// <summary>Actions that require <c>app</c> in every mode.</summary>
    public static bool RequiresApp(string? action) => action is Focus or Inspect or SetValue or Perform;

    /// <summary>
    /// Actions that send input to an app (ADR 0068 decision 1): each fails with
    /// <c>computer_user_in_window</c> when the user acted in its app since Ru last observed it.
    /// </summary>
    public static bool IsInput(string? action) => action is Click or Move or Drag or Scroll or Type or Key or SetValue or Perform;

    /// <summary>
    /// Actions that run in background mode (ADR 0031 amendment 2026-12-01). They act on one granted
    /// app's top window, named by the required <c>app</c>, through window capture, UI Automation or
    /// posted window messages, so the user's pointer, keyboard and foreground window stay theirs.
    /// </summary>
    public static bool RunsInBackground(string? action) => action is Screenshot or Inspect or Click or Scroll or Type or Key or SetValue or Perform;

    /// <summary>Actions that run only in the background: <c>mode=foreground</c> is refused.</summary>
    public static bool IsBackgroundOnly(string? action) => action is SetValue or Perform;

    /// <summary>Actions whose x and y name a point in a monitor's latest screenshot or inspect frame.</summary>
    public static bool IsPointer(string? action) => action is Click or Move or Drag or Scroll;

    /// <summary>Actions that may name an inspected element by <c>element</c> instead of x and y (ADR 0067 decision 2).</summary>
    public static bool TakesElement(string? action) => action is Click or Scroll or SetValue or Perform;

    /// <summary>Actions that exist only in foreground mode: they run only with an explicit <c>mode=foreground</c> (ADR 0067 decision 5).</summary>
    public static bool IsForegroundOnly(string? action) => action is Move or Drag or Focus;

    /// <summary>
    /// The mode an action runs in when <c>mode</c> is omitted (ADR 0067 decision 5): background for
    /// every action that has a background form, except a screenshot without <c>app</c>, which stays
    /// the whole monitor. Null for actions that take no mode, and for foreground-only actions, which
    /// need an explicit <c>mode=foreground</c>.
    /// </summary>
    public static string? DefaultMode(string? action, bool namesApp) => action switch
    {
        Screenshot => namesApp ? ComputerModes.Background : ComputerModes.Foreground,
        Inspect or Click or Scroll or Type or Key or SetValue or Perform => ComputerModes.Background,
        _ => null,
    };
}

/// <summary>
/// The UI Automation operations <c>inspect</c> lists for an element and <c>perform</c> runs by name
/// (ADR 0068 decision 2). Writable text uses <c>set_value</c>, which predates them.
/// </summary>
public static class ComputerOperations
{
    public const string Invoke = "invoke";
    public const string Toggle = "toggle";
    public const string Select = "select";
    public const string AddToSelection = "add_to_selection";
    public const string RemoveFromSelection = "remove_from_selection";
    public const string Expand = "expand";
    public const string Collapse = "collapse";
    public const string ScrollIntoView = "scroll_into_view";
    public const string SetRange = "set_range";

    public static IReadOnlyList<string> All { get; } =
        [Invoke, Toggle, Select, AddToSelection, RemoveFromSelection, Expand, Collapse, ScrollIntoView, SetRange];
}

/// <summary>
/// How an input action reaches its app (ADR 0031 amendment 2026-12-01). Foreground input is synthetic
/// pointer and keyboard input on the user's desktop; background input never moves the user's pointer
/// or takes their keyboard and works while the app's window is covered.
/// </summary>
public static class ComputerModes
{
    public const string Foreground = "foreground";
    public const string Background = "background";

    public static IReadOnlyList<string> All { get; } = [Foreground, Background];
}

/// <summary>Bounds shared by the tool schema and the Broker adapter.</summary>
public static class ComputerLimits
{
    public const int MaxMonitorIndex = 15;
    public const int MaxScreenshotEdge = 1280;
    public const int MaxScrollAmount = 10;
    public const int MaxTypeChars = 2000;
    public const int MaxKeyChordChars = 64;
    public const int MaxRequestedApps = 8;
    public const int MaxAppNameChars = 64;
    public const int MinWaitMilliseconds = 100;
    public const int MaxWaitMilliseconds = 10_000;
    public const int MaxInspectElements = 150;
    public const int MaxElementNameChars = 100;
    public const int MinZoomEdge = 8;
    public const int MaxBatchSteps = 10;
    public const int MaxClipboardChars = 10_000;
    public const int MaxModifierChars = 32;
    public const int LaunchWaitMilliseconds = 10_000;
    public const int MaxElementIdChars = 12;

    /// <summary>Foreground input waits for this long without user input (ADR 0067 decision 1).</summary>
    public const int UserQuietMilliseconds = 500;

    /// <summary>The longest foreground input waits for the user to stop (ADR 0067 decision 1).</summary>
    public const int UserQuietWaitMilliseconds = 2_000;
}

/// <summary>
/// Applications computer use can never request or target in any preset (ADR 0031):
/// Ru itself, the terminal hosts its TUI runs in, and credential or elevation UI.
/// Input reaching them would let the model answer its own approval prompts.
/// </summary>
public static class ComputerProtectedApps
{
    private static readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        "ruapp", "rubackend", "ruagent.cli", "ru",
        "windowsterminal", "openconsole", "conhost", "cmd", "powershell", "pwsh",
        "consent", "credentialuibroker", "logonui", "lockapp",
        // A UWP frame whose app could not be resolved; granting it would grant every UWP app.
        "applicationframehost",
    };

    /// <summary>Normalizes an executable name or path to its lowercase file name with <c>.exe</c>.</summary>
    public static string? Normalize(string? app)
    {
        if (string.IsNullOrWhiteSpace(app)) return null;
        var name = app.Trim();
        var separator = name.LastIndexOfAny(['\\', '/']);
        if (separator >= 0) name = name[(separator + 1)..];
        if (name.Length == 0 || name.Length > ComputerLimits.MaxAppNameChars) return null;
        foreach (var character in name)
        {
            if (!(char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-' or ' ')) return null;
        }

        name = name.ToLowerInvariant();
        return name.EndsWith(".exe", StringComparison.Ordinal) ? name : name + ".exe";
    }

    public static bool IsProtected(string? app)
    {
        var normalized = Normalize(app);
        return normalized is not null && Names.Contains(normalized[..^4]);
    }
}

/// <summary>
/// Applications <c>request_access</c> with <c>launch</c> never starts (ADR 0031 amendment
/// 2026-11-25): shells, interpreters and script or installer hosts. Typing into one would run
/// commands outside terminal policy, so the launch path refuses them in every preset.
/// </summary>
public static class ComputerLaunchPolicy
{
    private static readonly HashSet<string> Refused = new(StringComparer.OrdinalIgnoreCase)
    {
        "wsl", "wslhost", "bash", "sh", "zsh", "fish", "mintty", "git-bash", "wt", "ssh",
        "python", "python3", "pythonw", "py", "pyw", "node", "deno", "bun", "ruby", "perl", "php", "java", "javaw",
        "wscript", "cscript", "mshta", "rundll32", "regsvr32", "msiexec", "powershell_ise",
        "certutil", "bitsadmin", "msbuild", "installutil", "regasm", "regsvcs", "schtasks", "sc", "reg", "regedit",
        "net", "net1", "wmic", "forfiles", "runas", "control", "mmc",
    };

    /// <summary>True for an app the launch path refuses; protected apps are refused separately.</summary>
    public static bool IsLaunchRefused(string? app)
    {
        var normalized = ComputerProtectedApps.Normalize(app);
        return normalized is not null && Refused.Contains(normalized[..^4]);
    }
}
