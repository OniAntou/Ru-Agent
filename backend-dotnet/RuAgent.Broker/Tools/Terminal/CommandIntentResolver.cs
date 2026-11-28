using System.Collections.Frozen;
using RuAgent.Broker.Tools.Paths;
using RuAgent.Protocol;

namespace RuAgent.Broker.Tools.Terminal;

/// <summary>
/// Resolves bounded terminal requests into canonical command intents.
/// Structural resolution uses explicit argv preservation; nothing is ever joined
/// into shell text. Executable search runs only through a sanitized absolute
/// directory list, never the raw environment PATH, and model input can never
/// add or override search directories. The network intent is declarative audit
/// metadata only; this class makes no promise that sockets are restricted.
/// </summary>
public sealed class CommandIntentResolver
{
    private static readonly FrozenSet<string> ShellRuntimeAllowlist =
        new[] { "powershell", "pwsh" }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    // The fixed invocation prefix for both allowlisted runtimes. It is part of
    // the canonical argv so the approval-bound intent hash covers the exact
    // command line that will execute.
    private static readonly string[] ShellPrefixArguments = ["-NoProfile", "-NonInteractive", "-Command"];

    // Policy must recognize the same wrapper shape resolution emits, including
    // when a remembered rule uses a wildcard instead of a literal leading flag.
    internal static bool IsPowerShellCommandInvocation(string? executable, IReadOnlyList<string> arguments)
    {
        if (executable is null || arguments.Count <= ShellPrefixArguments.Length) return false;
        var name = Path.GetFileName(executable);
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        if (!ShellRuntimeAllowlist.Contains(name)) return false;
        for (var index = 0; index < ShellPrefixArguments.Length; index++)
            if (!string.Equals(arguments[index], ShellPrefixArguments[index], StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    private static readonly string[] WindowsExecutableExtensions = [".com", ".exe", ".bat", ".cmd"];

    private readonly CanonicalPathResolver _paths;
    private readonly IReadOnlyList<string> _searchDirectories;

    public CommandIntentResolver(
        string workspaceRoot,
        IReadOnlyList<string>? sanitizedSearchDirectories = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceRoot);
        _paths = new CanonicalPathResolver(workspaceRoot);
        _searchDirectories = (sanitizedSearchDirectories ?? SanitizePathFromEnvironment())
            .Where(directory => !string.IsNullOrWhiteSpace(directory) && Directory.Exists(directory))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        CanonicalWorkspaceRoot = _paths.CanonicalRoot;
    }

    public string CanonicalWorkspaceRoot { get; }

    public CanonicalCommandIntent ResolveRun(CanonicalCommandRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var arguments = request.Arguments ?? [];
        ValidateExecutableText(request.Executable);
        ValidateArguments(arguments);
        var timeoutMs = ValidateTimeout(request.TimeoutMs, request.MaximumTimeoutMs);

        var workingDirectory = ResolveWorkingDirectory(request.WorkingDirectory);
        var resolvedExecutable = ResolveExecutable(request.Executable, workingDirectory.CanonicalPath);
        return BuildIntent(
            resolvedExecutable,
            arguments,
            workingDirectory,
            request.NetworkIntent,
            timeoutMs);
    }

    public CanonicalCommandIntent ResolveShell(CanonicalShellRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Script))
        {
            throw new CommandIntentException("script_invalid");
        }

        if (request.Script.Length > TerminalLimits.MaxScriptChars)
        {
            throw new CommandIntentException("script_too_long");
        }

        if (request.Script.Contains('\0'))
        {
            throw new CommandIntentException("script_nul_rejected");
        }

        var runtime = request.ShellRuntime ?? "powershell";
        if (!ShellRuntimeAllowlist.Contains(runtime))
        {
            throw new CommandIntentException("unsupported_shell_runtime");
        }

        var timeoutMs = ValidateTimeout(request.TimeoutMs, request.MaximumTimeoutMs);
        var workingDirectory = ResolveWorkingDirectory(request.WorkingDirectory);
        var resolvedExecutable = ResolvePowerShellExecutable(runtime);
        return BuildIntent(
            resolvedExecutable,
            [.. ShellPrefixArguments, WithUtf8Output(request.Script)],
            workingDirectory,
            request.NetworkIntent,
            timeoutMs);
    }

    /// <summary>
    /// The statement prepended to a shell script so its redirected output is UTF-8.
    /// </summary>
    /// <remarks>
    /// Windows PowerShell writes redirected output in the system code page while the
    /// runner decodes UTF-8, so "Tiếng Việt" reached the model as "Ti?ng Vi?t" unless the
    /// model remembered to set the encoding itself. The prelude is part of the executed
    /// intent's argv and hash, so that identity names the exact command line. Policy
    /// context, approval bindings and remembered rules keep the model's own script as
    /// before: the prelude is a fixed Host transform of it. A failure to set the encoding
    /// is ignored and the script runs as before.
    /// </remarks>
    internal const string Utf8OutputPrelude =
        "try { [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding $false } catch { }\n";

    // using statements and a param block must be the first statements of a script, so a
    // prelude in front of them would turn a valid script into a parse error.
    internal static string WithUtf8Output(string script) =>
        FirstStatementMustStayFirst(script) ? script : Utf8OutputPrelude + script;

    // Comments may precede using/param without losing their first-statement position,
    // so they are skipped before the keyword check. The keyword must end at a token
    // boundary: a command that merely starts with "param" still gets the prelude.
    private static bool FirstStatementMustStayFirst(string script)
    {
        var rest = script.AsSpan();
        while (true)
        {
            rest = rest.TrimStart();
            if (rest.StartsWith("<#", StringComparison.Ordinal))
            {
                var end = rest.IndexOf("#>", StringComparison.Ordinal);
                if (end < 0) return false;
                rest = rest[(end + 2)..];
                continue;
            }

            if (!rest.StartsWith("#", StringComparison.Ordinal)) break;
            if (rest.StartsWith("#requires", StringComparison.OrdinalIgnoreCase)) return true;
            var lineEnd = rest.IndexOf('\n');
            if (lineEnd < 0) return false;
            rest = rest[(lineEnd + 1)..];
        }

        return StartsWithKeyword(rest, "using") || StartsWithKeyword(rest, "param");
    }

    private static bool StartsWithKeyword(ReadOnlySpan<char> text, string keyword) =>
        text.StartsWith(keyword, StringComparison.OrdinalIgnoreCase)
        && (text.Length == keyword.Length
            || char.IsWhiteSpace(text[keyword.Length])
            || text[keyword.Length] == '(');

    private CanonicalCommandIntent BuildIntent(
        string resolvedExecutable,
        IReadOnlyList<string> arguments,
        ResolvedPath workingDirectory,
        bool networkIntent,
        int timeoutMs)
    {
        // Windows rejects a CreateProcessW command line over 32,767 characters with a
        // start error, so a longer call can never run. Refuse it here, before the intent
        // hash exists or an approval binds to it, with the same stable code the adapter
        // maps for the model. The measurement uses the exact quoting StartSuspended
        // applies, so it matches the line that would execute.
        var commandLineLength = SuspendedProcess.MeasureCommandLine(resolvedExecutable, arguments);
        if (commandLineLength > TerminalLimits.MaxCommandLineChars)
        {
            throw new CommandIntentException("command_line_too_long");
        }

        // A .cmd/.bat file is not a native image: Windows launches it by starting
        // "%COMSPEC% /c" with the same command line, and cmd.exe refuses its own line past
        // 8,191 characters even though the CreateProcess line is legal. Refuse that case
        // here too, with the same code, so a batch call that would die inside cmd as an
        // opaque nonzero exit reports command_line_too_long before approval instead.
        if (commandLineLength > TerminalLimits.MaxCmdCommandLineChars
            && IsBatchCommandFile(resolvedExecutable))
        {
            throw new CommandIntentException("command_line_too_long");
        }

        var hash = CanonicalCommandIntent.ComputeIntentHash(
            resolvedExecutable,
            arguments,
            workingDirectory.CanonicalPath,
            networkIntent,
            timeoutMs,
            TerminalOperationClass.Unknown);
        return new CanonicalCommandIntent(
            resolvedExecutable,
            arguments.ToArray(),
            workingDirectory.CanonicalPath,
            workingDirectory.Classification,
            networkIntent,
            timeoutMs,
            TerminalOperationClass.Unknown,
            TimeoutClassFor(timeoutMs),
            hash);
    }

    /// <summary>
    /// Whether Windows launches this file through cmd.exe. A .cmd/.bat file has no native
    /// image: CreateProcess starts "%COMSPEC% /c" with the batch command line, so that line
    /// must also fit cmd.exe's 8,191-character parser limit.
    /// </summary>
    internal static bool IsBatchCommandFile(string executable)
    {
        var extension = Path.GetExtension(executable);
        return extension.Equals(".cmd", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".bat", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The timeout class the protocol defines: at or below the standard approval
    /// threshold the command decision stands, above it an explicit approval is
    /// required before execution. The hard maximum is absolute and rejects earlier.
    /// </summary>
    private static TerminalTimeoutClass TimeoutClassFor(int timeoutMs) =>
        timeoutMs > TerminalLimits.StandardApprovalThresholdMs
            ? TerminalTimeoutClass.ApprovalRequired
            : TerminalTimeoutClass.StandardWindow;

    private static void ValidateExecutableText(string executable)
    {
        if (string.IsNullOrWhiteSpace(executable))
        {
            throw new CommandIntentException("executable_invalid");
        }

        if (executable.Length > TerminalLimits.MaxExecutableChars || executable.Contains('\0'))
        {
            throw new CommandIntentException("executable_invalid");
        }
    }

    private static void ValidateArguments(IReadOnlyList<string> arguments)
    {
        if (arguments.Count > TerminalLimits.MaxArguments)
        {
            throw new CommandIntentException("argv_too_long");
        }

        foreach (var argument in arguments)
        {
            if (argument.Contains('\0'))
            {
                throw new CommandIntentException("argument_nul_rejected");
            }

            if (argument.Length > TerminalLimits.MaxArgumentChars)
            {
                throw new CommandIntentException("argument_too_long");
            }
        }


    }

    private static int ValidateTimeout(int? timeoutMs, int maximumTimeoutMs)
    {
        var effective = timeoutMs ?? TerminalLimits.DefaultTimeoutMs;
        if (effective < 1)
        {
            throw new CommandIntentException("timeout_invalid");
        }

        // No caller may widen the process-wide ceiling; a background request
        // narrows the default foreground cap to its own lifetime bound instead.
        var maximum = Math.Clamp(maximumTimeoutMs, 1, TerminalLimits.BackgroundMaxLifetimeMs);
        if (effective > maximum)
        {
            throw new CommandIntentException("timeout_exceeds_hard_max");
        }

        return effective;
    }

    private ResolvedPath ResolveWorkingDirectory(string? requestedWorkingDirectory)
    {
        try
        {
            var resolved = _paths.Resolve(requestedWorkingDirectory ?? ".");
            if (!Directory.Exists(resolved.CanonicalPath))
            {
                throw new CommandIntentException("working_directory_invalid");
            }

            return resolved;
        }
        catch (Exception ex) when (ex is not CommandIntentException)
        {
            throw new CommandIntentException("working_directory_invalid");
        }
    }

    private string ResolveExecutable(string executable, string canonicalWorkingDirectory)
    {
        if (Path.IsPathRooted(executable))
        {
            if (!File.Exists(executable))
            {
                throw new CommandIntentException("executable_not_found");
            }

            return CanonicalizeExistingFile(executable);
        }

        if (executable.Contains('/') || executable.Contains('\\'))
        {
            var combined = Path.GetFullPath(Path.Combine(canonicalWorkingDirectory, executable));
            if (!File.Exists(combined))
            {
                throw new CommandIntentException("executable_not_found");
            }

            return CanonicalizeExistingFile(combined);
        }

        var hasWindowsExtension = WindowsExecutableExtensions.Contains(
            Path.GetExtension(executable), StringComparer.OrdinalIgnoreCase);
        foreach (var directory in _searchDirectories)
        {
            if (hasWindowsExtension)
            {
                var directCandidate = Path.Combine(directory, executable);
                if (File.Exists(directCandidate))
                {
                    return CanonicalizeExistingFile(directCandidate);
                }

                continue;
            }

            foreach (var extension in WindowsExecutableExtensions)
            {
                var candidate = Path.Combine(directory, executable + extension);
                if (File.Exists(candidate))
                {
                    return CanonicalizeExistingFile(candidate);
                }
            }
        }

        throw new CommandIntentException("executable_not_found");
    }

    /// <summary>
    /// The resolved identity is the final file target: an executable reached through a
    /// junction or symlink binds to the real file it runs, never to the link path.
    /// </summary>
    private static string CanonicalizeExistingFile(string candidate) => FinalPathResolver.Resolve(candidate);

    private string ResolvePowerShellExecutable(string runtime)
    {
        var executableName = runtime.Equals("pwsh", StringComparison.OrdinalIgnoreCase)
            ? "pwsh.exe"
            : "powershell.exe";
        foreach (var directory in _searchDirectories)
        {
            var candidate = Path.Combine(directory, executableName);
            if (File.Exists(candidate))
            {
                return CanonicalizeExistingFile(candidate);
            }
        }

        var fallback = runtime.Equals("pwsh", StringComparison.OrdinalIgnoreCase)
            ? Environment.GetEnvironmentVariable("ProgramFiles")
            : Environment.GetFolderPath(Environment.SpecialFolder.System);
        if (!string.IsNullOrWhiteSpace(fallback))
        {
            var knownPath = runtime.Equals("pwsh", StringComparison.OrdinalIgnoreCase)
                ? Path.Combine(fallback, "PowerShell", "7", executableName)
                : Path.Combine(fallback, "WindowsPowerShell", "v1.0", executableName);
            if (File.Exists(knownPath))
            {
                return CanonicalizeExistingFile(knownPath);
            }
        }

        throw new CommandIntentException("executable_not_found");
    }

    private static IReadOnlyList<string> SanitizePathFromEnvironment()
    {
        var rawPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        return rawPath
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(Path.IsPathRooted)
            .ToArray();
    }
}
