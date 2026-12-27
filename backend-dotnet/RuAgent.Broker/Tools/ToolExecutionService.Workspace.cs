using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using RuAgent.Broker.Policy;
using RuAgent.Broker.Configuration;
using RuAgent.Broker.Runtime;
using RuAgent.Broker.Tools.Files;
using RuAgent.Broker.Tools.Paths;
using RuAgent.Broker.Tools.Terminal;
using RuAgent.Broker.Tools.Web;
using RuAgent.Broker.Tools.Help;
using RuAgent.Protocol;
using RuAgent.Protocol.Harness;
using BrokerRunLease = RuAgent.Broker.Runtime.BrokerRunLease;
using RuAgent.Broker.Tools.Todo;
using System.Security.Cryptography;
using System.Text.Json;

namespace RuAgent.Broker.Tools;

public sealed partial class ToolExecutionService
{
    private JsonObject ExecuteFileWrite(ToolExecutionContext context, JsonObject arguments)
    {
        var tools = ResolveTools(context, TargetPathOf(arguments));
        var prepared = WithInternalExpectedHash(tools.MutationResolver, arguments);
        var canonicalPath = TryCanonicalPath(tools.MutationResolver, arguments);
        // Create-only stays the default. The one exception replaces nothing but this
        // session's own unchanged output or a file it read in full (see SessionKnownFiles).
        if (canonicalPath is not null
            && !(prepared["overwrite"] is JsonValue flag && flag.TryGetValue<bool>(out var requested) && requested)
            && prepared["expected_sha256"] is JsonValue expected && expected.TryGetValue<string>(out var currentHash)
            && _knownFiles.IsUnchangedSinceSessionLastSaw(context.SessionId, canonicalPath, currentHash))
        {
            prepared["overwrite"] = true;
        }

        var output = tools.Write.Execute(prepared);
        RecordAuthoredMutation(context.SessionId, canonicalPath, output);
        return output;
    }

    private JsonObject ExecuteDelete(ToolExecutionContext context, JsonObject arguments)
    {
        var tools = ResolveTools(context, TargetPathOf(arguments));
        var output = tools.Delete.Execute(WithInternalExpectedHash(tools.MutationResolver, arguments));
        if (TryCanonicalPath(tools.MutationResolver, arguments) is { } canonicalPath)
            _knownFiles.Forget(context.SessionId, canonicalPath);
        return output;
    }

    private void RecordAuthoredMutation(string sessionId, string? canonicalPath, JsonObject output)
    {
        if (canonicalPath is null) return;
        _knownFiles.RecordMutation(sessionId, canonicalPath,
            output["before_sha256"] is JsonValue before && before.TryGetValue<string>(out var beforeHash) ? beforeHash : null,
            output["after_sha256"] is JsonValue after && after.TryGetValue<string>(out var afterHash) ? afterHash : null);
    }

    // The Host clips one tool result to ModelInputLimits.MaxToolResultChars (128 Ki characters)
    // before the model sees it. A read counts as seen in full only when its serialized result
    // stays well under that, so the model really received every byte write_file may now replace.
    private const int MaximumFullReadResultChars = 96 * 1024;

    /// <summary>
    /// Records a text read that returned the whole file in one page, so a later write_file of
    /// that unchanged file needs no overwrite flag. Partial pages, extracted documents, images
    /// and results the Host might clip are never recorded.
    /// </summary>
    private void RecordFullRead(string sessionId, CanonicalPathResolver resolver, JsonObject arguments,
        JsonObject output, bool wholeFile)
    {
        if (!wholeFile
            || output["content"] is not JsonValue content || !content.TryGetValue<string>(out var text)
            || text.Length > MaximumFullReadResultChars
            || output["sha256"] is not JsonValue hashValue || !hashValue.TryGetValue<string>(out var hash)
            || TryCanonicalPath(resolver, arguments) is not { } canonicalPath
            || output.ToJsonString().Length > MaximumFullReadResultChars)
        {
            return;
        }

        _knownFiles.RecordFullRead(sessionId, canonicalPath, hash);
    }

    // Adapter outputs hold CLR ints or longs, and a reparsed node holds a JsonElement.
    private static bool TryReadInteger(JsonNode? node, out long value)
    {
        value = 0;
        if (node is not JsonValue number) return false;
        if (number.TryGetValue<long>(out value)) return true;
        if (!number.TryGetValue<int>(out var narrow)) return false;
        value = narrow;
        return true;
    }

    private static string? TryCanonicalPath(CanonicalPathResolver resolver, JsonObject arguments)
    {
        if (TargetPathOf(arguments) is not { } pathInput) return null;
        try { return resolver.Resolve(pathInput).CanonicalPath; }
        catch (ArgumentException) { return null; }
    }

    private static string? TargetPathOf(JsonObject arguments)
    {
        if (arguments["path"] is JsonValue value
            && value.TryGetValue<string>(out var path)
            && !string.IsNullOrWhiteSpace(path))
        {
            return path;
        }

        return null;
    }

    private static JsonObject NormalizeGrepArguments(JsonObject arguments)
    {
        if (arguments.ContainsKey("query")
            || arguments["pattern"] is not JsonValue pattern
            || !pattern.TryGetValue<string>(out var query))
        {
            return arguments;
        }

        // Preserve the authorized envelope and validate the alias through the
        // canonical query schema before invoking the adapter.
        var normalized = (JsonObject)arguments.DeepClone();
        normalized.Remove("pattern");
        normalized["query"] = query;
        return normalized;
    }

    private static JsonObject TranslateGlobArguments(JsonObject arguments)
    {
        var translated = new JsonObject();
        foreach (var property in arguments)
        {
            translated[property.Key] = property.Value?.DeepClone();
        }

        return translated;
    }

    private RootToolSet ResolveTools(ToolExecutionContext context, string? pathInput)
    {
        var tools = ToolsFor(context);
        if (string.IsNullOrWhiteSpace(pathInput))
        {
            return tools;
        }

        var grants = _session.DirectoryGrants.GetGrantedDirectories(context.SessionId);
        var profile = ActivePolicyProfile(context);
        try
        {
            var selectedRoot = profile is null
                ? FileToolRootSelector.SelectRoot(
                    tools.MutationResolver,
                    tools.MutationResolver.CanonicalRoot,
                    grants,
                    pathInput,
                    context.AuthorizedExternalTarget)
                : FileToolRootSelector.SelectRoot(
                    tools.MutationResolver,
                    tools.MutationResolver.CanonicalRoot,
                    grants,
                    profile,
                    pathInput,
                    context.AuthorizedExternalTarget);
            if (string.Equals(
                    selectedRoot,
                    tools.MutationResolver.CanonicalRoot,
                    StringComparison.OrdinalIgnoreCase))
            {
                return tools;
            }

            var shouldCache = profile is null || !IsFullAccessProfile(profile);
            var opensProtectedPaths = profile is not null
                && AgentPolicyProfileCatalog.OpensProtectedPaths(profile);
            return ToolsForRoot(selectedRoot, opensProtectedPaths, shouldCache);
        }
        catch (ArgumentException)
        {
            return tools;
        }
        catch (UnauthorizedAccessException)
        {
            return tools;
        }
    }

    private static JsonObject WithInternalExpectedHash(CanonicalPathResolver resolver, JsonObject arguments)
    {
        if (arguments["path"] is not JsonValue value || !value.TryGetValue<string>(out var pathInput))
        {
            return arguments;
        }

        string canonicalPath;
        try
        {
            canonicalPath = resolver.Resolve(pathInput).CanonicalPath;
        }
        catch (ArgumentException)
        {
            return arguments;
        }

        var enriched = (JsonObject)arguments.DeepClone();
        enriched["expected_sha256"] = FileHashService.GetCurrentHash(canonicalPath);
        return enriched;
 }

    private AgentPolicyProfile? ActivePolicyProfile(ToolExecutionContext context) =>
        ActiveLease(context.RunId, context.SessionId) is { } lease
            ? AgentPolicyProfileCatalog.Get(lease.Preset)
            : null;

    private BrokerRunLease? ActiveLease(string runId, string sessionId)
    {
        if (!_session.TryGetRunLease(runId, out var lease)
            || lease is null
            || lease.IsExpired(DateTimeOffset.UtcNow)
            || !string.Equals(lease.SessionId, sessionId, StringComparison.Ordinal))
        {
            return null;
        }

        return lease;
    }

    private RootToolSet ToolsFor(ToolExecutionContext context)
    {
        if (ActiveLease(context.RunId, context.SessionId) is not { } lease)
        {
            return _defaultTools;
        }

        return ToolsForRoot(
            lease.CanonicalRoot,
            AgentPolicyProfileCatalog.OpensProtectedPaths(AgentPolicyProfileCatalog.Get(lease.Preset)));
    }

    private RootToolSet ToolsForRoot(string canonicalRoot, bool allowProtectedPaths = false, bool cache = true)
    {
        var root = Path.GetFullPath(canonicalRoot);
        if (!cache)
        {
            return RootToolSet.Create(
                root,
                _recoveryStore,
                _commandEnvironment,
                allowProtectedPaths);
        }

        // The root alone cannot key a tool set once protected-path handling is
        // preset-derived: the same root serves a different classifier per
        // preset, so the open and fail-closed sets stay apart. The suffix is
        // not a valid path character, so it can never collide with a root.
        var cacheKey = allowProtectedPaths ? root + "\u0000protected-open" : root;
        return _toolSetsByRoot.GetOrAdd(
            cacheKey,
            _ => RootToolSet.Create(
                root,
                _recoveryStore,
                _commandEnvironment,
                allowProtectedPaths));
    }

    private static bool IsFullAccessProfile(AgentPolicyProfile profile) =>
        string.Equals(
            profile.Preset,
            AgentPolicyProfileCatalog.FullAccessPresetWireValue,
            StringComparison.Ordinal)
        && profile.DecisionFor(AgentPolicySubject.ExternalStructuredFile) == AgentPolicyDecision.Allow;

    private sealed class RootToolSet
    {
        public required FileListAdapter List { get; init; }
        public required FileGlobAdapter Glob { get; init; }
        public required FileSearchAdapter Search { get; init; }
        public required FileReadAdapter Read { get; init; }
        public required FileWriteAdapter Write { get; init; }
        public required FileDeleteAdapter Delete { get; init; }
        public required FileRestoreAdapter Restore { get; init; }
        public required CanonicalPathResolver MutationResolver { get; init; }
        public required TerminalAdapter Terminal { get; init; }
        public required string CanonicalRoot { get; init; }
        public required FileEditAdapter Edit { get; init; }

        public static RootToolSet Create(
            string canonicalRoot,
            InMemoryRecoveryStore recoveryStore,
            AgentCommandEnvironment commandEnvironment,
            bool allowProtectedPaths = false)
        {
            return new RootToolSet
            {
                List = new FileListAdapter(canonicalRoot, allowProtectedPaths),
                Glob = new FileGlobAdapter(canonicalRoot, allowProtectedPaths),
                Search = new FileSearchAdapter(canonicalRoot, allowProtectedPaths: allowProtectedPaths),
                Read = new FileReadAdapter(canonicalRoot, allowProtectedPaths),
                Write = new FileWriteAdapter(canonicalRoot, allowProtectedPaths),
                Delete = new FileDeleteAdapter(canonicalRoot, recoveryStore, allowProtectedPaths: allowProtectedPaths),
                Restore = new FileRestoreAdapter(canonicalRoot, recoveryStore, allowProtectedPaths: allowProtectedPaths),
                Edit = new FileEditAdapter(canonicalRoot, allowProtectedPaths),
                MutationResolver = new CanonicalPathResolver(canonicalRoot, allowProtectedPaths),
                Terminal = new TerminalAdapter(
                    new WorkspacePathGuard(canonicalRoot),
                    commandEnvironment,
                    intentResolver: new CommandIntentResolver(
                        canonicalRoot)),
                CanonicalRoot = canonicalRoot,
            };
        }
    }

    private ValueTask<ToolExecutionOutcome> ExecuteRestore(ToolExecutionContext context, JsonObject arguments)
    {
        var tools = ResolveRestoreTools(context, arguments);
        return ValueTask.FromResult(ToolExecutionOutcome.Succeeded(
            tools.Restore.Execute(arguments),
            ToolVerificationStates.NotRequired,
            "Workspace file restored."));
    }

    private RootToolSet ResolveRestoreTools(ToolExecutionContext context, JsonObject arguments)
    {
        if (!_recoveryStore.TryGetCanonicalPath(
                ReadOptionalString(arguments, "recovery_id"),
                out var canonicalPath)
            || string.IsNullOrWhiteSpace(canonicalPath))
        {
            return ToolsFor(context);
        }

        return ResolveTools(context, canonicalPath!);
    }

    private static byte[] ReadBoundedBytes(string path, int maxBytes)
    {
        HardLinkGuard.RequireSingleLink(path);
        return BoundedFileReader.ReadAllBytes(path, maxBytes, "content_too_large");
    }

    private ValueTask<ToolExecutionOutcome> ExecutePatchAsync(ToolExecutionContext context, JsonObject arguments, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var tools = ToolsFor(context);
        var patch = ReadString(arguments, "patch");
        var files = UnifiedPatchParser.Parse(patch);
        if (files.Count == 0) throw new ArgumentException("patch_empty");
        var hashes = new JsonObject();
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long totalBytes = 0;
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            // Only a pure rename carries no hunks.
            if (file.Hunks.Count == 0 && !file.IsRename || file.IsNewFile && file.IsDeletedFile) throw new ArgumentException("invalid_patch_header");
            if (file.IsRename)
            {
                // The source is a delete: the same boundary, protection, preimage and size checks.
                var source = ResolvePatchPath(file.SourcePath!);
                var sourceHash = FileHashService.GetCurrentHash(source.CanonicalPath);
                if (FileHashService.IsMissing(sourceHash)) throw new IOException("file_not_found");
                hashes[file.SourcePath!] = sourceHash;
            }

            var target = ResolvePatchPath(file.TargetPath);
            var hash = FileHashService.GetCurrentHash(target.CanonicalPath);
            if ((file.IsNewFile || file.IsRename) && !FileHashService.IsMissing(hash)) throw new IOException("file_exists");
            if (!file.IsNewFile && !file.IsRename && FileHashService.IsMissing(hash)) throw new IOException("file_not_found");
            if (file.IsDeletedFile)
            {
                var original = StrictUtf8.GetString(ReadBoundedBytes(target.CanonicalPath, FileWriteAdapter.MaxInputBytes));
                if (UnifiedPatchParser.ApplyHunks(original, file.Hunks).Length != 0)
                    throw new ArgumentException("patch_delete_not_empty");
            }
            hashes[file.TargetPath] = hash;
        }
        ResolvedPath ResolvePatchPath(string path)
        {
            var resolved = tools.MutationResolver.Resolve(path);
            if (resolved.IsOutsideWorkspace) throw new UnauthorizedAccessException("patch_outside_workspace");
            if (resolved.IsProtected) throw new UnauthorizedAccessException("protected_path");
            if (!paths.Add(resolved.CanonicalPath)) throw new ArgumentException("patch_duplicate_target");
            if (File.Exists(resolved.CanonicalPath)) totalBytes += new FileInfo(resolved.CanonicalPath).Length;
            if (totalBytes > FileMutationJournal.MaxTotalBytes) throw new ArgumentException("patch_preimages_too_large");
            return resolved;
        }

        var adapterArguments = new JsonObject { ["patch"] = patch, ["expected_hashes"] = hashes };
        var profile = ActivePolicyProfile(context);
        var adapter = new FilePatchAdapter(tools.CanonicalRoot, allowProtectedPaths: profile is not null && AgentPolicyProfileCatalog.OpensProtectedPaths(profile));
        var output = FileMutationGuard.WithLock(() =>
        {
            // Resolve every hunk before the first write, then retain the same preimage hashes.
            adapter.Prepare(adapterArguments);
            ct.ThrowIfCancellationRequested();
            return adapter.Execute(adapterArguments);
        });
        return Succeeded(output, "Workspace patch applied.");
    }

    private async ValueTask<ToolExecutionOutcome> ExecuteLineReadAsync(ToolExecutionContext context, JsonObject arguments, CancellationToken ct)
    {
        try
        {
            var tools = ResolveTools(context, TargetPathOf(arguments));
            var output = await tools.Read.ExecuteLinesAsync(arguments, ct).ConfigureAwait(false);
            var wholeFile = TryReadInteger(output["start_line"], out var first) && first == 1
                && output["has_more"] is JsonValue more && more.TryGetValue<bool>(out var hasMore) && !hasMore;
            RecordFullRead(context.SessionId, tools.MutationResolver, arguments, output, wholeFile);
            return ToolExecutionOutcome.Succeeded(output, ToolVerificationStates.NotRequired, "Workspace file read by line.");
        }
        catch (FileReadRefusalException error)
        {
            return ToolExecutionOutcome.Failed(error.Code, error.Hint);
        }
    }

    private ValueTask<ToolExecutionOutcome> ExecuteMultiEditAsync(ToolExecutionContext context, JsonObject arguments, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var tools = ResolveTools(context, TargetPathOf(arguments));
        var output = tools.Edit.ExecuteMany(WithInternalExpectedHash(tools.MutationResolver, arguments));
        // Keeps a session-created file's record current, so a later full rewrite still qualifies.
        RecordAuthoredMutation(context.SessionId, TryCanonicalPath(tools.MutationResolver, arguments), output);
        return Succeeded(output, "Workspace file edited atomically.");
    }

    private readonly TodoStore _todos = new();

    /// <summary>
    /// Replaces the session's task list with the one the model sent.
    /// </summary>
    /// <remarks>
    /// A rejected list never reaches the store, so a malformed write cannot erase the
    /// plan the user is reading. The summary returned to the model reports counts
    /// rather than the list, because it already sent the list and what it cannot derive
    /// is how much is left.
    /// </remarks>
    private ValueTask<ToolExecutionOutcome> ExecuteTodoWriteAsync(
        ToolExecutionContext context,
        JsonObject arguments,
        CancellationToken cancellationToken)
    {
        _ = cancellationToken;

        if (string.IsNullOrWhiteSpace(context.SessionId))
        {
            return ValueTask.FromResult(ToolExecutionOutcome.Failed(
                "todo_session_required",
                "The task list belongs to a session and this call carried none."));
        }

        var validation = TodoListValidator.Validate(arguments["todos"]);
        if (!validation.IsValid)
        {
            return ValueTask.FromResult(ToolExecutionOutcome.Failed(
                validation.ErrorCode!,
                DescribeRejection(validation.ErrorCode!)));
        }

        _todos.Replace(context.SessionId, validation.Items);

        return ValueTask.FromResult(ToolExecutionOutcome.Succeeded(
            new JsonObject
            {
                ["todos"] = TodoPayload(validation.Items),
                ["summary"] = TodoStore.Describe(validation.Items),
            },
            ToolVerificationStates.NotRequired,
            TodoStore.Describe(validation.Items)));
    }

    /// <summary>
    /// The session goal (ADR 0069). The Broker only validates and echoes the call: the Host's work
    /// state keeps the goal from this receipt, so it survives restarts, compaction and new runs.
    /// </summary>
    /// <summary>
    /// Declares one existing workspace file for the user (ADR 0070). It resolves the final path
    /// and reads the file's attributes only: no bytes are read, copied or recorded as a read.
    /// </summary>
    private ValueTask<ToolExecutionOutcome> ExecutePresentAsync(
        ToolExecutionContext context,
        JsonObject arguments,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (TargetPathOf(arguments) is not { } pathInput || Path.IsPathRooted(pathInput))
            return ValueTask.FromResult(ToolExecutionOutcome.Failed("present_path_not_relative",
                "present takes the file's path relative to the workspace root."));
        var description = arguments["description"] is JsonValue descriptionValue && descriptionValue.TryGetValue<string>(out var text)
            ? string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            : null;

        var tools = ToolsFor(context);
        ResolvedPath resolved;
        try
        {
            resolved = tools.MutationResolver.Resolve(pathInput);
        }
        catch (ArgumentException)
        {
            return ValueTask.FromResult(ToolExecutionOutcome.Failed("present_not_found", "No file exists at that path."));
        }

        if (resolved.Classification == PathClassification.Protected)
            return ValueTask.FromResult(ToolExecutionOutcome.Failed("present_path_protected",
                "That path is protected and cannot be shown to the user."));
        if (resolved.Classification != PathClassification.InsideWorkspace)
            return ValueTask.FromResult(ToolExecutionOutcome.Failed("present_outside_workspace",
                "present names a file inside the workspace; copy it there first."));
        if (Directory.Exists(resolved.CanonicalPath))
            return ValueTask.FromResult(ToolExecutionOutcome.Failed("present_not_a_file",
                "That path is a folder; present one file."));
        FileInfo file;
        try
        {
            file = new FileInfo(resolved.CanonicalPath);
            if (!file.Exists)
                return ValueTask.FromResult(ToolExecutionOutcome.Failed("present_not_found", "No file exists at that path."));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return ValueTask.FromResult(ToolExecutionOutcome.Failed("present_not_found", "The file could not be checked."));
        }

        var relative = Path.GetRelativePath(tools.MutationResolver.CanonicalRoot, resolved.CanonicalPath).Replace('\\', '/');
        var output = new JsonObject
        {
            ["path"] = relative,
            ["file_name"] = file.Name,
            ["bytes"] = file.Length,
        };
        if (!string.IsNullOrEmpty(description)) output["description"] = description;
        return ValueTask.FromResult(ToolExecutionOutcome.Succeeded(output, ToolVerificationStates.NotRequired, "File shown to the user."));
    }

    private ValueTask<ToolExecutionOutcome> ExecuteGoalAsync(
        ToolExecutionContext context,
        JsonObject arguments,
        CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        if (string.IsNullOrWhiteSpace(context.SessionId))
            return ValueTask.FromResult(ToolExecutionOutcome.Failed("goal_session_required",
                "The goal belongs to a session and this call carried none."));
        var action = arguments["action"] is JsonValue actionValue && actionValue.TryGetValue<string>(out var text) ? text : null;
        var objective = arguments["objective"] is JsonValue objectiveValue && objectiveValue.TryGetValue<string>(out var goalText)
            ? goalText.Trim()
            : null;
        if (arguments.ContainsKey("objective") && objective is null)
            return ValueTask.FromResult(ToolExecutionOutcome.Failed("goal_invalid", "objective must be a string."));
        switch (action)
        {
            case "set" when string.IsNullOrEmpty(objective):
                return ValueTask.FromResult(ToolExecutionOutcome.Failed("goal_invalid", "action=set needs objective, the outcome in one sentence."));
            case "set" when objective!.Length > RuAgent.Protocol.AgentToolDefinitionCatalog.MaximumGoalLength:
                return ValueTask.FromResult(ToolExecutionOutcome.Failed("goal_invalid",
                    $"objective holds at most {RuAgent.Protocol.AgentToolDefinitionCatalog.MaximumGoalLength} characters; state the outcome, not the plan."));
            case "set":
                return ValueTask.FromResult(ToolExecutionOutcome.Succeeded(
                    new JsonObject { ["goal"] = objective, ["goal_status"] = "open" },
                    ToolVerificationStates.NotRequired, "Session goal set."));
            case "complete" or "clear" when objective is not null:
                return ValueTask.FromResult(ToolExecutionOutcome.Failed("goal_invalid", $"action={action} takes no objective."));
            case "complete":
                return ValueTask.FromResult(ToolExecutionOutcome.Succeeded(
                    new JsonObject { ["goal_status"] = "completed" }, ToolVerificationStates.NotRequired, "Session goal marked complete."));
            case "clear":
                return ValueTask.FromResult(ToolExecutionOutcome.Succeeded(
                    new JsonObject { ["goal_status"] = "cleared" }, ToolVerificationStates.NotRequired, "Session goal cleared."));
            default:
                return ValueTask.FromResult(ToolExecutionOutcome.Failed("goal_invalid", "action must be set, complete or clear."));
        }
    }

    /// <summary>
    /// What the model is told when its list is rejected.
    /// </summary>
    /// <remarks>
    /// Each rejection names the rule it broke, so the next attempt can fix it instead of
    /// resending the same list. The code travels beside this as the stable handle.
    /// </remarks>
    private static string DescribeRejection(string errorCode) => errorCode switch
    {
        "todo_list_required" => "A todo_write call needs a todos array.",
        "todo_too_many" => $"A task list holds at most {TodoListValidator.MaximumItems} items.",
        "todo_item_invalid" => "Every task must be an object with content and status.",
        "todo_content_empty" => "Every task needs a non-empty content line.",
        "todo_content_too_long" =>
            $"A task line holds at most {TodoListValidator.MaximumContentLength} characters.",
        "todo_status_unknown" => "Status must be pending, in_progress, or completed.",
        "todo_content_duplicate" => "Two tasks cannot share the same content.",
        "todo_multiple_active" => "At most one task may be in_progress.",
        _ => "The task list was rejected.",
    };

    private static JsonArray TodoPayload(IReadOnlyList<TodoRow> rows) =>
        new(rows.Select(row => (JsonNode)new JsonObject
        {
            ["content"] = row.Content,
            ["status"] = row.Status,
        }).ToArray());

    /// <summary>The task list for a session, for a caller that needs to read it.</summary>
    public IReadOnlyList<TodoRow> ReadTodos(string sessionId) => _todos.Read(sessionId);

    // Completion bookkeeping only. Approval still uses the full authorized intent,
    // including timeout and operation class; this digest can never authorize a call.
    private static void AddVerificationIdentity(JsonObject output, CanonicalCommandIntent intent)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new
        {
            domain = "ru-terminal-verification-v1",
            executable = intent.ResolvedExecutable.ToUpperInvariant(),
            arguments = intent.Arguments,
            cwd = Path.TrimEndingDirectorySeparator(intent.CanonicalWorkingDirectory).ToUpperInvariant(),
        });
        output["verification_identity"] = Convert.ToHexString(SHA256.HashData(bytes));
        output["verification_cwd"] = intent.CanonicalWorkingDirectory;
        output["terminal_effect"] = intent.OperationClass == RuAgent.Protocol.TerminalOperationClass.ReadOnly
            ? "read_only" : "unknown";
    }
}
