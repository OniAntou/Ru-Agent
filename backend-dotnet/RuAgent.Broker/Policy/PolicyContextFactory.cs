using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using RuAgent.Broker.Policy.Commands;
using RuAgent.Broker.Runtime;
using RuAgent.Broker.Tools;
using RuAgent.Broker.Tools.Paths;
using RuAgent.Broker.Tools.Terminal;
using RuAgent.Protocol;
using RuAgent.Protocol.Subagents;
using RuAgent.Protocol.Tools;

namespace RuAgent.Broker.Policy;

/// <summary>
/// Builds a <see cref="PolicyContext"/> from trusted resolution. The workspace root comes only from
/// the v2 run lease — never from RU_WORKSPACE_ROOT, the broker current directory, or model input.
/// </summary>
public sealed partial class PolicyContextFactory
{
    private static readonly System.Text.RegularExpressions.Regex McpServerName =
        new("^[a-z][a-z0-9_-]{0,31}$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    private static readonly System.Text.RegularExpressions.Regex McpToolName =
        new("^[A-Za-z0-9_.-]{1,128}$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private readonly string _canonicalRoot;
    private readonly string _sessionId;
    private readonly CommandAnalyzerRegistry _commandAnalyzers;

    public PolicyContextFactory(BrokerRunLease lease, CommandAnalyzerRegistry? commandAnalyzers = null)
    {
        ArgumentNullException.ThrowIfNull(lease);
        _canonicalRoot = lease.CanonicalRoot;
        _sessionId = lease.SessionId;
        _commandAnalyzers = commandAnalyzers ?? new CommandAnalyzerRegistry();
    }

    public PolicyContext Create(string toolId, string toolVersion, JsonObject arguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(toolId);
        ArgumentNullException.ThrowIfNull(arguments);
        if (toolId is "powershell" or "run_process" && !TerminalWorkflowIntent.HasValidExpectedExitCode(arguments))
            throw new PolicyContextException("invalid_arguments", hint: "expected_failure requires a nonzero signed 32-bit expected_exit_code.");
        if (toolId == "apply_patch") return CreatePatchContext(toolVersion, arguments);
        if (toolId == "run_code")
        {
            var definition = AgentToolDefinitionCatalog.Find(toolId, toolVersion)
                ?? throw new PolicyContextException("invalid_arguments");
            try { ToolSchemaValidator.Validate(definition.InputSchema, arguments); }
            catch (ToolSchemaException error)
            { throw new PolicyContextException("invalid_arguments", error); }
        }
        var advertisedToolId = toolId;
        var advertisedArguments = arguments;
        if (CodingToolArguments.AdapterToolId(toolId) is { } adapterToolId)
        {
            try { arguments = CodingToolArguments.ToAdapterArguments(toolId, arguments); }
            catch (ArgumentException error) { throw new PolicyContextException("invalid_arguments", error); }
            toolId = adapterToolId;
        }
        if (SubagentContractValidator.IsControlTool(toolId)
            && (toolVersion != "1.0.0" || !SubagentContractValidator.Validate(toolId,
                System.Text.Json.JsonSerializer.SerializeToElement(arguments)).IsValid))
            throw new PolicyContextException("invalid_subagent_arguments");

        if (arguments.ContainsKey("sandbox"))
        {
            throw new PolicyContextException("malformed_call",
                hint: "sandbox is no longer supported; remove it from the call.");
        }

        // Preimages are Broker-captured at execution time and must never enter
        // the model proposal; `regex` is the retired name of `is_regex`.
        if (arguments.ContainsKey("expected_sha256") || arguments.ContainsKey("regex"))
        {
            throw new PolicyContextException(
                "invalid_arguments",
                hint: "expected_sha256 and regex are captured by the host; remove them from the call.");
        }

        var resolver = new CanonicalPathResolver(_canonicalRoot);
        var operationClass = OperationClassFor(toolId, arguments);
        var background = IsTrue(arguments, "background");
        if (background && !string.Equals(operationClass, PolicyOperationClasses.Terminal, StringComparison.Ordinal))
        {
            throw new PolicyContextException(
                "malformed_call",
                hint: "background is only valid for powershell or run_process launches.");
        }

        var networkDeclared = IsTrue(arguments, "network_intent") || IsTrue(arguments, "network");
        int? timeoutMs = null;
        if (!SubagentContractValidator.IsControlTool(toolId) && arguments.ContainsKey("timeout_ms"))
        {
            if (arguments["timeout_ms"] is not JsonValue timeoutValue
                || !timeoutValue.TryGetValue<int>(out var parsedTimeout)
                || parsedTimeout < 1)
            {
                throw new PolicyContextException(
                    "malformed_call",
                    hint: "timeout_ms must be a positive integer number of milliseconds.");
            }

            timeoutMs = parsedTimeout;
        }

        ResolvedPath? target = null;
        ResolvedPath? terminalWorkingDirectory = null;
        string? canonicalCwd = null;
        var argv = PolicyContext.EmptyArgv;
        string? resolvedExecutable = null;
        CommandAnalysis? terminalAnalysis = null;
        CanonicalCommandIntent? terminalIntent = null;
        string? terminalResolutionError = null;
        string? requestedExecutable = null;

        if (operationClass == PolicyOperationClasses.Terminal)
        {
            var mode = OptionalText(arguments, "mode") ?? "run";
            string? shellScript = null;
            if (mode is not ("run" or "shell"))
            {
                throw new PolicyContextException(
                    "malformed_call",
                    hint: "Use run_process with executable/arguments or powershell with script.");
            }

            var workingDirectory = OptionalText(arguments, "working_directory") ?? ".";
            try
            {
                var cwd = resolver.Resolve(workingDirectory);
                if (!Path.IsPathRooted(workingDirectory) && cwd.IsOutsideWorkspace)
                {
                    throw new PolicyContextException("invalid_arguments");
                }

                terminalWorkingDirectory = cwd;
                canonicalCwd = cwd.CanonicalPath;
            }
            catch (ArgumentException error)
            {
                throw new PolicyContextException("invalid_cwd", error);
            }

            if (string.Equals(mode, "run", StringComparison.Ordinal))
            {
                resolvedExecutable = OptionalText(arguments, "executable")
                    ?? throw new PolicyContextException(
                        "malformed_call",
                        hint: "run_process requires executable (and optional arguments); use powershell with script for pipelines.");
            }
            else
            {
                var script = OptionalText(arguments, "script")
                    ?? throw new PolicyContextException(
                        "malformed_call",
                        hint: "powershell requires script as a single string.");
                _ = OptionalText(arguments, "shell");
                // Shell text is bound verbatim; the installed shell owns syntax validation.
                shellScript = script;
            }

            if (arguments["arguments"] is JsonArray argvNode)
            {
                if (argvNode.Count > RuAgent.Protocol.TerminalLimits.MaxArguments)
                {
                    throw new PolicyContextException(
                        "malformed_call",
                        hint: "arguments has more entries than the terminal allows; reduce the argument vector.");
                }

                var list = new List<string>(argvNode.Count);
                foreach (var item in argvNode)
                {
                    if (item is not JsonValue value || !value.TryGetValue<string>(out var element))
                    {
                        throw new PolicyContextException(
                            "malformed_call",
                            hint: "arguments must be an array of strings, one entry per argument.");
                    }

                    if (element.Length > RuAgent.Protocol.TerminalLimits.MaxArgumentChars
                        || element.Contains('\0'))
                    {
                        throw new PolicyContextException(
                            "malformed_call",
                            hint: "one argument is too long or contains a null character.");
                    }

                    list.Add(element);
                }

                argv = list;
            }
            else if (arguments["arguments"] is not null || arguments.ContainsKey("arguments"))
            {
                throw new PolicyContextException(
                    "malformed_call",
                    hint: "arguments must be an array of strings, one entry per argument.");
            }

            if (string.Equals(mode, "run", StringComparison.Ordinal))
            {
                terminalAnalysis = _commandAnalyzers.Analyze(resolvedExecutable, argv);
            }
            else
            {
                resolvedExecutable = OptionalText(arguments, "shell") ?? "powershell";
                argv = ["-NoProfile", "-NonInteractive", "-Command", shellScript!];
            }

            try
            {
                requestedExecutable = resolvedExecutable;
                var commands = new CommandIntentResolver(_canonicalRoot);
                // A background task is bounded by its own lifetime cap; the
                // resolver must accept the larger schema bound or every request
                // over the foreground maximum is denied before the evaluator
                // can apply the background rule.
                var maximumTimeoutMs = background
                    ? TerminalLimits.BackgroundMaxLifetimeMs
                    : TerminalLimits.HardMaxTimeoutMs;
                terminalIntent = mode == "run"
                    ? commands.ResolveRun(new CanonicalCommandRequest(resolvedExecutable!, argv,
                        canonicalCwd, timeoutMs, networkDeclared, maximumTimeoutMs))
                    : commands.ResolveShell(new CanonicalShellRequest(shellScript!, canonicalCwd,
                        timeoutMs, networkDeclared, OptionalText(arguments, "shell"), maximumTimeoutMs));
                if (terminalIntent.ResolvedExecutable.Length > TerminalLimits.MaxCanonicalExecutableChars)
                    throw new CommandIntentException("executable_invalid");
                if (!string.Equals(terminalIntent.CanonicalWorkingDirectory, canonicalCwd, StringComparison.Ordinal))
                    throw new CommandIntentException("invalid_cwd");
                if (mode == "run")
                {
                    terminalAnalysis = _commandAnalyzers.Analyze(terminalIntent.ResolvedExecutable, terminalIntent.Arguments);
                    terminalIntent = terminalIntent.Classified(terminalAnalysis.OperationClass);
                }
                resolvedExecutable = terminalIntent.ResolvedExecutable;
                // A shell intent's argv also carries the Host's UTF-8 output prelude. Rules,
                // approval previews and remembered grants keep matching the model's own
                // script, as they did before the prelude existed; the intent hash still
                // binds the exact command line that runs.
                if (mode == "run") argv = terminalIntent.Arguments;
            }
            catch (CommandIntentException error)
            {
                // Keep policy denial/ask-rule precedence available for malformed or missing
                // executables. The runtime refuses to issue execution authority for them.
                terminalResolutionError = error.Code;
                terminalIntent = null;
            }
        }
        else
        {
            string? op;
            switch (toolId)
            {
                case "read":
                    op = null;
                    break;
                case "present":
                    // A declaration of one workspace file (ADR 0070): its single path goes
                    // through the same target rules as read.
                    op = null;
                    break;
                case "list":
                    op = "list";
                    break;
                case "help":
                    op = "help";
                    break;
                case "run_code":
                    op = "run_code";
                    break;
                case "todo_write":
                    // The task list has no path, no scope beyond the session, and no
                    // side effect outside the process: the policy only has to let it
                    // through, so its "op" is its own tool id and it is target-free.
                    op = "todo_write";
                    break;
                case "goal":
                    // The session goal is work-state only, like the task list (ADR 0069).
                    op = "goal";
                    break;
                case "skill":
                    // Skill metadata and bodies come from the run lease's workspace
                    // roots, keyed by name or query. The call names no user-provided
                    // path, so it is target-free like the help surface; its identity
                    // stays tool id + full argument hash.
                    op = "skill";
                    break;
                case "write":
                    var writeOp = OptionalText(arguments, "op")
                        ?? throw new PolicyContextException(
                            "malformed_call",
                            hint: "Use write_file, file_delete or file_restore with their own schemas.");
                    if (writeOp is not ("write" or "delete" or "restore"))
                    {
                        throw new PolicyContextException(
                            "malformed_call",
                            hint: "Use write_file, file_delete or file_restore with their own schemas.");
                    }

                    op = writeOp;
                    break;
                case "edit":
                    op = "edit";
                    break;
                case "bash":
                    // Only the spool read and task kill reach this branch:
                    // run/shell classify as Terminal above. Anything else
                    // claiming Read is rejected.
                    if (IsSpoolRead(arguments))
                    {
                        op = "read_output";
                    }
                    else if (IsTaskKill(arguments))
                    {
                        op = "kill";
                    }
                    else
                    {
                        throw new PolicyContextException(
                            "malformed_call",
                            hint: "Use the advertised terminal launch, read or stop tool with its own schema.");
                    }

                    break;
                case "grep":
                    op = "grep";
                    break;
                case "glob":
                    op = "glob";
                    break;
                case "web_search":
                    op = "web_search";
                    break;
                case "web_fetch":
                    op = "web_fetch";
                    break;
                case "mcp":
                    // An MCP call is keyed by server and tool, not a path. Server and
                    // tool travel as executable and argv so an "Always allow" rule can
                    // remember exactly that pair; the arguments stay in the intent hash.
                    op = OptionalText(arguments, "op");
                    if (op is not ("list_servers" or "list_tools" or "call"))
                    {
                        throw new PolicyContextException(
                            "malformed_call",
                            hint: "mcp op must be list_servers, list_tools or call.");
                    }

                    if (op != "list_servers")
                    {
                        var server = OptionalText(arguments, "server");
                        if (server is null || !McpServerName.IsMatch(server))
                        {
                            throw new PolicyContextException("malformed_call", hint: "mcp list_tools and call require a declared server name.");
                        }

                        resolvedExecutable = "mcp:" + server;
                        // The op is the first argv token so a remembered list_tools
                        // approval cannot match a call: an empty argv pattern would
                        // match every call on the server. Argv patterns are globs, so a
                        // tool name is limited to characters that are never wildcards.
                        if (op == "call")
                        {
                            var tool = OptionalText(arguments, "tool");
                            if (tool is null || !McpToolName.IsMatch(tool))
                            {
                                throw new PolicyContextException("malformed_call", hint: "mcp call requires a tool name from list_tools.");
                            }

                            argv = ["call", tool];
                        }
                        else
                        {
                            argv = ["list_tools"];
                        }
                    }

                    break;
                case "computer":
                    // Computer actions carry no path. request_access binds its exact
                    // app list as argv so an approval or an "always" rule covers only
                    // those apps; protected apps are refused by the evaluator (ADR 0031).
                    op = OptionalText(arguments, "action");
                    if (op is null || !ComputerActions.All.Contains(op))
                    {
                        throw new PolicyContextException(
                            "malformed_call",
                            hint: "computer action must be one of: " + string.Join(", ", ComputerActions.All) + ".");
                    }

                    resolvedExecutable = "computer:" + op;
                    if (arguments.ContainsKey("launch") && op != ComputerActions.RequestAccess)
                    {
                        throw new PolicyContextException("malformed_call", hint: "launch is only valid with action=request_access.");
                    }

                    if (arguments.ContainsKey("steps") != (op == ComputerActions.Batch))
                    {
                        throw new PolicyContextException("malformed_call", hint: "batch needs steps, and steps is only valid with action=batch.");
                    }

                    if (op == ComputerActions.RequestAccess)
                    {
                        argv = ReadComputerApps(arguments);
                        // ADR 0031 amendment 2026-11-25: starting the apps is a separate identity, so
                        // an approval or remembered grant without launch never starts a program.
                        if (arguments["launch"] is JsonValue launch && launch.TryGetValue<bool>(out var starts) && starts)
                        {
                            resolvedExecutable = "computer:request_access:launch";
                        }
                    }
                    else if (op == ComputerActions.Batch)
                    {
                        if (arguments.ContainsKey("mode") || arguments.ContainsKey("app"))
                        {
                            throw new PolicyContextException("malformed_call", hint: "mode and app belong on each batch step.");
                        }


                        // Every app a step names travels as argv, so the protected-app invariant
                        // denies the whole batch before any step runs.
                        argv = ReadComputerBatchApps(arguments);
                    }
                    else if (arguments.ContainsKey("apps"))
                    {
                        throw new PolicyContextException("malformed_call", hint: "apps is only valid with action=request_access.");
                    }
                    else if (ReadComputerApp(arguments, op) is { } app)
                    {
                        // The app travels as argv so the protected-app invariant denies it before execution.
                        argv = [app];
                    }

                    break;
                case "browser":
                    // Browser actions carry no path (ADR 0055). open takes the external-terminal
                    // decision; the rest are session-scoped and fail closed at execution without a
                    // page opened through the approved call.
                    op = OptionalText(arguments, "action");
                    if (op is null || !BrowserActions.All.Contains(op))
                    {
                        throw new PolicyContextException(
                            "malformed_call",
                            hint: "browser action must be one of: " + string.Join(", ", BrowserActions.All) + ".");
                    }

                    resolvedExecutable = "browser:" + op;
                    if (string.Equals(op, BrowserActions.Upload, StringComparison.Ordinal))
                    {
                        // ADR 0055 amendment 2026-11-25: an upload hands workspace files to a page.
                        // The canonical paths travel as argv, so the approval binds the exact files;
                        // a protected file becomes the target so the preset's guard applies to it.
                        argv = BrowserUploadPaths(arguments, ref target);
                    }
                    else if (arguments.ContainsKey("paths"))
                    {
                        throw new PolicyContextException("malformed_call", hint: "paths is only valid with action=upload.");
                    }

                    break;
                case var control when SubagentContractValidator.IsControlTool(control):
                    op = control;
                    break;
                case var task when SubagentContractValidator.IsTeamTaskTool(task):
                    if (!SubagentContractValidator.ValidateTeamTask(task,
                        System.Text.Json.JsonSerializer.SerializeToElement(arguments)))
                        throw new PolicyContextException("invalid_subagent_arguments");
                    op = task;
                    break;
                default:
                    throw UnconfiguredTool(advertisedToolId);
            }

            if (IsTargetFreeOp(toolId, op!))
            {
                // help + web ops carry no workspace target; their identity is the
                // tool id + op + full argument set captured in the intent hash.
            }
            else if (string.Equals(op, "restore", StringComparison.Ordinal))
            {
                // The runtime restore call is keyed by recovery_id, while the
                // policy test/evaluation seam may still supply a path so that
                // protected/outside-workspace checks remain deterministic.  A
                // restore intent must provide one of these two bindings.
                var recoveryId = OptionalText(arguments, "recovery_id");
                var pathInput = OptionalText(arguments, "path");
                if (recoveryId is null && pathInput is null)
                {
                    throw new PolicyContextException(
                        "malformed_call",
                        hint: "file_restore requires recovery_id.");
                }

                if (pathInput is not null)
                {
                    target = ResolveNonTerminalTarget(pathInput);
                }
            }
            else
            {
                var pathInput = OptionalText(arguments, "path")
                    ?? (operationClass is PolicyOperationClasses.List
                        or PolicyOperationClasses.Glob
                        or PolicyOperationClasses.Search
                        ? "."
                        : null);
                if (pathInput is null)
                {
                    throw new PolicyContextException(
                        "malformed_call",
                        hint: "this call requires path (a workspace-relative path or an exact absolute path supplied by the user). Use \".\" for the workspace root.");
                }

                // The row the user opens names the path as given, so it must be the
                // workspace-relative one; a relative path cannot leave the workspace below.
                if (string.Equals(toolId, "present", StringComparison.Ordinal) && Path.IsPathRooted(pathInput))
                {
                    throw new PolicyContextException(
                        "present_path_not_relative",
                        hint: "present takes the file's path relative to the workspace root; copy a file from elsewhere into the workspace first.");
                }

                try
                {
                    target = ResolveNonTerminalTarget(pathInput);
                }
                catch (ArgumentException error) when (error.Message != "invalid_arguments")
                {
                    throw new PolicyContextException("invalid_path", error);
                }
            }
        }

        return new PolicyContext(
            ToolId: advertisedToolId,
            ToolVersion: toolVersion,
            CanonicalWorkspaceRoot: _canonicalRoot,
            Target: target,
            RelativePathInsideWorkspace: target is { IsInsideWorkspace: true } inside
                ? ToRelative(_canonicalRoot, inside.CanonicalPath)
                : null,
            ResolvedExecutable: resolvedExecutable,
            Argv: argv,
            CanonicalCwd: canonicalCwd,
            OperationClass: operationClass,
            NetworkIntent: networkDeclared ? PolicyNetworkIntents.Declared : PolicyNetworkIntents.None,
            NetworkDeclared: networkDeclared,
            IntentHash: ComputeIntentHash(
                advertisedToolId,
                toolVersion,
                target?.CanonicalIntentHash,
                resolvedExecutable,
                argv,
                canonicalCwd,
                operationClass,
                advertisedArguments),
            TimeoutMs: timeoutMs,
            SessionId: _sessionId,
            WorkingDirectory: terminalWorkingDirectory,
            TerminalAnalysis: terminalAnalysis,
            ToolOp: ToolOpFor(toolId, arguments),
            BashMode: toolId == "bash" ? OptionalText(arguments, "mode") : null,
            Background: background)
        {
            TerminalIntent = terminalIntent,
            TerminalResolutionError = terminalResolutionError,
            RequestedExecutable = requestedExecutable,
        };
    }

    private string[] BrowserUploadPaths(JsonObject arguments, ref ResolvedPath? target)
    {
        if (arguments["paths"] is not JsonArray paths || paths.Count == 0 || paths.Count > BrowserLimits.MaxUploadFiles)
        {
            throw new PolicyContextException(
                "malformed_call",
                hint: "upload needs paths: 1 to " + BrowserLimits.MaxUploadFiles + " workspace files.");
        }

        var canonical = new List<string>(paths.Count);
        foreach (var item in paths)
        {
            if (item is not JsonValue value || !value.TryGetValue<string>(out var pathInput)
                || string.IsNullOrWhiteSpace(pathInput) || pathInput.Length > BrowserLimits.MaxPathChars)
            {
                throw new PolicyContextException("malformed_call", hint: "each upload path must be a workspace file path.");
            }

            var resolved = ResolveNonTerminalTarget(pathInput);
            // A protected file keeps its own classification, so "inside" is also checked by prefix.
            if (resolved.IsOutsideWorkspace || !IsUnderWorkspace(resolved.CanonicalPath))
            {
                throw new PolicyContextException("invalid_arguments", hint: "upload takes files inside the workspace only.");
            }

            if (resolved.IsProtected && target is null)
            {
                target = resolved;
            }

            if (!canonical.Contains(resolved.CanonicalPath, StringComparer.OrdinalIgnoreCase))
            {
                canonical.Add(resolved.CanonicalPath);
            }
        }

        return canonical.ToArray();
    }

    private bool IsUnderWorkspace(string canonicalPath)
    {
        var root = _canonicalRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return canonicalPath.Length > root.Length + 1
            && canonicalPath.StartsWith(root, StringComparison.OrdinalIgnoreCase)
            && canonicalPath[root.Length] is '\\' or '/';
    }

    private ResolvedPath ResolveNonTerminalTarget(string pathInput)
    {
        var resolver = new CanonicalPathResolver(_canonicalRoot);
        try
        {
            var resolved = resolver.Resolve(pathInput);
            // A relative path that resolves outside the workspace is a proposal
            // escape attempt: the model must address workspace files directly.
            // Absolute targets keep following the outside-workspace approval path.
            if (!Path.IsPathRooted(pathInput) && resolved.IsOutsideWorkspace)
            {
                throw new ArgumentException("invalid_arguments");
            }

            return resolved;
        }
        catch (PolicyContextException)
        {
            throw;
        }
        catch (ArgumentException error) when (error.Message == "invalid_arguments")
        {
            throw new PolicyContextException(
                "invalid_arguments",
                hint: "a relative path must stay inside the workspace; use an absolute path for a directory granted outside it.");
        }
        catch (ArgumentException error)
        {
            throw new PolicyContextException("invalid_path", error);
        }
    }

    private static string OperationClassFor(string toolId, JsonObject arguments) => toolId switch
    {
        "read" or "present" => PolicyOperationClasses.Read,
        "list" => PolicyOperationClasses.List,
        "help" or "run_code" => PolicyOperationClasses.Read,
        "todo_write" or "goal" => PolicyOperationClasses.Read,
        // Reading skill metadata and a SKILL.md body is a read of workspace/user
        // skill roots; allowed-tools inside the body grants nothing.
        "skill" => PolicyOperationClasses.Read,
        "grep" => PolicyOperationClasses.Search,
        "glob" => PolicyOperationClasses.Glob,
        "write" => WriteOpClass(OptionalText(arguments, "op")),
        "edit" => PolicyOperationClasses.Edit,
        // A spool read or a background-task kill executes nothing: the read
        // pages back output the same session already received and the kill
        // stops a process the same session already started, so both classify
        // as a read and inherit read policy (profile allows, explicit deny
        // rules still match by tool id).
        "bash" => IsSpoolRead(arguments) || IsTaskKill(arguments) ? PolicyOperationClasses.Read : PolicyOperationClasses.Terminal,
        "web_search" or "web_fetch" => PolicyOperationClasses.Read,
        // Listing declared servers reads the user's own file; starting a server or calling
        // a tool runs a program, which plan denies like any mutation.
        "mcp" => OptionalText(arguments, "op") == "list_servers" ? PolicyOperationClasses.Read : PolicyOperationClasses.Mutation,
        // Every computer action, including a screenshot, reaches outside the workspace:
        // plan denies them all through its read-only gate (ADR 0031).
        "computer" => PolicyOperationClasses.Mutation,
        // Every browser action reaches outside the workspace (ADR 0055): plan denies them all.
        "browser" => PolicyOperationClasses.Mutation,
        _ when SubagentContractValidator.IsControlTool(toolId) => PolicyOperationClasses.Read,
        _ when SubagentContractValidator.IsTeamTaskTool(toolId) => PolicyOperationClasses.Read,
        _ => PolicyOperationClasses.Mutation,
    };

    private static string[] ReadComputerBatchApps(JsonObject arguments)
    {
        if (arguments["steps"] is not JsonArray steps || steps.Count is 0 or > ComputerLimits.MaxBatchSteps)
        {
            throw new PolicyContextException(
                "malformed_call",
                hint: $"batch needs steps: 1 to {ComputerLimits.MaxBatchSteps} actions.");
        }

        var names = new List<string>();
        foreach (var item in steps)
        {
            if (item is not JsonObject step
                || OptionalText(step, "action") is not { } stepAction
                || !ComputerActions.Batchable.Contains(stepAction))
            {
                throw new PolicyContextException(
                    "malformed_call",
                    hint: "batch steps may use " + string.Join(", ", ComputerActions.Batchable) + ".");
            }

            if (stepAction == ComputerActions.Screenshot && !ReferenceEquals(item, steps[^1]))
            {
                throw new PolicyContextException("malformed_call", hint: "screenshot may only be the last batch step.");
            }

            if (ReadComputerApp(step, stepAction) is not { } name) continue;
            if (!names.Contains(name, StringComparer.Ordinal)) names.Add(name);
        }

        names.Sort(StringComparer.Ordinal);
        return names.ToArray();
    }

    /// <summary>
    /// The normalized <c>app</c> one computer action or batch step names, or null when it names
    /// none. Focus, inspect and set_value always need it; background mode (ADR 0031 amendment
    /// 2026-12-01) needs it for every action, because a background action reaches exactly that
    /// app's window and never the window under the pointer or in the foreground. An omitted
    /// <c>mode</c> means background for every action that has a background form (ADR 0067
    /// decision 5), so those actions need <c>app</c> unless they pass <c>mode=foreground</c>.
    /// </summary>
    private static string? ReadComputerApp(JsonObject arguments, string op)
    {
        var mode = OptionalText(arguments, "mode");
        if (arguments.ContainsKey("mode") && (mode is null || !ComputerModes.All.Contains(mode)))
        {
            throw new PolicyContextException("malformed_call", hint: "mode must be foreground or background.");
        }

        if (mode == ComputerModes.Background && !ComputerActions.RunsInBackground(op))
        {
            throw new PolicyContextException("malformed_call",
                hint: "mode=background works with screenshot, inspect, click, scroll, type, key, set_value and perform.");
        }

        if (ComputerActions.IsBackgroundOnly(op) && mode == ComputerModes.Foreground)
        {
            throw new PolicyContextException("malformed_call", hint: op + " always runs in the background.");
        }

        var namesApp = arguments.ContainsKey("app");
        var background = (mode ?? ComputerActions.DefaultMode(op, namesApp)) == ComputerModes.Background;
        if (!namesApp)
        {
            if (ComputerActions.RequiresApp(op) || background)
            {
                throw new PolicyContextException("malformed_call", hint: mode is null && background
                    ? op + " runs in the background by default and needs app, an executable name such as notepad.exe; mode=foreground takes over the user's pointer and keyboard instead."
                    : op + (background ? " in background mode" : "") + " needs app, an executable name such as notepad.exe.");
            }

            return null;
        }

        if (!ComputerActions.NamesApp(op) && !background)
        {
            throw new PolicyContextException("malformed_call",
                hint: "app is only valid with focus, inspect, screenshot, click, move, drag, scroll, type, key, set_value, perform and wait.");
        }

        return ComputerProtectedApps.Normalize(OptionalText(arguments, "app"))
            ?? throw new PolicyContextException("malformed_call", hint: "app must be an executable name such as notepad.exe.");
    }

    private static string[] ReadComputerApps(JsonObject arguments)
    {
        if (arguments["apps"] is not JsonArray apps || apps.Count is 0 or > ComputerLimits.MaxRequestedApps)
        {
            throw new PolicyContextException(
                "malformed_call",
                hint: $"request_access needs apps: 1 to {ComputerLimits.MaxRequestedApps} executable names such as notepad.exe.");
        }

        var names = new List<string>(apps.Count);
        foreach (var item in apps)
        {
            var name = item is JsonValue value && value.TryGetValue<string>(out var text)
                ? ComputerProtectedApps.Normalize(text)
                : null;
            if (name is null)
            {
                throw new PolicyContextException("malformed_call", hint: "each app must be an executable file name such as notepad.exe.");
            }

            if (!names.Contains(name, StringComparer.Ordinal)) names.Add(name);
        }

        // One canonical order, so the same apps always bind the same approval and rule.
        names.Sort(StringComparer.Ordinal);
        return names.ToArray();
    }

    /// <summary>
    /// The fallback when no switch arm claims a tool id. An advertised, Broker-bound
    /// tool that reaches this point is a host registration defect — the model
    /// followed a schema the host publishes — so it gets a code that names the
    /// defect instead of the malformed-call code reserved for an id the model
    /// invented. Both fail closed.
    /// </summary>
    internal static PolicyContextException UnconfiguredTool(string advertisedToolId) =>
        AgentToolDescriptorTable.Find(advertisedToolId) is { IsBrokerBound: true }
            ? new PolicyContextException(
                "tool_policy_unconfigured",
                hint: "the host advertises this tool but has no policy identity for it; report this product defect and stop this path instead of retrying or routing around it.")
            : new PolicyContextException(
                "malformed_call",
                hint: "unknown tool id; select an advertised tool and follow its schema.");

    private static bool IsSpoolRead(JsonObject arguments) =>
        string.Equals(OptionalText(arguments, "mode"), "read_output", StringComparison.Ordinal);

    private static bool IsTaskKill(JsonObject arguments) =>
        string.Equals(OptionalText(arguments, "mode"), "kill", StringComparison.Ordinal);

    private static string WriteOpClass(string? op) => op switch
    {
        "write" => PolicyOperationClasses.Write,
        "delete" => PolicyOperationClasses.Delete,
        "restore" => PolicyOperationClasses.Restore,
        _ => PolicyOperationClasses.Write,
    };

    private static bool IsTargetFreeOp(string toolId, string op) =>
        toolId is "help" or "run_code"
        || toolId is "todo_write" or "goal" or "skill"
        || toolId is "web_search" or "web_fetch" or "mcp" or "computer" or "browser"
        || SubagentContractValidator.IsControlTool(toolId)
        || SubagentContractValidator.IsTeamTaskTool(toolId)
        // A spool read names a session-scoped output id, not a path; a task
        // kill names a session-scoped task id. The execution leg still fails
        // closed on unknown or foreign ids.
        || (string.Equals(toolId, "bash", StringComparison.Ordinal)
            && (string.Equals(op, "read_output", StringComparison.Ordinal)
                || string.Equals(op, "kill", StringComparison.Ordinal)));

    /// <summary>
    /// The call's policy operation, derived from trusted resolution: the operation of the
    /// single-purpose read/list/help tools (read_file arrives here as its "read" adapter family),
    /// the op discriminator for write and mcp, and the action for computer/browser. Legacy rule
    /// aliases (AgentToolPolicyAliases) match on this value. It is never read from model arguments
    /// for read/list/help, whose schemas have no op discriminator.
    /// </summary>
    private static string? ToolOpFor(string toolId, JsonObject arguments) => toolId switch
    {
        "read" => "read",
        "list" => "list",
        "help" => "help",
        "write" or "mcp" => ReadOpOf(toolId, arguments),
        "computer" or "browser" => OptionalText(arguments, "action"),
        _ => null,
    };

    private static string? ReadOpOf(string toolId, JsonObject arguments) =>
        toolId is "write" or "mcp" ? OptionalText(arguments, "op") : null;

    private static string? OptionalText(JsonObject arguments, string key)
    {
        if (!arguments.ContainsKey(key))
        {
            return null;
        }

        if (arguments[key] is not JsonValue value
            || !value.TryGetValue<string>(out var result)
            || string.IsNullOrWhiteSpace(result)
            || result.Contains('\0'))
        {
            throw new PolicyContextException(
                "malformed_call",
                hint: $"argument \"{key}\" must be a non-empty string.");
        }

        return result;
    }

    private static bool IsTrue(JsonObject arguments, string key)
    {
        if (!arguments.ContainsKey(key))
        {
            return false;
        }

        if (arguments[key] is not JsonValue value
            || !value.TryGetValue<bool>(out var flag))
        {
            throw new PolicyContextException(
                "malformed_call",
                hint: $"argument \"{key}\" must be true or false.");
        }

        return flag;
    }

    private static string ToRelative(string root, string canonicalPath)
    {
        var relative = Path.GetRelativePath(root, canonicalPath);
        return relative == "." ? string.Empty : relative.Replace('\\', '/');
    }

    private static string ComputeIntentHash(
        string toolId,
        string toolVersion,
        string? targetHash,
        string? resolvedExecutable,
        IReadOnlyList<string> argv,
        string? canonicalCwd,
        string operationClass,
        JsonObject arguments)
    {
        var builder = new StringBuilder();
        builder.Append(toolId).Append('|').Append(toolVersion).Append('|')
            .Append(targetHash ?? "-").Append('|')
            .Append(resolvedExecutable ?? "-").Append('|')
            .Append(string.Join(' ', argv)).Append('|')
            .Append(canonicalCwd ?? "-").Append('|')
            .Append(operationClass).Append('|')
            // Bind every model-controlled argument, not only the resolved path. Without
            // this, a token for files.search could be replayed with a different query or
            // a files.read token could be replayed with a different offset/limit.
            .Append(CanonicalArgumentsHash(arguments));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()))).ToLowerInvariant();
    }

    private static string CanonicalArgumentsHash(JsonObject arguments)
    {
        var canonical = Canonicalize(arguments).ToJsonString();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
    }

    private static JsonNode Canonicalize(JsonNode node)
    {
        if (node is JsonObject obj)
        {
            var ordered = new JsonObject();
            foreach (var property in obj.OrderBy(item => item.Key, StringComparer.Ordinal))
            {
                ordered[property.Key] = property.Value is null ? null : Canonicalize(property.Value);
            }

            return ordered;
        }

        if (node is JsonArray array)
        {
            return new JsonArray(array.Select(item => item is null ? null : Canonicalize(item)).ToArray());
        }

        return node.DeepClone();
    }
}
