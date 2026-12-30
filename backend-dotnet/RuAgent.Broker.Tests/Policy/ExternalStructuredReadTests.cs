using System.Text.Json.Nodes;
using RuAgent.Broker.Policy;
using RuAgent.Broker.Runtime;
using RuAgent.Broker.Tools;
using RuAgent.Broker.Tools.Files;
using RuAgent.Broker.Tools.Paths;
using RuAgent.Protocol;
using RuAgent.Protocol.Harness;
using Xunit;
using BrokerRunLease = RuAgent.Broker.Runtime.BrokerRunLease;

namespace RuAgent.Broker.Tests;

/// <summary>
/// Group 3 permission relaxation: standard auto-allows read-only external structured
/// file access (read, read_file, list, grep, glob) without an approval or session
/// folder grant. External mutations and external cwd keep asking, plan keeps asking
/// for reads and denies mutations, full_access is unchanged, and protected paths and
/// explicit rules keep precedence.
/// </summary>
public sealed class ExternalStructuredReadPolicyTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 8, 24, 12, 0, 0, TimeSpan.Zero);
    private readonly string _root;
    private readonly string _workspace;
    private readonly string _external;
    private readonly string _externalFile;
    private readonly string _protectedExternal;

    public ExternalStructuredReadPolicyTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "ru-ext-read-policy-" + Guid.NewGuid().ToString("N"));
        _workspace = Path.Combine(_root, "workspace");
        _external = Path.Combine(_root, "external");
        Directory.CreateDirectory(_workspace);
        Directory.CreateDirectory(_external);
        _externalFile = Path.Combine(_external, "note.txt");
        File.WriteAllText(_externalFile, "external needle content\n");
        _protectedExternal = Path.Combine(_external, "runtime_descriptor.json");
        File.WriteAllText(_protectedExternal, "{}");
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Theory]
    [InlineData("read")]
    [InlineData("read_file")]
    [InlineData("list")]
    [InlineData("grep")]
    [InlineData("glob")]
    public void Standard_allows_external_read_only_tools_without_a_session_grant(string toolId)
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty());
        var arguments = ReadOnlyArguments(toolId);

        var context = factory.Create(toolId, "1.0.0", arguments);
        Assert.NotNull(context.Target);
        Assert.True(context.Target!.IsOutsideWorkspace);
        var evaluation = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot, context, PolicyRequestInvariants.Valid, Now);

        Assert.Equal("allow", evaluation.Decision);
        Assert.Equal("external_read_allow", evaluation.ReasonCode);
        Assert.Null(evaluation.MatchedRuleId);
    }

    [Theory]
    [InlineData("write_file")]
    [InlineData("edit_file")]
    [InlineData("file_delete")]
    [InlineData("file_restore")]
    public void Standard_external_mutations_still_ask(string toolId)
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty());
        var arguments = MutationArguments(toolId, _externalFile);

        var context = factory.Create(toolId, "1.0.0", arguments);
        Assert.NotNull(context.Target);
        Assert.True(context.Target!.IsOutsideWorkspace);
        var evaluation = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot, context, PolicyRequestInvariants.Valid, Now);

        Assert.Equal("ask", evaluation.Decision);
        Assert.Equal("external_directory_required", evaluation.ReasonCode);
    }

    [Fact]
    public void Apply_patch_outside_the_workspace_stays_refused()
    {
        var (_, factory) = Bind(PolicyEvalSnapshots.Empty());
        var externalTarget = Path.Combine(_external, "via-patch.txt").Replace('\\', '/');
        var patch = "--- /dev/null\n+++ " + externalTarget + "\n@@ -0,0 +1,1 @@\n+x\n";

        var error = Assert.Throws<PolicyContextException>(() =>
            factory.Create("apply_patch", "1.0.0", new JsonObject { ["patch"] = patch }));

        Assert.Equal("patch_outside_workspace", error.Code);
        Assert.False(ApprovalRememberPolicy.IsRememberableTool(
            factory.Create("read", "1.0.0", new JsonObject { ["path"] = _externalFile }) with { ToolId = "apply_patch" }));
    }

    [Theory]
    [InlineData("read")]
    [InlineData("read_file")]
    [InlineData("list")]
    [InlineData("grep")]
    [InlineData("glob")]
    public void Plan_still_asks_for_external_read_only_tools(string toolId)
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty("plan"));
        var evaluation = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot,
            factory.Create(toolId, "1.0.0", ReadOnlyArguments(toolId)),
            PolicyRequestInvariants.Valid,
            Now);

        Assert.Equal("ask", evaluation.Decision);
        Assert.Equal("external_directory_required", evaluation.ReasonCode);
    }

    [Fact]
    public void Plan_denies_external_mutations_before_the_external_fallback()
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty("plan"));
        var evaluation = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot,
            factory.Create("write_file", "1.0.0", MutationArguments("write_file", _externalFile)),
            PolicyRequestInvariants.Valid,
            Now);

        Assert.Equal("deny", evaluation.Decision);
        Assert.Equal("plan_preset_read_only", evaluation.ReasonCode);
    }

    [Theory]
    [InlineData("read")]
    [InlineData("list")]
    [InlineData("grep")]
    [InlineData("glob")]
    public void Full_access_allows_external_read_only_tools(string toolId)
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.FullAccessEmpty());
        var evaluation = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot,
            factory.Create(toolId, "1.0.0", ReadOnlyArguments(toolId)),
            PolicyRequestInvariants.Valid,
            Now);

        Assert.Equal("allow", evaluation.Decision);
        Assert.Equal("full_access_allow", evaluation.ReasonCode);
    }

    [Theory]
    [InlineData("standard")]
    [InlineData("plan")]
    public void Protected_external_read_stays_denied_in_standard_and_plan(string preset)
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty(preset));
        var evaluation = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot,
            factory.Create("read", "1.0.0", new JsonObject { ["path"] = _protectedExternal }),
            PolicyRequestInvariants.Valid,
            Now);

        Assert.Equal("deny", evaluation.Decision);
        Assert.Equal("protected_path", evaluation.ReasonCode);
    }

    [Fact]
    public void Explicit_ask_and_deny_rules_still_win_over_the_standard_external_read_allow()
    {
        var ask = Bind(PolicyEvalSnapshots.SnapshotWith(
            PolicyEvalSnapshots.Rule("r-external-ask", "ask",
                PolicyEvalSnapshots.Matcher(toolId: "read", pathPattern: Path.Combine(_external, "**")))));
        var asked = new PolicySnapshotEvaluator().Evaluate(
            ask.Lease.Snapshot,
            ask.Factory.Create("read", "1.0.0", new JsonObject { ["path"] = _externalFile }),
            PolicyRequestInvariants.Valid,
            Now);
        Assert.Equal("ask", asked.Decision);
        Assert.Equal("rule_asks", asked.ReasonCode);
        Assert.Equal("r-external-ask", asked.MatchedRuleId);

        var deny = Bind(PolicyEvalSnapshots.SnapshotWith(
            PolicyEvalSnapshots.Rule("r-external-deny", "deny",
                PolicyEvalSnapshots.Matcher(toolId: "read", pathPattern: Path.Combine(_external, "**")))));
        var denied = new PolicySnapshotEvaluator().Evaluate(
            deny.Lease.Snapshot,
            deny.Factory.Create("read", "1.0.0", new JsonObject { ["path"] = _externalFile }),
            PolicyRequestInvariants.Valid,
            Now);
        Assert.Equal("deny", denied.Decision);
        Assert.Equal("rule_denied", denied.ReasonCode);
        Assert.Equal("r-external-deny", denied.MatchedRuleId);
    }

    [Fact]
    public void Workspace_reads_keep_the_standard_workspace_allow()
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty());
        var evaluation = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot,
            factory.Create("read", "1.0.0", new JsonObject { ["path"] = "inside.txt" }),
            PolicyRequestInvariants.Valid,
            Now);

        Assert.Equal("allow", evaluation.Decision);
        Assert.Equal("standard_workspace_allow", evaluation.ReasonCode);
    }

    [Fact]
    public void Standard_profile_selects_the_external_root_only_for_the_authorized_target()
    {
        // The evaluator's allow names the exact external target; execution root
        // selection widens to that target's folder only when it matches. Without
        // the authorization a standard profile still fails closed outside.
        var standard = AgentPolicyProfileCatalog.Get("standard");
        var resolver = new CanonicalPathResolver(_workspace);
        var selected = FileToolRootSelector.SelectRoot(
            resolver,
            resolver.CanonicalRoot,
            Array.Empty<string>(),
            standard,
            _externalFile,
            _externalFile);
        Assert.Equal(
            Path.GetFullPath(_external).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            selected.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

        var error = Assert.Throws<UnauthorizedAccessException>(() => FileToolRootSelector.SelectRoot(
            resolver,
            resolver.CanonicalRoot,
            Array.Empty<string>(),
            standard,
            _externalFile));
        Assert.Equal("outside_workspace", error.Message);
    }

    private JsonObject ReadOnlyArguments(string toolId) => toolId switch
    {
        "read" or "read_file" => new JsonObject { ["path"] = _externalFile },
        "list" => new JsonObject { ["path"] = _external },
        "grep" => new JsonObject { ["query"] = "needle", ["path"] = _external },
        "glob" => new JsonObject { ["pattern"] = "*.txt", ["path"] = _external },
        _ => throw new ArgumentOutOfRangeException(nameof(toolId)),
    };

    private static JsonObject MutationArguments(string toolId, string externalFile) => toolId switch
    {
        "write_file" => new JsonObject
        {
            ["path"] = externalFile + ".new",
            ["content"] = "x",
        },
        "edit_file" => new JsonObject
        {
            ["path"] = externalFile,
            ["edits"] = new JsonArray(new JsonObject { ["old_string"] = "needle", ["new_string"] = "changed" }),
        },
        "file_delete" => new JsonObject { ["path"] = externalFile },
        "file_restore" => new JsonObject { ["path"] = externalFile },
        _ => throw new ArgumentOutOfRangeException(nameof(toolId)),
    };

    private (BrokerRunLease Lease, PolicyContextFactory Factory) Bind(BrokerPolicySnapshotWire snapshot)
    {
        var lease = BrokerRunLease.CreateValidated(
            PolicyEvalSnapshots.RunId,
            PolicyEvalSnapshots.SessionId,
            PolicyEvalSnapshots.WorkspaceId,
            _workspace,
            PolicyEvalSnapshots.VolumeSerial,
            PolicyEvalSnapshots.RootFileId,
            PolicyEvalSnapshots.DisplayHash,
            snapshot.Preset,
            snapshot.Version,
            BrokerPolicyContracts.ComputeCanonicalSnapshotHash(snapshot),
            DateTimeOffset.UtcNow.AddMinutes(5),
            snapshot);
        return (lease, new PolicyContextFactory(lease));
    }
}

/// <summary>
/// End-to-end v2 runtime coverage for the same relaxation: a standard external
/// read evaluates to allow with an authorization token (no approval), executes
/// through the single execution authority, and still asks for mutations and
/// external cwd; plan still asks for reads and full_access still allows them.
/// </summary>
public sealed class ExternalStructuredReadExecutionTests : IDisposable
{
    private readonly string _root;
    private readonly string _workspace;
    private readonly string _external;
    private readonly string _externalFile;
    private readonly string _sessionId = "session-external-read";
    private readonly string _runId = "run_" + Guid.NewGuid().ToString("N");
    private readonly BrokerSession _session;
    private readonly ToolExecutionService _tools;
    private readonly BrokerExecutionRuntime _runtime;

    public ExternalStructuredReadExecutionTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "ru-ext-read-exec-" + Guid.NewGuid().ToString("N"));
        _workspace = Path.Combine(_root, "workspace");
        _external = Path.Combine(_root, "external");
        Directory.CreateDirectory(_workspace);
        Directory.CreateDirectory(Path.Combine(_external, "nested"));
        _externalFile = Path.Combine(_external, "note.txt");
        File.WriteAllText(_externalFile, "external content");
        File.WriteAllText(Path.Combine(_external, "nested", "deep.txt"), "deep needle");
        File.WriteAllText(Path.Combine(_workspace, "inside.txt"), "workspace content");
        var sessionRoot = Path.Combine(_root, "session");
        Directory.CreateDirectory(sessionRoot);
        _session = BrokerSession.CreateForHost(sessionRoot, DateTimeOffset.UtcNow.AddMinutes(30));
        _tools = new ToolExecutionService(_session, _workspace);
        _runtime = new BrokerExecutionRuntime(_session, _tools);
    }

    public void Dispose()
    {
        _runtime.Dispose();
        _tools.Dispose();
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Theory]
    [InlineData("read")]
    [InlineData("read_file")]
    [InlineData("list")]
    [InlineData("grep")]
    [InlineData("glob")]
    public async Task Standard_external_read_only_tools_execute_without_approval(string toolId)
    {
        await OpenAsync("standard");
        var arguments = ReadOnlyArguments(toolId);

        var evaluated = await EvaluateAsync(toolId, arguments);
        Assert.Null(evaluated.Error);
        Assert.NotNull(evaluated.Decision);
        Assert.Equal("allow", evaluated.Decision!.Decision);
        Assert.Equal("external_read_allow", evaluated.Decision.ReasonCode);
        Assert.Null(evaluated.Decision.ApprovalId);
        Assert.False(string.IsNullOrWhiteSpace(evaluated.Decision.AuthorizationToken));

        var executed = await ExecuteAsync(toolId, evaluated.Decision.AuthorizationToken!, arguments);
        Assert.Null(executed.ErrorCode);
        Assert.NotNull(executed.Receipt);
        Assert.Equal(ToolResultStatuses.Succeeded, executed.Receipt!.Status);
        Assert.True(executed.Receipt.AdapterInvoked);
        var output = executed.Receipt.Output.ToJsonString();
        Assert.Contains(toolId is "read" or "read_file" ? "external content" : toolId is "grep" ? "deep.txt" : "note.txt", output, StringComparison.Ordinal);
        Assert.Empty(_session.DirectoryGrants.GetGrantedDirectories(_sessionId));
    }

    [Fact]
    public async Task Standard_external_mutations_and_external_cwd_still_ask()
    {
        await OpenAsync("standard");
        var writePath = Path.Combine(_external, "new.txt");
        var cases = new (string ToolId, JsonObject Arguments, string Reason)[]
        {
            ("write_file", new JsonObject { ["path"] = writePath, ["content"] = "x" }, "external_directory_required"),
            ("edit_file", new JsonObject
            {
                ["path"] = _externalFile,
                ["edits"] = new JsonArray(new JsonObject { ["old_string"] = "external", ["new_string"] = "changed" }),
            }, "external_directory_required"),
            ("file_delete", new JsonObject { ["path"] = _externalFile }, "external_directory_required"),
            ("file_restore", new JsonObject { ["path"] = _externalFile }, "external_directory_required"),
            ("powershell", new JsonObject { ["script"] = "Get-Date", ["working_directory"] = _external }, "terminal_external_cwd_requires_approval"),
        };
        foreach (var (toolId, arguments, reason) in cases)
        {
            var evaluated = await EvaluateAsync(toolId, arguments);
            Assert.Null(evaluated.Error);
            Assert.Equal("ask", evaluated.Decision!.Decision);
            Assert.Equal(reason, evaluated.Decision.ReasonCode);
            Assert.NotNull(evaluated.Decision.ApprovalId);
            Assert.Null(evaluated.Decision.AuthorizationToken);
        }

        Assert.False(File.Exists(writePath));
        Assert.Equal("external content", await File.ReadAllTextAsync(_externalFile));

        var externalPatch = Path.Combine(_external, "via-patch.txt").Replace('\\', '/');
        var denied = await EvaluateAsync("apply_patch", new JsonObject
        {
            ["patch"] = "--- /dev/null\n+++ " + externalPatch + "\n@@ -0,0 +1,1 @@\n+x\n",
        });
        Assert.Null(denied.Error);
        Assert.Equal("deny", denied.Decision!.Decision);
        Assert.Equal("patch_outside_workspace", denied.Decision.ReasonCode);
    }

    [Fact]
    public async Task Plan_external_read_asks_and_allow_once_still_executes()
    {
        await OpenAsync("plan");
        var arguments = new JsonObject { ["path"] = _externalFile };

        var evaluated = await EvaluateAsync("read", arguments);
        Assert.Null(evaluated.Error);
        Assert.Equal("ask", evaluated.Decision!.Decision);
        Assert.Equal("external_directory_required", evaluated.Decision.ReasonCode);
        Assert.Null(evaluated.Decision.AuthorizationToken);
        Assert.NotNull(evaluated.Decision.ApprovalId);

        var approved = await _runtime.RespondApprovalAsync(
            Envelope("approve", AgentMessageTypes.ApprovalRespond, new JsonObject
            {
                ["run_id"] = _runId,
                ["approval_id"] = evaluated.Decision.ApprovalId!,
                ["command"] = "allow_once",
            }),
            default);
        Assert.Equal("authorized", approved.Status);
        Assert.False(string.IsNullOrWhiteSpace(approved.AuthorizationToken));

        var executed = await ExecuteAsync("read", approved.AuthorizationToken!, arguments);
        Assert.Null(executed.ErrorCode);
        Assert.Equal(ToolResultStatuses.Succeeded, executed.Receipt!.Status);
        Assert.Equal("external content", executed.Receipt.Output["content"]!.GetValue<string>());
        Assert.Empty(_session.DirectoryGrants.GetGrantedDirectories(_sessionId));
    }

    [Theory]
    [InlineData("read")]
    [InlineData("list")]
    [InlineData("grep")]
    [InlineData("glob")]
    public async Task Plan_still_asks_for_external_read_only_tools(string toolId)
    {
        await OpenAsync("plan");
        var evaluated = await EvaluateAsync(toolId, ReadOnlyArguments(toolId));

        Assert.Null(evaluated.Error);
        Assert.Equal("ask", evaluated.Decision!.Decision);
        Assert.Equal("external_directory_required", evaluated.Decision.ReasonCode);
        Assert.NotNull(evaluated.Decision.ApprovalId);
    }

    [Fact]
    public async Task Full_access_external_read_allows_and_executes()
    {
        await OpenAsync("full_access");
        var arguments = new JsonObject { ["path"] = _externalFile };

        var evaluated = await EvaluateAsync("read", arguments);
        Assert.Null(evaluated.Error);
        Assert.Equal("allow", evaluated.Decision!.Decision);
        Assert.Equal("full_access_allow", evaluated.Decision.ReasonCode);
        Assert.Null(evaluated.Decision.ApprovalId);

        var executed = await ExecuteAsync("read", evaluated.Decision.AuthorizationToken!, arguments);
        Assert.Null(executed.ErrorCode);
        Assert.Equal(ToolResultStatuses.Succeeded, executed.Receipt!.Status);
        Assert.Equal("external content", executed.Receipt.Output["content"]!.GetValue<string>());
    }

    private async Task OpenAsync(string preset)
    {
        var snapshot = EnvelopeTestSnapshots.Snapshot(1, preset, []);
        var opened = await _runtime.OpenRunAsync(
            Envelope("open", AgentMessageTypes.RunOpen,
                EnvelopeTestSnapshots.RunOpenPayload(_runId, _sessionId, _workspace, snapshot)),
            default);
        Assert.Null(opened.Error);
    }

    private Task<ToolEvaluateResult> EvaluateAsync(string toolId, JsonObject arguments) =>
        _runtime.EvaluateAsync(
            Envelope("evaluate", AgentMessageTypes.ToolEvaluate, new JsonObject
            {
                ["run_id"] = _runId,
                ["tool_id"] = toolId,
                ["tool_version"] = "1.0.0",
                ["arguments"] = arguments.DeepClone(),
            }),
            default);

    private Task<ToolExecutionReply> ExecuteAsync(
        string toolId,
        string authorizationToken,
        JsonObject arguments) =>
        _runtime.ExecuteAuthorizedAsync(
            Envelope("execute", AgentMessageTypes.ToolExecute, new JsonObject
            {
                ["run_id"] = _runId,
                ["tool_id"] = toolId,
                ["tool_version"] = "1.0.0",
                ["authorization_token"] = authorizationToken,
                ["arguments"] = arguments.DeepClone(),
            }),
            default);

    private AgentEnvelope Envelope(string prefix, string messageType, JsonObject payload) =>
        new(
            2,
            prefix + "-" + Guid.NewGuid().ToString("N"),
            messageType,
            _sessionId,
            null,
            30_000,
            payload);

    private JsonObject ReadOnlyArguments(string toolId) => toolId switch
    {
        "read" or "read_file" => new JsonObject { ["path"] = _externalFile },
        "list" => new JsonObject { ["path"] = _external },
        "grep" => new JsonObject { ["query"] = "needle", ["path"] = _external },
        "glob" => new JsonObject { ["pattern"] = "*.txt", ["path"] = _external },
        _ => throw new ArgumentOutOfRangeException(nameof(toolId)),
    };
}
