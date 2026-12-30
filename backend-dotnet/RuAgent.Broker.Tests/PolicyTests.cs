using System.Text.Json.Nodes;
using RuAgent.Broker.Policy;
using RuAgent.Broker.Policy.Commands;
using RuAgent.Protocol.Harness;
using RuAgent.Broker.Tools;
using RuAgent.Broker.Tools.Terminal;
using RuAgent.Protocol;
using RuAgent.Protocol.Tools;
using BrokerRunLease = RuAgent.Broker.Runtime.BrokerRunLease;
using Xunit;

namespace RuAgent.Broker.Tests;

public sealed class PolicyTests
{
    [Theory]
    [InlineData(RiskClass.Read, false)]
    [InlineData(RiskClass.Reversible, false)]
    [InlineData(RiskClass.External, true)]
    [InlineData(RiskClass.Destructive, true)]
    public void Policy_matches_approval_requirement(RiskClass risk, bool approval)
    {
        var decision = new ToolPolicyEngine().Evaluate(
            new PolicyGrant(
                "session-1",
                new HashSet<string>([ToolScope.WorkspaceWrite], StringComparer.Ordinal),
                DateTimeOffset.UtcNow.AddMinutes(1)),
            Manifest(risk, [ToolScope.WorkspaceWrite]));

        Assert.True(decision.Allowed);
        Assert.Equal(approval, decision.RequiresApproval);
    }

    [Fact]
    public void Policy_rejects_missing_scope_and_expired_grant()
    {
        var manifest = Manifest(RiskClass.Read, [ToolScope.WorkspaceRead]);
        var engine = new ToolPolicyEngine();

        Assert.Equal(
            "scope_missing",
            engine.Evaluate(
                new PolicyGrant("session-1", new HashSet<string>(), DateTimeOffset.UtcNow.AddMinutes(1)),
                manifest).Code);
        Assert.Equal(
            "session_expired",
            engine.Evaluate(
                new PolicyGrant("session-1", new HashSet<string>([ToolScope.WorkspaceRead]), DateTimeOffset.UtcNow.AddSeconds(-1)),
                manifest).Code);
    }

    [Fact]
    public void Agent_profile_keeps_terminal_network_ungranted()
    {
        Assert.DoesNotContain(ToolScope.TerminalNetwork, CapabilityProfile.Agent.Scopes());
    }

    [Fact]
    public void ReversibleWriteRequiresApprovalByFlag()
    {
        var manifest = MakeManifest("files.write", ToolScope.WorkspaceWrite,
            RiskClass.Reversible, requiresApproval: true);
        var decision = new ToolPolicyEngine().Evaluate(MakeGrant(ToolScope.WorkspaceWrite), manifest);
        Assert.True(decision.Allowed);
        Assert.True(decision.RequiresApproval);
    }

    [Fact]
    public void ReadToolsNeverRequireApproval()
    {
        var manifest = MakeManifest("files.read", ToolScope.WorkspaceRead,
            RiskClass.Read, requiresApproval: false);
        var decision = new ToolPolicyEngine().Evaluate(MakeGrant(ToolScope.WorkspaceRead), manifest);
        Assert.False(decision.RequiresApproval);
    }

    [Fact]
    public void Full_terminal_network_scope_does_not_bypass_terminal_policy()
    {
        var decision = new ToolPolicyEngine().Evaluate(
            MakeGrant(ToolScope.TerminalExecute),
            new ToolCatalog(ToolBindingRegistryTests.ExecutableStubs()).Registry.Get("run_process", "1.0.0").Manifest);

        Assert.True(decision.Allowed);
        Assert.True(decision.RequiresApproval);
    }

    [Fact]
    public void Reversible_terminal_run_requires_approval()
    {
        var decision = new ToolPolicyEngine().Evaluate(
            MakeGrant(ToolScope.TerminalExecute, ToolScope.TerminalNetwork),
            new ToolCatalog(ToolBindingRegistryTests.ExecutableStubs()).Registry.Get("run_process", "1.0.0").Manifest);

        Assert.True(decision.Allowed);
        Assert.True(decision.RequiresApproval);
    }

    private static PolicyGrant MakeGrant(params string[] scopes) =>
        new("s1", scopes.ToHashSet(), DateTimeOffset.UtcNow.AddMinutes(5));

    private static ToolManifest MakeManifest(string id, string scope, RiskClass risk,
        bool requiresApproval) => new(
        id, "1.0.0", "builtin", risk,
        new HashSet<string>([scope]), new JsonObject { ["type"] = "object" },
        new JsonObject { ["type"] = "object" }, 30_000, 256 * 1024, "builtin",
        RequiresApproval: requiresApproval);

    private static ToolManifest Manifest(RiskClass risk, string[] scopes) => new(
        "files.write",
        "1.0.0",
        "builtin",
        risk,
        new HashSet<string>(scopes, StringComparer.Ordinal),
        new JsonObject { ["type"] = "object" },
        new JsonObject { ["type"] = "object" },
        10_000,
        64 * 1024,
        "builtin",
        WorkspaceRequired: true);
}

public sealed partial class PolicyEvaluationTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 24, 12, 0, 0, TimeSpan.Zero);

    public static TheoryData<string, AgentPolicySubject, string> CanonicalProfileMatrix => new()
    {
        { "plan", AgentPolicySubject.WorkspaceRead, "allow" },
        { "plan", AgentPolicySubject.Web, "allow" },
        { "plan", AgentPolicySubject.WorkspaceMutation, "deny" },
        { "plan", AgentPolicySubject.WorkspaceTerminal, "deny" },
        { "plan", AgentPolicySubject.ExternalStructuredRead, "ask" },
        { "plan", AgentPolicySubject.ExternalStructuredFile, "ask" },
        { "plan", AgentPolicySubject.ExternalTerminal, "deny" },
        { "plan", AgentPolicySubject.StructuredProtectedPath, "deny" },
        { "plan", AgentPolicySubject.HardInvalid, "deny" },
        { "standard", AgentPolicySubject.WorkspaceRead, "allow" },
        { "standard", AgentPolicySubject.Web, "allow" },
        { "standard", AgentPolicySubject.WorkspaceMutation, "allow" },
        { "standard", AgentPolicySubject.WorkspaceTerminal, "allow" },
        { "standard", AgentPolicySubject.ExternalStructuredRead, "allow" },
        { "standard", AgentPolicySubject.ExternalStructuredFile, "ask" },
        { "standard", AgentPolicySubject.ExternalTerminal, "ask" },
        { "standard", AgentPolicySubject.StructuredProtectedPath, "deny" },
        { "standard", AgentPolicySubject.HardInvalid, "deny" },
        { "full_access", AgentPolicySubject.WorkspaceRead, "allow" },
        { "full_access", AgentPolicySubject.Web, "allow" },
        { "full_access", AgentPolicySubject.WorkspaceMutation, "allow" },
        { "full_access", AgentPolicySubject.WorkspaceTerminal, "allow" },
        { "full_access", AgentPolicySubject.ExternalStructuredRead, "allow" },
        { "full_access", AgentPolicySubject.ExternalStructuredFile, "allow" },
        { "full_access", AgentPolicySubject.ExternalTerminal, "allow" },
        { "full_access", AgentPolicySubject.StructuredProtectedPath, "allow" },
        { "full_access", AgentPolicySubject.HardInvalid, "deny" },
    };

    [Fact]
    public void Standard_boundary_asks_outside_and_allows_inside_after_grant()
    {
        var external = Path.Combine(Path.GetTempPath(), "ru-policy-external-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(external);
        try
        {
            var snapshot = PolicyEvalSnapshots.Empty();
            var (lease, factory) = Bind(snapshot);
            var grants = new SessionDirectoryGrantRegistry();
            var evaluator = new PolicySnapshotEvaluator(grants);
            var path = Path.Combine(external, "note.txt");

            var before = evaluator.Evaluate(
                lease.Snapshot,
                FileCall(factory, "files.delete", path),
                PolicyRequestInvariants.Valid,
                Now);
            Assert.Equal("ask", before.Decision);
            Assert.Equal("external_directory_required", before.ReasonCode);

            grants.Add(PolicyEvalSnapshots.SessionId, CanonicalDirectoryIdentity.CreateExisting(external));
            var after = evaluator.Evaluate(
                lease.Snapshot,
                FileCall(factory, "files.delete", path),
                PolicyRequestInvariants.Valid,
                Now);
            Assert.Equal("allow", after.Decision);
        }
        finally
        {
            Directory.Delete(external, recursive: true);
        }
    }

    [Fact]
    public void Standard_workspace_launches_allow_arbitrary_commands()
    {
        var snapshot = PolicyEvalSnapshots.Empty();
        var (lease, factory) = Bind(snapshot);
        var evaluator = new PolicySnapshotEvaluator(new SessionDirectoryGrantRegistry());

        var git = evaluator.Evaluate(
            lease.Snapshot, Terminal(factory, "git", "status"), PolicyRequestInvariants.Valid, Now);
        var delete = evaluator.Evaluate(
            lease.Snapshot, Terminal(factory, "rm", "old.txt"), PolicyRequestInvariants.Valid, Now);
        var network = evaluator.Evaluate(
            lease.Snapshot, Terminal(factory, "git", "push"), PolicyRequestInvariants.Valid, Now);
        var unknown = evaluator.Evaluate(
            lease.Snapshot, Terminal(factory, "mystery-tool.exe"), PolicyRequestInvariants.Valid, Now);

        Assert.Equal("allow", git.Decision);
        Assert.Equal("allow", delete.Decision);
        Assert.Equal("workspace_terminal_allow", delete.ReasonCode);
        Assert.Equal("allow", network.Decision);
        Assert.Equal("workspace_terminal_allow", network.ReasonCode);
        Assert.Equal("allow", unknown.Decision);
        Assert.Equal("workspace_terminal_allow", unknown.ReasonCode);
    }

    [Theory]
    [MemberData(nameof(CanonicalProfileMatrix))]
    public void Canonical_profile_matrix_matches_each_policy_subject(
        string preset,
        AgentPolicySubject subject,
        string expectedDecision)
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty(preset));
        var profile = AgentPolicyProfileCatalog.Get(preset);

        Assert.Equal(expectedDecision, DecisionText(profile.DecisionFor(subject)));

        var evaluation = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot,
            ProfileMatrixContext(factory, subject),
            PolicyRequestInvariants.Valid,
            Now);

        // Plan's read-only gate denies a mutation before the external fallback, so
        // an external write under plan is denied rather than reaching the ask value.
        var expectedEffective = string.Equals(preset, "plan", StringComparison.Ordinal)
            && subject == AgentPolicySubject.ExternalStructuredFile
                ? "deny"
                : expectedDecision;
        Assert.Equal(expectedEffective, evaluation.Decision);
    }

    [Fact]
    public void Standard_file_folder_grant_does_not_authorize_external_terminal()
    {
        var external = Path.Combine(Path.GetTempPath(), "ru-policy-terminal-grant-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(external);
        try
        {
            var (lease, factory) = Bind(PolicyEvalSnapshots.Empty());
            var grants = new SessionDirectoryGrantRegistry();
            grants.Add(PolicyEvalSnapshots.SessionId, CanonicalDirectoryIdentity.CreateExisting(external));
            var context = factory.Create(
                "bash",
                "1.0.0",
                new JsonObject
                {
                    ["mode"] = "run",
                    ["executable"] = "git",
                    ["arguments"] = new JsonArray("status"),
                    ["working_directory"] = external,
                });

            var evaluation = new PolicySnapshotEvaluator(grants).Evaluate(
                lease.Snapshot,
                context,
                PolicyRequestInvariants.Valid,
                Now);

            Assert.Equal("ask", evaluation.Decision);
        }
        finally
        {
            Directory.Delete(external, recursive: true);
        }
    }

    [Fact]
    public void Obsolete_sandbox_field_is_rejected()
    {
        var (_, factory) = Bind(PolicyEvalSnapshots.Empty());

        var error = Assert.Throws<PolicyContextException>(() =>
            factory.Create(
                "bash",
                "1.0.0",
                new JsonObject
                {
                    ["mode"] = "run",
                    ["executable"] = "git",
                    ["arguments"] = new JsonArray("status"),
                    ["sandbox"] = "off",
                }));

        Assert.Equal("malformed_call", error.Code);
    }

    [Theory]
    [InlineData("plan", "deny")]
    [InlineData("standard", "ask")]
    [InlineData("full_access", "allow")]
    public void Protected_terminal_cwd_uses_the_terminal_profile(
        string preset,
        string expectedDecision)
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-policy-protected-cwd-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "harness_key"));
        try
        {
            var (lease, factory) = Bind(PolicyEvalSnapshots.Empty(preset), root);
            var context = factory.Create(
                "bash",
                "1.0.0",
                new JsonObject
                {
                    ["mode"] = "run",
                    ["executable"] = "git",
                    ["arguments"] = new JsonArray("status"),
                    ["working_directory"] = "harness_key",
                });

            var evaluation = new PolicySnapshotEvaluator().Evaluate(
                lease.Snapshot,
                context,
                PolicyRequestInvariants.Valid,
                Now);

            Assert.Equal(expectedDecision, evaluation.Decision);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData("plan", "deny")]
    [InlineData("standard", "ask")]
    [InlineData("full_access", "allow")]
    public void External_terminal_cwd_uses_the_terminal_profile(
        string preset,
        string expectedDecision)
    {
        var parent = Path.Combine(Path.GetTempPath(), "ru-policy-external-cwd-" + Guid.NewGuid().ToString("N"));
        var root = Path.Combine(parent, "workspace");
        var outside = Path.Combine(parent, "outside");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(outside);
        try
        {
            var (lease, factory) = Bind(PolicyEvalSnapshots.Empty(preset), root);
            var context = factory.Create(
                "bash",
                "1.0.0",
                new JsonObject
                {
                    ["mode"] = "run",
                    ["executable"] = "git",
                    ["arguments"] = new JsonArray("status"),
                    ["working_directory"] = outside,
                });

            var evaluation = new PolicySnapshotEvaluator().Evaluate(
                lease.Snapshot,
                context,
                PolicyRequestInvariants.Valid,
                Now);

            Assert.Equal(expectedDecision, evaluation.Decision);
        }
        finally
        {
            Directory.Delete(parent, recursive: true);
        }
    }

    [Theory]
    [InlineData("plan", "deny", "protected_path")]
    [InlineData("standard", "deny", "protected_path")]
    [InlineData("full_access", "allow", "full_access_allow")]
    public void Protected_structured_file_target_follows_the_preset(string preset, string decision, string reasonCode)
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty(preset));

        var evaluation = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot,
            FileCall(factory, "files.write", "runtime_descriptor.json"),
            PolicyRequestInvariants.Valid,
            Now);

        Assert.Equal(decision, evaluation.Decision);
        Assert.Equal(reasonCode, evaluation.ReasonCode);
    }

    [Theory]
    [InlineData("plan", "deny", "protected_path")]
    [InlineData("standard", "deny", "protected_path")]
    [InlineData("full_access", "allow", "full_access_allow")]
    public void Workspace_hook_configuration_follows_the_protected_path_rule(string preset, string decision, string reasonCode)
    {
        // A hook runs its command around later tool calls without terminal policy, so a
        // model allowed to write it in standard could run what deny and ask rules refuse.
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty(preset));

        var evaluation = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot,
            FileCall(factory, "files.write", @".ru\hooks.json"),
            PolicyRequestInvariants.Valid,
            Now);

        Assert.Equal(decision, evaluation.Decision);
        Assert.Equal(reasonCode, evaluation.ReasonCode);
    }

    [Theory]
    [InlineData("plan", "deny", "protected_path")]
    [InlineData("standard", "deny", "protected_path")]
    [InlineData("full_access", "allow", "full_access_allow")]
    public void A_user_plugin_follows_the_protected_path_rule(string preset, string decision, string reasonCode)
    {
        // ADR 0044: a plugin's hooks run once approved and its guidance reaches every run,
        // so the model must not write one in plan or standard; full_access stays literally full.
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty(preset));
        var evaluator = new PolicySnapshotEvaluator();
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        foreach (var path in new[]
        {
            Path.Combine(profile, ".ru", "plugins", "team", "hooks.json"),
            Path.Combine(localAppData, "Ru", "plugin-preferences.json"),
        })
        {
            var evaluation = evaluator.Evaluate(lease.Snapshot, FileCall(factory, "files.write", path), PolicyRequestInvariants.Valid, Now);
            Assert.Equal(decision, evaluation.Decision);
            Assert.Equal(reasonCode, evaluation.ReasonCode);
        }
    }

    [Theory]
    [InlineData("plan", "deny", "plan_preset_read_only")]
    [InlineData("standard", "ask", "mcp_call_requires_approval")]
    [InlineData("full_access", "allow", "full_access_allow")]
    public void An_mcp_call_takes_the_external_terminal_decision(string preset, string decision, string reasonCode)
    {
        // ADR 0025: starting a server or calling its tool runs a user-chosen program.
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty(preset));
        var evaluator = new PolicySnapshotEvaluator();

        foreach (var arguments in new[]
        {
            new JsonObject { ["op"] = "call", ["server"] = "github", ["tool"] = "create_issue", ["arguments"] = "{}" },
            new JsonObject { ["op"] = "list_tools", ["server"] = "github" },
        })
        {
            var evaluation = evaluator.Evaluate(lease.Snapshot, factory.Create("mcp", "1.0.0", arguments), PolicyRequestInvariants.Valid, Now);
            Assert.Equal(decision, evaluation.Decision);
            Assert.Equal(reasonCode, evaluation.ReasonCode);
        }
    }

    [Theory]
    [InlineData("plan")]
    [InlineData("standard")]
    [InlineData("full_access")]
    public void Listing_declared_mcp_servers_needs_no_approval(string preset)
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty(preset));

        var evaluation = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot, factory.Create("mcp", "1.0.0", new JsonObject { ["op"] = "list_servers" }), PolicyRequestInvariants.Valid, Now);

        Assert.Equal("allow", evaluation.Decision);
    }

    [Fact]
    public void An_always_allow_rule_covers_exactly_its_mcp_server_and_tool()
    {
        var rule = PolicyEvalSnapshots.Rule("r-mcp", "allow",
            PolicyEvalSnapshots.Matcher(toolId: "mcp", resolvedExecutable: "mcp:github", argvPattern: ["call", "create_issue"]));
        var (lease, factory) = Bind(PolicyEvalSnapshots.SnapshotWith(rule));
        var evaluator = new PolicySnapshotEvaluator();
        PolicyEvaluation Call(string server, string tool) => evaluator.Evaluate(lease.Snapshot,
            factory.Create("mcp", "1.0.0", new JsonObject { ["op"] = "call", ["server"] = server, ["tool"] = tool, ["arguments"] = """{"title":"x"}""" }),
            PolicyRequestInvariants.Valid, Now);

        Assert.Equal("allow", Call("github", "create_issue").Decision);
        Assert.Equal("ask", Call("github", "delete_repo").Decision);
        Assert.Equal("ask", Call("other", "create_issue").Decision);
    }

    [Fact]
    public void A_remembered_list_tools_approval_never_covers_a_call()
    {
        // The rule allow_always saves copies the binding's executable and argv; for
        // list_tools that is ["list_tools"], which must not match any call.
        var (_, listFactory) = Bind(PolicyEvalSnapshots.Empty());
        var listed = listFactory.Create("mcp", "1.0.0", new JsonObject { ["op"] = "list_tools", ["server"] = "github" });
        var rule = PolicyEvalSnapshots.Rule("r-list", "allow", PolicyEvalSnapshots.Matcher(
            toolId: "mcp", resolvedExecutable: listed.ResolvedExecutable, argvPattern: listed.Argv, operationClass: listed.OperationClass));
        var (lease, factory) = Bind(PolicyEvalSnapshots.SnapshotWith(rule));
        var evaluator = new PolicySnapshotEvaluator();

        var call = evaluator.Evaluate(lease.Snapshot,
            factory.Create("mcp", "1.0.0", new JsonObject { ["op"] = "call", ["server"] = "github", ["tool"] = "delete_repo" }),
            PolicyRequestInvariants.Valid, Now);
        var relist = evaluator.Evaluate(lease.Snapshot,
            factory.Create("mcp", "1.0.0", new JsonObject { ["op"] = "list_tools", ["server"] = "github" }),
            PolicyRequestInvariants.Valid, Now);

        Assert.Equal(["list_tools"], listed.Argv);
        Assert.Equal("ask", call.Decision);
        Assert.Equal("allow", relist.Decision);
    }

    [Theory]
    [InlineData("""{"op":"run"}""")]
    [InlineData("""{"op":"call","tool":"x"}""")]
    [InlineData("""{"op":"call","server":"github"}""")]
    [InlineData("""{"op":"call","server":"github","tool":"create_*"}""")]
    [InlineData("""{"op":"call","server":"Git Hub","tool":"x"}""")]
    public void A_malformed_mcp_call_is_refused(string arguments)
    {
        var (_, factory) = Bind(PolicyEvalSnapshots.Empty());

        Assert.Throws<PolicyContextException>(() => factory.Create("mcp", "1.0.0", JsonNode.Parse(arguments)!.AsObject()));
    }

    [Fact]
    public void Full_access_allows_terminal_risks_web_and_external()
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.FullAccessEmpty());
        var evaluator = new PolicySnapshotEvaluator(new SessionDirectoryGrantRegistry());

        var git = evaluator.Evaluate(
            lease.Snapshot, Terminal(factory, "git", "status"), PolicyRequestInvariants.Valid, Now);
        var delete = evaluator.Evaluate(
            lease.Snapshot, Terminal(factory, "rm", "old.txt"), PolicyRequestInvariants.Valid, Now);
        var network = evaluator.Evaluate(
            lease.Snapshot, Terminal(factory, "git", "push"), PolicyRequestInvariants.Valid, Now);
        var unknown = evaluator.Evaluate(
            lease.Snapshot, Terminal(factory, "mystery-tool.exe"), PolicyRequestInvariants.Valid, Now);
        var web = evaluator.Evaluate(
            lease.Snapshot, factory.Create("web_search", "1.0.0", new JsonObject { ["query"] = "ru" }),
            PolicyRequestInvariants.Valid, Now);
        var external = evaluator.Evaluate(
            lease.Snapshot, FileCall(factory, "files.read", @"C:\Windows\outside.txt"),
            PolicyRequestInvariants.Valid, Now);
        var shell = evaluator.Evaluate(
            lease.Snapshot, Shell(factory, "Get-Date"), PolicyRequestInvariants.Valid, Now);

        Assert.Equal("allow", git.Decision);
        Assert.Equal("full_access_allow", git.ReasonCode);
        Assert.Equal("allow", delete.Decision);
        Assert.Equal("full_access_allow", delete.ReasonCode);
        Assert.Equal("allow", network.Decision);
        Assert.Equal("full_access_allow", network.ReasonCode);
        Assert.Equal("allow", unknown.Decision);
        Assert.Equal("full_access_allow", unknown.ReasonCode);
        Assert.Equal("allow", web.Decision);
        Assert.Equal("full_access_allow", web.ReasonCode);
        Assert.Equal("allow", external.Decision);
        Assert.Equal("full_access_allow", external.ReasonCode);
        Assert.Equal("allow", shell.Decision);
        Assert.Equal("full_access_allow", shell.ReasonCode);
    }

    [Theory]
    [InlineData("Get-Date", "allow", "workspace_terminal_allow")]
    [InlineData("Remove-Item ./old.txt", "allow", "workspace_terminal_allow")]
    [InlineData("& $tool", "allow", "workspace_terminal_allow")]
    public void Workspace_shell_allows_regardless_of_ast_classification(string script, string decision, string reason)
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty());
        var evaluation = new PolicySnapshotEvaluator(new SessionDirectoryGrantRegistry()).Evaluate(
            lease.Snapshot,
            Shell(factory, script),
            PolicyRequestInvariants.Valid,
            Now);

        Assert.Equal(decision, evaluation.Decision);
        Assert.Equal(reason, evaluation.ReasonCode);
    }

    [Fact]
    public void Web_tools_allow_on_plan_preset()
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty("plan"));
        var arguments = new JsonObject { ["query"] = "ru" };

        var evaluation = new PolicySnapshotEvaluator(new SessionDirectoryGrantRegistry()).Evaluate(
            lease.Snapshot,
            factory.Create("web_search", "1.0.0", arguments),
            PolicyRequestInvariants.Valid,
            Now);
        Assert.Equal("allow", evaluation.Decision);
    }

    [Fact]
    public void Standard_preset_allows_web_without_approval()
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty());
        var verdict = new PolicySnapshotEvaluator(new SessionDirectoryGrantRegistry()).Evaluate(
            lease.Snapshot,
            factory.Create("web_search", "1.0.0", new JsonObject { ["query"] = "ru" }),
            PolicyRequestInvariants.Valid,
            Now);
        Assert.Equal("allow", verdict.Decision);
    }

    [Fact]
    public void Skill_tool_is_a_target_free_read_context()
    {
        var (_, factory) = Bind(PolicyEvalSnapshots.Empty());

        var context = factory.Create("skill", "1.0.0", new JsonObject { ["query"] = "pdf" });

        Assert.Null(context.Target);
        Assert.Null(context.RelativePathInsideWorkspace);
        Assert.Equal(PolicyOperationClasses.Read, context.OperationClass);
    }

    [Theory]
    [InlineData("plan")]
    [InlineData("standard")]
    [InlineData("full_access")]
    public void Skill_tool_is_allowed_by_every_preset(string preset)
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty(preset));

        var verdict = new PolicySnapshotEvaluator(new SessionDirectoryGrantRegistry()).Evaluate(
            lease.Snapshot,
            factory.Create("skill", "1.0.0", new JsonObject { ["name"] = "pdf.analyzer" }),
            PolicyRequestInvariants.Valid,
            Now);

        Assert.Equal("allow", verdict.Decision);
    }

    [Fact]
    public void Unknown_tool_id_stays_a_malformed_model_call()
    {
        var (_, factory) = Bind(PolicyEvalSnapshots.Empty());

        var error = Assert.Throws<PolicyContextException>(
            () => factory.Create("not_a_ru_tool", "1.0.0", new JsonObject()));

        Assert.Equal("malformed_call", error.Code);
        Assert.Contains("unknown tool id", error.Hint, StringComparison.Ordinal);
    }

    [Fact]
    public void An_advertised_tool_without_a_policy_branch_is_a_named_host_defect()
    {
        // "read" is advertised and Broker-bound; this pins the classification a
        // future missing switch arm receives without needing an unconfigured tool.
        var error = PolicyContextFactory.UnconfiguredTool("read");

        Assert.Equal("tool_policy_unconfigured", error.Code);
        Assert.Contains("product defect", error.Hint, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_broker_evaluated_advertised_tool_has_a_policy_branch()
    {
        var (_, factory) = Bind(PolicyEvalSnapshots.Empty());

        // ask_user is Host-intercepted and agent_apply is evaluated by the Host's
        // apply service before gateway dispatch; the Broker never builds a policy
        // context for either, so they are outside this invariant.
        foreach (var tool in AgentToolDescriptorTable.BrokerBound
                     .Where(tool => tool.Id is not "agent_apply"))
        {
            try
            {
                factory.Create(tool.Id, "1.0.0", new JsonObject());
            }
            catch (PolicyContextException error)
            {
                Assert.True(
                    error.Code != "tool_policy_unconfigured",
                    $"{tool.Id} has no PolicyContextFactory branch.");
            }
        }
    }

    /// <remarks>
    /// Documents current behavior. The web manifests still carry the approval flag, but the v2 snapshot
    /// evaluator allows both web tools under the standard preset (standard_web_allow) with no approval.
    /// The manifest flag is not consulted on that path (the v1 engine that honoured it was removed).
    /// </remarks>
    [Theory]
    [InlineData("web_search")]
    [InlineData("web_fetch")]
    public void Standard_v2_web_tools_skip_approval_although_their_manifest_requires_it(string toolId)
    {
        var manifest = new ToolCatalog(ToolBindingRegistryTests.ExecutableStubs()).Registry.Get(toolId, "1.0.0").Manifest;
        Assert.True(manifest.RequiresApproval);

        var arguments = toolId == "web_search"
            ? new JsonObject { ["query"] = "ru" }
            : new JsonObject { ["url"] = "https://example.com" };
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty());
        var verdict = new PolicySnapshotEvaluator(new SessionDirectoryGrantRegistry()).Evaluate(
            lease.Snapshot,
            factory.Create(toolId, "1.0.0", arguments),
            PolicyRequestInvariants.Valid,
            Now);

        Assert.Equal("allow", verdict.Decision);
        Assert.Equal("standard_web_allow", verdict.ReasonCode);
    }

    [Fact]
    public void Plan_web_allow_rule_does_not_reintroduce_the_old_gate()
    {
        var snapshot = PolicyEvalSnapshots.SnapshotWith(
                PolicyEvalSnapshots.Rule(
                    "r-allow-web",
                    "allow",
                    PolicyEvalSnapshots.Matcher(toolId: "web_search")))
            with { Preset = "plan" };
        var (lease, factory) = Bind(snapshot);

        var evaluation = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot,
            factory.Create("web_search", "1.0.0", new JsonObject { ["query"] = "ru" }),
            PolicyRequestInvariants.Valid,
            Now);

        Assert.Equal("allow", evaluation.Decision);
    }

    [Fact]
    public void Web_approval_rule_overrides_still_win()
    {
        var snapshot = PolicyEvalSnapshots.SnapshotWith(
            PolicyEvalSnapshots.Rule(
                "r-deny-web",
                "deny",
                PolicyEvalSnapshots.Matcher(toolId: "web_search")));
        var (lease, factory) = Bind(snapshot);
        var arguments = new JsonObject { ["query"] = "ru" };

        var gated = new PolicySnapshotEvaluator(new SessionDirectoryGrantRegistry());
        var denied = gated.Evaluate(
            lease.Snapshot,
            factory.Create("web_search", "1.0.0", arguments),
            PolicyRequestInvariants.Valid,
            Now);
        Assert.Equal("deny", denied.Decision);
        Assert.Equal("r-deny-web", denied.MatchedRuleId);
    }

    [Fact]
    public void Protocol_invariants_deny_before_any_rule_evaluation()
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.SnapshotWith(
            PolicyEvalSnapshots.AllowAllRule()));
        var context = factory.Create("read", "1.0.0", new JsonObject { ["path"] = "notes/a.txt" });
        var evaluator = new PolicySnapshotEvaluator();

        AssertDeny(evaluator.Evaluate(lease.Snapshot, context, Inv(schemaValid: false), Now), "schema_invalid");
        AssertDeny(evaluator.Evaluate(lease.Snapshot, context, Inv(requestBound: false), Now), "request_unbound");
        AssertDeny(evaluator.Evaluate(lease.Snapshot, context, Inv(notExpired: false), Now), "request_expired");
        AssertDeny(evaluator.Evaluate(lease.Snapshot, context, Inv(intentHash: false), Now), "intent_hash_invalid");
    }

    [Fact]
    public void Deny_beats_allow_regardless_of_snapshot_order()
    {
        var allowThenDeny = PolicyEvalSnapshots.SnapshotWith(
            PolicyEvalSnapshots.Rule("r-allow", "allow", PolicyEvalSnapshots.Matcher(toolId: "read")),
            PolicyEvalSnapshots.Rule("r-deny", "deny", PolicyEvalSnapshots.Matcher(toolId: "read")));
        var denyThenAllow = PolicyEvalSnapshots.SnapshotWith(
            PolicyEvalSnapshots.Rule("r-deny", "deny", PolicyEvalSnapshots.Matcher(toolId: "read")),
            PolicyEvalSnapshots.Rule("r-allow", "allow", PolicyEvalSnapshots.Matcher(toolId: "read")));

        var (firstLease, firstFactory) = Bind(allowThenDeny);
        var first = new PolicySnapshotEvaluator().Evaluate(
            firstLease.Snapshot,
            firstFactory.Create("read", "1.0.0", new JsonObject { ["path"] = "a.txt" }),
            PolicyRequestInvariants.Valid,
            Now);
        Assert.Equal("deny", first.Decision);
        Assert.Equal("r-deny", first.MatchedRuleId);

        var (secondLease, secondFactory) = Bind(denyThenAllow);
        var second = new PolicySnapshotEvaluator().Evaluate(
            secondLease.Snapshot,
            secondFactory.Create("read", "1.0.0", new JsonObject { ["path"] = "a.txt" }),
            PolicyRequestInvariants.Valid,
            Now);
        Assert.Equal("deny", second.Decision);
        Assert.Equal("r-deny", second.MatchedRuleId);
    }

    [Fact]
    public void Ask_beats_allow_regardless_of_snapshot_order()
    {
        var allowThenAsk = PolicyEvalSnapshots.SnapshotWith(
            PolicyEvalSnapshots.Rule("r-allow", "allow", PolicyEvalSnapshots.Matcher(toolId: "read")),
            PolicyEvalSnapshots.Rule("r-ask", "ask", PolicyEvalSnapshots.Matcher(toolId: "read")));
        var askThenAllow = PolicyEvalSnapshots.SnapshotWith(
            PolicyEvalSnapshots.Rule("r-ask", "ask", PolicyEvalSnapshots.Matcher(toolId: "read")),
            PolicyEvalSnapshots.Rule("r-allow", "allow", PolicyEvalSnapshots.Matcher(toolId: "read")));

        var (firstLease, firstFactory) = Bind(allowThenAsk);
        var first = new PolicySnapshotEvaluator().Evaluate(
            firstLease.Snapshot,
            firstFactory.Create("read", "1.0.0", new JsonObject { ["path"] = "a.txt" }),
            PolicyRequestInvariants.Valid,
            Now);
        Assert.Equal("ask", first.Decision);
        Assert.Equal("r-ask", first.MatchedRuleId);

        var (secondLease, secondFactory) = Bind(askThenAllow);
        var second = new PolicySnapshotEvaluator().Evaluate(
            secondLease.Snapshot,
            secondFactory.Create("read", "1.0.0", new JsonObject { ["path"] = "a.txt" }),
            PolicyRequestInvariants.Valid,
            Now);
        Assert.Equal("ask", second.Decision);
        Assert.Equal("r-ask", second.MatchedRuleId);
    }

    [Fact]
    public void Expired_rules_are_skipped_and_fallback_applies()
    {
        var expired = PolicyEvalSnapshots.SnapshotWith(
            PolicyEvalSnapshots.Rule(
                "r-expired",
                "deny",
                PolicyEvalSnapshots.Matcher(toolId: "read"),
                expiresAt: "2026-08-24T00:00:00.0000000+00:00"));

        var (lease, factory) = Bind(expired);
        var evaluation = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot,
            factory.Create("read", "1.0.0", new JsonObject { ["path"] = "a.txt" }),
            PolicyRequestInvariants.Valid,
            Now);

        Assert.Equal("allow", evaluation.Decision);
        Assert.Equal("standard_workspace_allow", evaluation.ReasonCode);
        Assert.Null(evaluation.MatchedRuleId);
    }

    [Fact]
    public void Standard_fallback_allows_ordinary_workspace_operations()
    {
        var cases = new (string PiId, JsonObject Args)[]
        {
            ("list", new JsonObject { ["path"] = "." }),
            ("glob", new JsonObject { ["pattern"] = "*.txt", ["path"] = "." }),
            ("grep", new JsonObject { ["query"] = "x", ["path"] = "." }),
            ("read", new JsonObject { ["path"] = "src/read.txt" }),
            ("write_file", new JsonObject { ["path"] = "src/write.txt", ["content"] = "x" }),
            ("edit_file", new JsonObject { ["path"] = "src/edit.txt", ["edits"] = new JsonArray(new JsonObject { ["old_string"] = "a", ["new_string"] = "b" }) }),
        };
        foreach (var (piId, args) in cases)
        {
            var (lease, factory) = Bind(PolicyEvalSnapshots.Empty());
            var evaluation = new PolicySnapshotEvaluator().Evaluate(
                lease.Snapshot,
                factory.Create(piId, "1.0.0", args),
                PolicyRequestInvariants.Valid,
                Now);
            Assert.Equal("allow", evaluation.Decision);
            Assert.Equal("standard_workspace_allow", evaluation.ReasonCode);
        }
    }

    [Fact]
    public void Standard_external_read_only_operation_allows_without_a_session_directory_grant()
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty());
        var evaluation = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot,
            factory.Create("read", "1.0.0", new JsonObject { ["path"] = @"C:\Windows\outside.txt" }),
            PolicyRequestInvariants.Valid,
            Now);

        Assert.Equal("allow", evaluation.Decision);
        Assert.Equal("external_read_allow", evaluation.ReasonCode);
    }

    [Fact]
    public void External_write_operation_asks_without_a_session_directory_grant()
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty());
        var evaluation = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot,
            factory.Create("write_file", "1.0.0", new JsonObject
            {
                ["path"] = @"C:\Windows\outside.txt", ["content"] = "x",
            }),
            PolicyRequestInvariants.Valid,
            Now);

        Assert.Equal("ask", evaluation.Decision);
        Assert.Equal("external_directory_required", evaluation.ReasonCode);
    }

    [Theory]
    [InlineData("plan", false, false, "ask", "rule_asks")]
    [InlineData("plan", false, true, "ask", "rule_asks")]
    [InlineData("plan", true, false, "deny", "plan_preset_read_only")]
    [InlineData("plan", true, true, "deny", "plan_preset_read_only")]
    [InlineData("standard", false, false, "ask", "rule_asks")]
    [InlineData("standard", false, true, "ask", "rule_asks")]
    [InlineData("standard", true, false, "ask", "rule_asks")]
    [InlineData("standard", true, true, "ask", "rule_asks")]
    [InlineData("full_access", false, false, "ask", "rule_asks")]
    [InlineData("full_access", false, true, "ask", "rule_asks")]
    [InlineData("full_access", true, false, "ask", "rule_asks")]
    [InlineData("full_access", true, true, "ask", "rule_asks")]
    public void Explicit_external_ask_precedes_directory_grants_and_preset_fallbacks(
        string preset,
        bool write,
        bool hasDirectoryGrant,
        string expectedDecision,
        string expectedReason)
    {
        var external = Path.Combine(Path.GetTempPath(), "ru-policy-explicit-ask-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(external);
        try
        {
            var path = Path.Combine(external, "target.txt");
            var ruleId = "r-explicit-external-ask";
            var snapshot = new BrokerPolicySnapshotWire(
                1,
                preset,
                new BrokerPolicyWorkspaceIdentityWire(
                    PolicyEvalSnapshots.WorkspaceId,
                    PolicyEvalSnapshots.VolumeSerial,
                    PolicyEvalSnapshots.RootFileId,
                    PolicyEvalSnapshots.DisplayHash),
                [PolicyEvalSnapshots.Rule(
                    ruleId,
                    "ask",
                    PolicyEvalSnapshots.Matcher(pathPattern: Path.Combine(external, "**")))],
                PolicyEvalSnapshots.CreatedAt);
            var (lease, factory) = Bind(snapshot);
            var grants = new SessionDirectoryGrantRegistry();
            if (hasDirectoryGrant)
            {
                grants.Add(
                    PolicyEvalSnapshots.SessionId,
                    CanonicalDirectoryIdentity.CreateExisting(external));
            }

            var arguments = write
                ? new JsonObject { ["path"] = path, ["content"] = "synthetic" }
                : new JsonObject { ["path"] = path };
            var context = factory.Create(write ? "write_file" : "read", "1.0.0", arguments);
            var evaluation = new PolicySnapshotEvaluator(grants).Evaluate(
                lease.Snapshot,
                context,
                PolicyRequestInvariants.Valid,
                Now);

            Assert.Equal(expectedDecision, evaluation.Decision);
            Assert.Equal(expectedReason, evaluation.ReasonCode);
            Assert.Equal(ruleId, evaluation.MatchedRuleId);
        }
        finally
        {
            Directory.Delete(external, recursive: true);
        }
    }

    [Fact]
    public void Explicit_deny_rule_denies_an_external_file_under_full_access()
    {
        // A user-authored deny over a path outside the workspace must be honoured.
        // full_access allows external structured files by default, so evaluating
        // the profile before the ordered rules turned this deny into an allow.
        var (lease, factory) = Bind(PolicyEvalSnapshots.FullAccessWith(
            PolicyEvalSnapshots.Rule(
                "r-deny-client-secrets",
                "deny",
                PolicyEvalSnapshots.Matcher(toolId: "read", pathPattern: @"C:\ClientSecrets\**"))));
        var evaluation = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot,
            factory.Create("read", "1.0.0", new JsonObject { ["path"] = @"C:\ClientSecrets\layout.docx" }),
            PolicyRequestInvariants.Valid,
            Now);

        Assert.Equal("deny", evaluation.Decision);
        Assert.Equal("rule_denied", evaluation.ReasonCode);
        Assert.Equal("r-deny-client-secrets", evaluation.MatchedRuleId);
    }

    [Fact]
    public void Explicit_deny_rule_downgrades_the_external_file_ask_under_standard()
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.SnapshotWith(
            PolicyEvalSnapshots.Rule(
                "r-deny-client-secrets",
                "deny",
                PolicyEvalSnapshots.Matcher(toolId: "read", pathPattern: @"C:\ClientSecrets\**"))));
        var evaluation = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot,
            factory.Create("read", "1.0.0", new JsonObject { ["path"] = @"C:\ClientSecrets\layout.docx" }),
            PolicyRequestInvariants.Valid,
            Now);

        Assert.Equal("deny", evaluation.Decision);
        Assert.Equal("rule_denied", evaluation.ReasonCode);
    }

    [Fact]
    public void Allow_rule_grants_the_external_path_it_matches()
    {
        // A durable project rule (saved by allow_always on an external-directory
        // ask) or a user-authored allow is the folder grant: an allow rule that
        // matches the external path permits it. Deny rules still win (the tests
        // around this one), and the profile ask only applies when nothing
        // matched.
        var (lease, factory) = Bind(PolicyEvalSnapshots.SnapshotWith(
            PolicyEvalSnapshots.Rule(
                "r-allow-reads",
                "allow",
                PolicyEvalSnapshots.Matcher(toolId: "read", pathPattern: @"C:\ClientSecrets\**"))));
        var evaluation = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot,
            factory.Create("read", "1.0.0", new JsonObject { ["path"] = @"C:\ClientSecrets\layout.docx" }),
            PolicyRequestInvariants.Valid,
            Now);

        Assert.Equal("allow", evaluation.Decision);
        Assert.Equal("external_directory_rule_allow", evaluation.ReasonCode);
        Assert.Equal("r-allow-reads", evaluation.MatchedRuleId);
    }

    [Fact]
    public void Allow_rule_for_another_path_does_not_grant_the_external_path()
    {
        // The grant is bounded by the rule's own path pattern: an allow saved
        // for one folder never reaches a different one.
        var (lease, factory) = Bind(PolicyEvalSnapshots.SnapshotWith(
            PolicyEvalSnapshots.Rule(
                "r-allow-other",
                "allow",
                PolicyEvalSnapshots.Matcher(toolId: "write_file", pathPattern: @"C:\OtherFolder\**"))));
        var evaluation = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot,
            factory.Create("write_file", "1.0.0", new JsonObject
            {
                ["path"] = @"C:\ClientSecrets\layout.docx", ["content"] = "x",
            }),
            PolicyRequestInvariants.Valid,
            Now);

        Assert.Equal("ask", evaluation.Decision);
        Assert.Equal("external_directory_required", evaluation.ReasonCode);
    }

    [Fact]
    public void Folder_allow_rule_without_a_tool_binding_grants_any_structured_tool()
    {
        // allow_always on an external-directory ask saves the folder as a
        // path-only pattern (the same coverage the session folder grant has),
        // so a later write inside the approved folder is allowed too.
        var (lease, factory) = Bind(PolicyEvalSnapshots.SnapshotWith(
            PolicyEvalSnapshots.Rule(
                "r-allow-folder",
                "allow",
                PolicyEvalSnapshots.Matcher(pathPattern: @"C:\SharedWork\**"))));
        var evaluation = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot,
            factory.Create(
                "write_file",
                "1.0.0",
                new JsonObject
                {
                    ["path"] = @"C:\SharedWork\notes.txt",
                    ["content"] = "x",
                }),
            PolicyRequestInvariants.Valid,
            Now);

        Assert.Equal("allow", evaluation.Decision);
        Assert.Equal("external_directory_rule_allow", evaluation.ReasonCode);
    }

    [Fact]
    public void Explicit_deny_rule_denies_an_external_file_despite_a_later_allow()
    {
        // Deny beats allow regardless of snapshot order, including outside
        // the workspace: a remembered allow can never override an explicit
        // deny.
        var (lease, factory) = Bind(PolicyEvalSnapshots.SnapshotWith(
            PolicyEvalSnapshots.Rule(
                "r-deny-client-secrets",
                "deny",
                PolicyEvalSnapshots.Matcher(toolId: "read", pathPattern: @"C:\ClientSecrets\**")),
            PolicyEvalSnapshots.Rule(
                "r-allow-client-secrets",
                "allow",
                PolicyEvalSnapshots.Matcher(toolId: "read", pathPattern: @"C:\ClientSecrets\**"))));
        var evaluation = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot,
            factory.Create("read", "1.0.0", new JsonObject { ["path"] = @"C:\ClientSecrets\layout.docx" }),
            PolicyRequestInvariants.Valid,
            Now);

        Assert.Equal("deny", evaluation.Decision);
        Assert.Equal("rule_denied", evaluation.ReasonCode);
    }

    [Theory]
    [InlineData("read", "read", @"C:\Users\Someone\.ssh\id_ed25519", "allow", "external_read_allow")]
    [InlineData(null, "write_file", @"C:\Windows\Temp\dropped.txt", "ask", "external_directory_required")]
    public void Allow_rule_without_a_path_pattern_does_not_grant_an_external_path(
        string? ruleToolId,
        string requestToolId,
        string externalPath,
        string expectedDecision,
        string expectedReason)
    {
        // An allow with no path pattern is a workspace rule. Honoring it outside
        // the workspace would turn {tool_id:"read"} (or an empty matcher) into
        // standing access to every file on the machine, so the external target
        // still takes the profile's external-directory decision.
        var (lease, factory) = Bind(PolicyEvalSnapshots.SnapshotWith(
            PolicyEvalSnapshots.Rule(
                "r-allow-pathless",
                "allow",
                PolicyEvalSnapshots.Matcher(toolId: ruleToolId))));
        var arguments = new JsonObject { ["path"] = externalPath };
        if (requestToolId == "write_file")
        {
            arguments["content"] = "x";
        }

        var evaluation = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot,
            factory.Create(requestToolId, "1.0.0", arguments),
            PolicyRequestInvariants.Valid,
            Now);

        // A pathless allow never becomes a folder grant; read-only external
        // access falls through to standard's own ExternalStructuredRead allow,
        // while an external write still takes the external-directory ask.
        Assert.Equal(expectedDecision, evaluation.Decision);
        Assert.Equal(expectedReason, evaluation.ReasonCode);
        Assert.Null(evaluation.MatchedRuleId);
    }

    [Fact]
    public void External_grant_names_the_path_bounded_rule_when_a_pathless_allow_also_matches()
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.SnapshotWith(
            PolicyEvalSnapshots.Rule(
                "r-allow-pathless",
                "allow",
                PolicyEvalSnapshots.Matcher(toolId: "read")),
            PolicyEvalSnapshots.Rule(
                "r-allow-folder",
                "allow",
                PolicyEvalSnapshots.Matcher(pathPattern: @"C:\SharedWork\**"))));
        var evaluation = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot,
            factory.Create("read", "1.0.0", new JsonObject { ["path"] = @"C:\SharedWork\notes.txt" }),
            PolicyRequestInvariants.Valid,
            Now);

        Assert.Equal("allow", evaluation.Decision);
        Assert.Equal("external_directory_rule_allow", evaluation.ReasonCode);
        Assert.Equal("r-allow-folder", evaluation.MatchedRuleId);
    }

    [Fact]
    public void Malformed_calls_carry_a_repair_hint()
    {
        var (_, factory) = Bind(PolicyEvalSnapshots.Empty());

        var missingExecutable = Assert.Throws<PolicyContextException>(
            () => factory.Create("run_process", "1.0.0", new JsonObject { ["working_directory"] = "." }));
        Assert.Equal("malformed_call", missingExecutable.Code);
        Assert.Contains("executable", missingExecutable.Hint);

        Assert.Null(new PolicyContextException("invalid_path").Hint);
    }

    [Fact]
    public void Protected_path_denies_but_file_mutations_and_network_metadata_are_automatic()
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty());
        var protectedPath = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot,
            factory.Create("read", "1.0.0", new JsonObject { ["path"] = "runtime_descriptor.json" }),
            PolicyRequestInvariants.Valid,
            Now);
        var envFile = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot,
            factory.Create("read", "1.0.0", new JsonObject { ["path"] = ".env.local" }),
            PolicyRequestInvariants.Valid,
            Now);
        var delete = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot,
            factory.Create("file_delete", "1.0.0", new JsonObject { ["path"] = "src/old.txt" }),
            PolicyRequestInvariants.Valid,
            Now);
        var restore = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot,
            factory.Create("file_restore", "1.0.0", new JsonObject { ["recovery_id"] = "recovery-1" }),
            PolicyRequestInvariants.Valid,
            Now);
        var networked = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot,
            factory.Create("write_file", "1.0.0", new JsonObject { ["path"] = "out.txt", ["content"] = "x", ["network"] = true }),
            PolicyRequestInvariants.Valid,
            Now);

        Assert.Equal("deny", protectedPath.Decision);
        Assert.Equal("protected_path", protectedPath.ReasonCode);
        // .env files follow the preset profile now: the workspace read is a
        // normal auto-allowed read instead of a hard deny.
        Assert.Equal("allow", envFile.Decision);
        Assert.Equal("allow", delete.Decision);
        Assert.Equal("allow", restore.Decision);
        Assert.Equal("allow", networked.Decision);
    }

    [Theory]
    [InlineData("plan", "list", "deny", "plan_preset_read_only")]
    [InlineData("plan", "screenshot", "deny", "plan_preset_read_only")]
    [InlineData("plan", "request_access", "deny", "plan_preset_read_only")]
    [InlineData("standard", "request_access", "ask", "computer_access_requires_approval")]
    [InlineData("standard", "screenshot", "allow", "computer_action_grant_checked")]
    [InlineData("standard", "click", "allow", "computer_action_grant_checked")]
    [InlineData("plan", "focus", "deny", "plan_preset_read_only")]
    [InlineData("standard", "focus", "allow", "computer_action_grant_checked")]
    [InlineData("full_access", "request_access", "allow", "full_access_allow")]
    [InlineData("plan", "inspect", "deny", "plan_preset_read_only")]
    [InlineData("standard", "inspect", "allow", "computer_action_grant_checked")]
    [InlineData("plan", "wait", "deny", "plan_preset_read_only")]
    [InlineData("standard", "wait", "allow", "computer_action_grant_checked")]
    public void Computer_actions_follow_the_preset(string preset, string action, string decision, string reason)
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty(preset));
        var arguments = new JsonObject { ["action"] = action };
        if (action == "request_access") arguments["apps"] = new JsonArray("notepad.exe");
        if (action == "click") { arguments["x"] = 1; arguments["y"] = 1; arguments["mode"] = "foreground"; }
        if (action is "focus" or "inspect") arguments["app"] = "notepad.exe";

        var evaluation = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot, factory.Create("computer", "1.0.0", arguments), PolicyRequestInvariants.Valid, Now);

        Assert.Equal(decision, evaluation.Decision);
        Assert.Equal(reason, evaluation.ReasonCode);
    }

    [Theory]
    [InlineData("plan", "open", "deny", "plan_preset_read_only")]
    [InlineData("plan", "snapshot", "deny", "plan_preset_read_only")]
    [InlineData("standard", "open", "allow", "browser_action_session_granted")]
    [InlineData("standard", "navigate", "allow", "browser_action_session_granted")]
    [InlineData("standard", "snapshot", "allow", "browser_action_session_granted")]
    [InlineData("standard", "click", "allow", "browser_action_session_granted")]
    [InlineData("standard", "eval", "allow", "browser_action_session_granted")]
    [InlineData("standard", "close", "allow", "browser_action_session_granted")]
    [InlineData("standard", "batch", "allow", "browser_action_session_granted")]
    [InlineData("plan", "batch", "deny", "plan_preset_read_only")]
    [InlineData("full_access", "batch", "allow", "full_access_allow")]
    [InlineData("full_access", "open", "allow", "full_access_allow")]
    [InlineData("full_access", "click", "allow", "full_access_allow")]
    public void Browser_actions_follow_the_preset(string preset, string action, string decision, string reason)
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty(preset));
        var arguments = new JsonObject { ["action"] = action };
        if (action is "open" or "navigate") arguments["url"] = "https://example.com";

        var evaluation = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot, factory.Create("browser", "1.0.0", arguments), PolicyRequestInvariants.Valid, Now);

        Assert.Equal(decision, evaluation.Decision);
        Assert.Equal(reason, evaluation.ReasonCode);
    }

    [Theory]
    [InlineData("plan", "clipboard_read", "deny", "plan_preset_read_only")]
    [InlineData("standard", "clipboard_read", "ask", "computer_clipboard_read_requires_approval")]
    [InlineData("full_access", "clipboard_read", "allow", "full_access_allow")]
    [InlineData("standard", "clipboard_write", "allow", "computer_action_grant_checked")]
    [InlineData("standard", "zoom", "allow", "computer_action_grant_checked")]
    [InlineData("standard", "batch", "allow", "computer_action_grant_checked")]
    [InlineData("plan", "batch", "deny", "plan_preset_read_only")]
    [InlineData("plan", "set_value", "deny", "plan_preset_read_only")]
    [InlineData("standard", "set_value", "allow", "computer_action_grant_checked")]
    [InlineData("full_access", "set_value", "allow", "full_access_allow")]
    [InlineData("plan", "perform", "deny", "plan_preset_read_only")]
    [InlineData("standard", "perform", "allow", "computer_action_grant_checked")]
    [InlineData("plan", "background_click", "deny", "plan_preset_read_only")]
    [InlineData("standard", "background_click", "allow", "computer_action_grant_checked")]
    public void New_computer_actions_follow_the_preset(string preset, string action, string decision, string reason)
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty(preset));
        var arguments = new JsonObject { ["action"] = action };
        if (action == "set_value") { arguments["app"] = "notepad.exe"; arguments["x"] = 1; arguments["y"] = 1; arguments["text"] = "hi"; }
        if (action == "perform") { arguments["app"] = "notepad.exe"; arguments["element"] = "e1"; arguments["operation"] = "toggle"; }
        if (action == "background_click")
        {
            arguments["action"] = "click";
            arguments["mode"] = "background";
            arguments["app"] = "notepad.exe";
            arguments["x"] = 1;
            arguments["y"] = 1;
        }
        if (action == "clipboard_write") arguments["text"] = "hello";
        if (action == "zoom") { arguments["x"] = 0; arguments["y"] = 0; arguments["w"] = 50; arguments["h"] = 50; }
        if (action == "batch") arguments["steps"] = new JsonArray(new JsonObject { ["action"] = "type", ["text"] = "a", ["app"] = "notepad.exe" });

        var context = factory.Create("computer", "1.0.0", arguments);
        var evaluation = new PolicySnapshotEvaluator().Evaluate(lease.Snapshot, context, PolicyRequestInvariants.Valid, Now);
        Assert.Equal(decision, evaluation.Decision);
        Assert.Equal(reason, evaluation.ReasonCode);
        // A clipboard read may be remembered by a rule that names it (amendment 2026-12-02).
        Assert.Equal(action == "clipboard_read", ApprovalRememberPolicy.IsRememberableTool(context));
    }

    [Fact]
    public void An_always_allowed_clipboard_read_saves_a_rule_that_names_only_clipboard_read()
    {
        var context = Bind(PolicyEvalSnapshots.Empty("standard")).Factory.Create("computer", "1.0.0", new JsonObject { ["action"] = "clipboard_read" });
        var plan = ApprovalRememberPolicy.Build(context, "computer", "1.0.0", "computer_clipboard_read_requires_approval", externalDirectoryRequested: false);
        Assert.True(plan.IsRememberable);
        Assert.Equal("computer:clipboard_read", plan.DurableMatcher!.ResolvedExecutable);

        var rule = PolicyEvalSnapshots.Rule("r-clip", "allow", PolicyEvalSnapshots.Matcher(toolId: "computer", resolvedExecutable: "computer:clipboard_read"));
        var (lease, factory) = Bind(PolicyEvalSnapshots.SnapshotWith(rule));
        var read = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot, factory.Create("computer", "1.0.0", new JsonObject { ["action"] = "clipboard_read" }), PolicyRequestInvariants.Valid, Now);
        Assert.Equal("allow", read.Decision);
    }

    [Fact]
    public void A_computer_batch_naming_a_protected_app_is_denied_in_every_preset()
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.SnapshotWith(PolicyEvalSnapshots.AllowAllRule()) with { Preset = "full_access" });
        var context = factory.Create("computer", "1.0.0", new JsonObject
        {
            ["action"] = "batch",
            ["steps"] = new JsonArray(
                new JsonObject { ["action"] = "click", ["mode"] = "foreground", ["x"] = 1, ["y"] = 1 },
                new JsonObject { ["action"] = "key", ["keys"] = "enter", ["app"] = "WindowsTerminal.exe" }),
        });
        Assert.Equal(new[] { "windowsterminal.exe" }, context.Argv);
        var evaluation = new PolicySnapshotEvaluator().Evaluate(lease.Snapshot, context, PolicyRequestInvariants.Valid, Now);
        Assert.Equal("computer_app_protected", evaluation.ReasonCode);

        Assert.Throws<PolicyContextException>(() => factory.Create("computer", "1.0.0", new JsonObject
        {
            ["action"] = "batch",
            ["steps"] = new JsonArray(new JsonObject { ["action"] = "request_access", ["apps"] = new JsonArray("notepad.exe") }),
        }));
        Assert.Throws<PolicyContextException>(() => factory.Create("computer", "1.0.0", new JsonObject { ["action"] = "batch" }));
        Assert.Throws<PolicyContextException>(() => factory.Create("computer", "1.0.0", new JsonObject { ["action"] = "click", ["launch"] = true }));
    }

    [Fact]
    public void A_batch_screenshot_must_be_last_and_its_app_is_bound()
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.SnapshotWith(PolicyEvalSnapshots.AllowAllRule()) with { Preset = "full_access" });
        var context = factory.Create("computer", "1.0.0", new JsonObject
        {
            ["action"] = "batch",
            ["steps"] = new JsonArray(
                new JsonObject { ["action"] = "click", ["mode"] = "foreground", ["x"] = 1, ["y"] = 1 },
                new JsonObject { ["action"] = "screenshot", ["mode"] = "background", ["app"] = "RuApp" }),
        });
        Assert.Equal(new[] { "ruapp.exe" }, context.Argv);
        Assert.Equal("computer_app_protected",
            new PolicySnapshotEvaluator().Evaluate(lease.Snapshot, context, PolicyRequestInvariants.Valid, Now).ReasonCode);

        Assert.Throws<PolicyContextException>(() => factory.Create("computer", "1.0.0", new JsonObject
        {
            ["action"] = "batch",
            ["steps"] = new JsonArray(
                new JsonObject { ["action"] = "screenshot" },
                new JsonObject { ["action"] = "click", ["mode"] = "foreground", ["x"] = 1, ["y"] = 1 }),
        }));
    }

    [Fact]
    public void Background_mode_binds_the_named_app_so_protected_apps_are_denied()
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.SnapshotWith(PolicyEvalSnapshots.AllowAllRule()) with { Preset = "full_access" });
        PolicyEvaluation Evaluate(JsonObject arguments) => new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot, factory.Create("computer", "1.0.0", arguments), PolicyRequestInvariants.Valid, Now);

        var click = factory.Create("computer", "1.0.0", new JsonObject
        {
            ["action"] = "click", ["mode"] = "background", ["app"] = "Notepad", ["x"] = 1, ["y"] = 1,
        });
        Assert.Equal(new[] { "notepad.exe" }, click.Argv);
        // An omitted mode is background (ADR 0067 decision 5), and a foreground pointer action may name its app's frame.
        Assert.Equal(new[] { "notepad.exe" }, factory.Create("computer", "1.0.0", new JsonObject
        {
            ["action"] = "click", ["app"] = "notepad.exe", ["x"] = 1, ["y"] = 1,
        }).Argv);
        Assert.Equal("computer_app_protected", Evaluate(new JsonObject
        {
            ["action"] = "click", ["mode"] = "foreground", ["app"] = "RuApp", ["x"] = 1, ["y"] = 1,
        }).ReasonCode);
        Assert.Equal("computer_app_protected", Evaluate(new JsonObject
        {
            ["action"] = "perform", ["app"] = "RuApp", ["element"] = "e1", ["operation"] = "invoke",
        }).ReasonCode);
        Assert.Equal("computer_app_protected", Evaluate(new JsonObject { ["action"] = "wait", ["app"] = "RuApp" }).ReasonCode);
        Assert.Equal(new[] { "notepad.exe" }, factory.Create("computer", "1.0.0", new JsonObject
        {
            ["action"] = "set_value", ["app"] = "notepad.exe", ["x"] = 1, ["y"] = 1, ["text"] = "hi",
        }).Argv);
        Assert.Equal("computer_app_protected", Evaluate(new JsonObject
        {
            ["action"] = "screenshot", ["mode"] = "background", ["app"] = "WindowsTerminal.exe",
        }).ReasonCode);
        Assert.Equal("computer_app_protected", Evaluate(new JsonObject
        {
            ["action"] = "batch",
            ["steps"] = new JsonArray(new JsonObject { ["action"] = "click", ["mode"] = "background", ["app"] = "RuApp", ["x"] = 1, ["y"] = 1 }),
        }).ReasonCode);

        foreach (var malformed in new[]
        {
            new JsonObject { ["action"] = "click", ["mode"] = "background", ["x"] = 1, ["y"] = 1 },
            new JsonObject { ["action"] = "move", ["mode"] = "background", ["app"] = "notepad.exe", ["x"] = 1, ["y"] = 1 },
            new JsonObject { ["action"] = "set_value", ["mode"] = "foreground", ["app"] = "notepad.exe", ["text"] = "hi" },
            new JsonObject { ["action"] = "set_value", ["text"] = "hi" },
            new JsonObject { ["action"] = "click", ["mode"] = "sideways", ["app"] = "notepad.exe" },
            new JsonObject { ["action"] = "click", ["x"] = 1, ["y"] = 1 },
            new JsonObject { ["action"] = "zoom", ["app"] = "notepad.exe", ["x"] = 0, ["y"] = 0, ["w"] = 10, ["h"] = 10 },
            new JsonObject { ["action"] = "batch", ["mode"] = "background", ["steps"] = new JsonArray(new JsonObject { ["action"] = "wait" }) },
        })
        {
            Assert.Throws<PolicyContextException>(() => factory.Create("computer", "1.0.0", malformed));
        }
    }

    [Fact]
    public void Launching_is_its_own_approval_identity_and_never_starts_a_shell()
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.SnapshotWith(PolicyEvalSnapshots.AllowAllRule()) with { Preset = "full_access" });
        var shell = factory.Create("computer", "1.0.0", new JsonObject
        {
            ["action"] = "request_access",
            ["apps"] = new JsonArray("notepad.exe", "python.exe"),
            ["launch"] = true,
        });
        Assert.Equal("computer_launch_refused",
            new PolicySnapshotEvaluator().Evaluate(lease.Snapshot, shell, PolicyRequestInvariants.Valid, Now).ReasonCode);

        // A grant remembered without launch never covers a request that starts the app.
        var rule = PolicyEvalSnapshots.Rule("r-notepad", "allow", PolicyEvalSnapshots.Matcher(
            toolId: "computer", resolvedExecutable: "computer:request_access", argvPattern: ["notepad.exe"]));
        var (ruleLease, ruleFactory) = Bind(PolicyEvalSnapshots.SnapshotWith(rule));
        PolicyEvaluation Request(bool launch) => new PolicySnapshotEvaluator().Evaluate(ruleLease.Snapshot,
            ruleFactory.Create("computer", "1.0.0", new JsonObject
            {
                ["action"] = "request_access",
                ["apps"] = new JsonArray("notepad.exe"),
                ["launch"] = launch,
            }),
            PolicyRequestInvariants.Valid,
            Now);
        Assert.Equal("allow", Request(launch: false).Decision);
        Assert.Equal("ask", Request(launch: true).Decision);
    }

    [Theory]
    [InlineData("plan", "deny", "plan_preset_read_only")]
    [InlineData("standard", "ask", "browser_upload_requires_approval")]
    [InlineData("full_access", "allow", "full_access_allow")]
    public void Browser_upload_asks_on_every_call_bound_to_its_workspace_files(string preset, string decision, string reason)
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty(preset));
        var context = factory.Create("browser", "1.0.0", new JsonObject
        {
            ["action"] = "upload",
            ["ref"] = "e3",
            ["paths"] = new JsonArray("docs/a.txt", "docs/../docs/a.txt", "b.png"),
        });

        Assert.Equal(2, context.Argv.Count);
        Assert.All(context.Argv, path => Assert.StartsWith(LeaseRoot.TrimEnd('\\'), path, StringComparison.OrdinalIgnoreCase));
        var evaluation = new PolicySnapshotEvaluator().Evaluate(lease.Snapshot, context, PolicyRequestInvariants.Valid, Now);
        Assert.Equal(decision, evaluation.Decision);
        Assert.Equal(reason, evaluation.ReasonCode);
        Assert.False(ApprovalRememberPolicy.IsRememberableTool(context));

        var other = factory.Create("browser", "1.0.0", new JsonObject
        {
            ["action"] = "upload",
            ["ref"] = "e3",
            ["paths"] = new JsonArray("docs/c.txt"),
        });
        Assert.NotEqual(context.IntentHash, other.IntentHash);
    }

    [Fact]
    public void Browser_upload_refuses_paths_outside_the_workspace_and_protected_files()
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty("standard"));
        var outside = Assert.Throws<PolicyContextException>(() => factory.Create("browser", "1.0.0", new JsonObject
        {
            ["action"] = "upload",
            ["ref"] = "e3",
            ["paths"] = new JsonArray(Path.Combine(Path.GetTempPath(), "secret.txt")),
        }));
        Assert.Equal("invalid_arguments", outside.Code);
        Assert.Throws<PolicyContextException>(() => factory.Create("browser", "1.0.0", new JsonObject { ["action"] = "upload", ["ref"] = "e3" }));
        Assert.Throws<PolicyContextException>(() => factory.Create("browser", "1.0.0", new JsonObject { ["action"] = "click", ["paths"] = new JsonArray("a.txt") }));

        var protectedUpload = factory.Create("browser", "1.0.0", new JsonObject
        {
            ["action"] = "upload",
            ["ref"] = "e3",
            ["paths"] = new JsonArray("a.txt", "runtime_descriptor.json"),
        });
        var evaluation = new PolicySnapshotEvaluator().Evaluate(lease.Snapshot, protectedUpload, PolicyRequestInvariants.Valid, Now);
        Assert.Equal("deny", evaluation.Decision);
        Assert.Equal("protected_path", evaluation.ReasonCode);
    }

    [Fact]
    public void A_remembered_browser_open_allows_open_only()
    {
        var context = Bind(PolicyEvalSnapshots.Empty("standard")).Factory.Create("browser", "1.0.0", new JsonObject { ["action"] = "open" });
        var plan = ApprovalRememberPolicy.Build(context, "browser", "1.0.0", "browser_action_session_granted", externalDirectoryRequested: false);
        Assert.True(plan.IsRememberable);
        Assert.Equal("browser:open", plan.DurableMatcher!.ResolvedExecutable);

        var rule = PolicyEvalSnapshots.Rule("r-open", "allow", PolicyEvalSnapshots.Matcher(toolId: "browser", resolvedExecutable: "browser:open"));
        var (lease, factory) = Bind(PolicyEvalSnapshots.SnapshotWith(rule));
        var open = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot, factory.Create("browser", "1.0.0", new JsonObject { ["action"] = "open" }), PolicyRequestInvariants.Valid, Now);
        Assert.Equal("allow", open.Decision);
        var upload = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot,
            factory.Create("browser", "1.0.0", new JsonObject { ["action"] = "upload", ["ref"] = "e1", ["paths"] = new JsonArray("a.txt") }),
            PolicyRequestInvariants.Valid,
            Now);
        Assert.Equal("ask", upload.Decision);

        // A broad allow keeps covering open as before, but never an upload or a clipboard read.
        var (allLease, allFactory) = Bind(PolicyEvalSnapshots.SnapshotWith(PolicyEvalSnapshots.AllowAllRule()));
        PolicyEvaluation Broad(string tool, JsonObject arguments) => new PolicySnapshotEvaluator().Evaluate(
            allLease.Snapshot, allFactory.Create(tool, "1.0.0", arguments), PolicyRequestInvariants.Valid, Now);
        Assert.Equal("allow", Broad("browser", new JsonObject { ["action"] = "open" }).Decision);
        Assert.Equal("ask", Broad("browser", new JsonObject { ["action"] = "upload", ["ref"] = "e1", ["paths"] = new JsonArray("a.txt") }).Decision);
        Assert.Equal("ask", Broad("computer", new JsonObject { ["action"] = "clipboard_read" }).Decision);
    }

    [Fact]
    public void Computer_access_to_a_protected_app_is_denied_even_in_full_access_with_an_allow_rule()
    {
        var snapshot = PolicyEvalSnapshots.SnapshotWith(PolicyEvalSnapshots.AllowAllRule()) with { Preset = "full_access" };
        var (lease, factory) = Bind(snapshot);
        var context = factory.Create("computer", "1.0.0", new JsonObject
        {
            ["action"] = "request_access",
            ["apps"] = new JsonArray("Notepad", "ruapp.exe"),
        });

        Assert.Equal(new[] { "notepad.exe", "ruapp.exe" }, context.Argv);
        var evaluation = new PolicySnapshotEvaluator().Evaluate(lease.Snapshot, context, PolicyRequestInvariants.Valid, Now);
        Assert.Equal("deny", evaluation.Decision);
        Assert.Equal("computer_app_protected", evaluation.ReasonCode);
    }

    [Fact]
    public void A_remembered_computer_grant_never_covers_a_request_for_more_apps()
    {
        var rule = PolicyEvalSnapshots.Rule("r-notepad", "allow", PolicyEvalSnapshots.Matcher(
            toolId: "computer", resolvedExecutable: "computer:request_access", argvPattern: ["notepad.exe"]));
        var (lease, factory) = Bind(PolicyEvalSnapshots.SnapshotWith(rule));
        PolicyEvaluation Request(params string[] apps) => new PolicySnapshotEvaluator().Evaluate(lease.Snapshot,
            factory.Create("computer", "1.0.0", new JsonObject
            {
                ["action"] = "request_access",
                ["apps"] = new JsonArray(apps.Select(app => (JsonNode?)app).ToArray()),
            }),
            PolicyRequestInvariants.Valid, Now);

        Assert.Equal("allow", Request("notepad.exe").Decision);
        Assert.Equal("ask", Request("notepad.exe", "chrome.exe").Decision);
    }

    [Fact]
    public void Focusing_a_protected_app_is_denied_by_policy_in_full_access()
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty("full_access"));
        var evaluation = new PolicySnapshotEvaluator().Evaluate(lease.Snapshot,
            factory.Create("computer", "1.0.0", new JsonObject { ["action"] = "focus", ["app"] = "RuApp" }),
            PolicyRequestInvariants.Valid, Now);
        Assert.Equal("deny", evaluation.Decision);
        Assert.Equal("computer_app_protected", evaluation.ReasonCode);
    }

    [Theory]
    [InlineData("inspect")]
    [InlineData("type")]
    [InlineData("key")]
    public void Naming_a_protected_app_with_inspect_or_keyboard_input_is_denied_by_policy(string action)
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty("full_access"));
        var arguments = new JsonObject { ["action"] = action, ["app"] = "RuApp" };
        if (action == "type") arguments["text"] = "hi";
        if (action == "key") arguments["keys"] = "enter";
        var evaluation = new PolicySnapshotEvaluator().Evaluate(lease.Snapshot,
            factory.Create("computer", "1.0.0", arguments), PolicyRequestInvariants.Valid, Now);
        Assert.Equal("deny", evaluation.Decision);
        Assert.Equal("computer_app_protected", evaluation.ReasonCode);
    }

    [Theory]
    [InlineData("{\"action\":\"inspect\"}")]
    // An omitted mode means background, which needs app (ADR 0067 decision 5); zoom never takes app.
    [InlineData("{\"action\":\"click\",\"x\":1,\"y\":1}")]
    // perform runs only in the background, on a named app (ADR 0068 decision 2).
    [InlineData("{\"action\":\"perform\",\"element\":\"e1\",\"operation\":\"toggle\"}")]
    [InlineData("{\"action\":\"perform\",\"mode\":\"foreground\",\"app\":\"notepad.exe\",\"element\":\"e1\",\"operation\":\"toggle\"}")]
    [InlineData("{\"action\":\"zoom\",\"x\":0,\"y\":0,\"w\":10,\"h\":10,\"app\":\"notepad.exe\"}")]
    [InlineData("{\"action\":\"type\",\"text\":\"a\",\"app\":\"bad/name?\"}")]
    [InlineData("{\"action\":\"focus\"}")]
    [InlineData("{\"action\":\"fly\"}")]
    [InlineData("{\"action\":\"request_access\"}")]
    [InlineData("{\"action\":\"request_access\",\"apps\":[\"bad/name?\"]}")]
    [InlineData("{\"action\":\"click\",\"apps\":[\"notepad.exe\"]}")]
    public void Malformed_computer_calls_are_rejected(string json)
    {
        var (_, factory) = Bind(PolicyEvalSnapshots.Empty());
        var error = Assert.Throws<PolicyContextException>(
            () => factory.Create("computer", "1.0.0", JsonNode.Parse(json)!.AsObject()));
        Assert.Equal("malformed_call", error.Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("allow")]
    [InlineData("ask")]
    public void Plan_denies_file_restore_even_when_a_rule_would_allow_or_ask(string? ruleDecision)
    {
        // Restoring a recovery copy writes the workspace, so Plan's read-only gate
        // applies ahead of any remembered allow or ask rule, like any other mutation.
        var snapshot = ruleDecision is null
            ? PolicyEvalSnapshots.Empty("plan")
            : PolicyEvalSnapshots.SnapshotWith(
                PolicyEvalSnapshots.Rule("r-restore", ruleDecision, PolicyEvalSnapshots.Matcher())) with { Preset = "plan" };
        var (lease, factory) = Bind(snapshot);

        var evaluation = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot,
            factory.Create("file_restore", "1.0.0", new JsonObject { ["recovery_id"] = "recovery-1" }),
            PolicyRequestInvariants.Valid,
            Now);

        Assert.Equal("deny", evaluation.Decision);
        Assert.Equal("plan_preset_read_only", evaluation.ReasonCode);
    }

    [Fact]
    public void Standard_terminal_classification_covers_recognized_and_unknown_forms()
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty());
        var evaluator = new PolicySnapshotEvaluator();

        var rg = evaluator.Evaluate(lease.Snapshot, Terminal(factory, "rg", "pattern", "."), PolicyRequestInvariants.Valid, Now);
        Assert.Equal("allow", rg.Decision);
        Assert.Equal("workspace_terminal_allow", rg.ReasonCode);

        var gitStatus = evaluator.Evaluate(lease.Snapshot, Terminal(factory, "git", "status"), PolicyRequestInvariants.Valid, Now);
        Assert.Equal("allow", gitStatus.Decision);

        var gitCommit = evaluator.Evaluate(lease.Snapshot, Terminal(factory, "git", "commit"), PolicyRequestInvariants.Valid, Now);
        Assert.Equal("allow", gitCommit.Decision);

        var dotnetTest = evaluator.Evaluate(lease.Snapshot, Terminal(factory, "dotnet", "test"), PolicyRequestInvariants.Valid, Now);
        Assert.Equal("allow", dotnetTest.Decision);

        var pytest = evaluator.Evaluate(lease.Snapshot, Terminal(factory, "python", "-m", "pytest"), PolicyRequestInvariants.Valid, Now);
        Assert.Equal("allow", pytest.Decision);

        var unknown = evaluator.Evaluate(lease.Snapshot, Terminal(factory, "frobnicate.exe"), PolicyRequestInvariants.Valid, Now);
        Assert.Equal("allow", unknown.Decision);
        Assert.Equal("workspace_terminal_allow", unknown.ReasonCode);
    }

    [Fact]
    public void Standard_terminal_fallback_is_independent_of_analyzer_classes()
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty());
        var evaluator = new PolicySnapshotEvaluator();

        var gitPush = evaluator.Evaluate(lease.Snapshot, Terminal(factory, "git", "push"), PolicyRequestInvariants.Valid, Now);
        Assert.Equal("allow", gitPush.Decision);
        Assert.Equal("workspace_terminal_allow", gitPush.ReasonCode);

        var dotnetRestore = evaluator.Evaluate(lease.Snapshot, Terminal(factory, "dotnet", "restore"), PolicyRequestInvariants.Valid, Now);
        Assert.Equal("allow", dotnetRestore.Decision);
        Assert.Equal("workspace_terminal_allow", dotnetRestore.ReasonCode);

        var ruffCheck = evaluator.Evaluate(lease.Snapshot, Terminal(factory, "ruff", "check", "."), PolicyRequestInvariants.Valid, Now);
        Assert.Equal("allow", ruffCheck.Decision);

        var pipInstall = evaluator.Evaluate(lease.Snapshot, Terminal(factory, "python", "-m", "pip", "install", "requests"), PolicyRequestInvariants.Valid, Now);
        Assert.Equal("allow", pipInstall.Decision);
        Assert.Equal("workspace_terminal_allow", pipInstall.ReasonCode);

        var rgReplace = evaluator.Evaluate(lease.Snapshot, Terminal(factory, "rg", "--replace", "x", "pattern"), PolicyRequestInvariants.Valid, Now);
        Assert.Equal("allow", rgReplace.Decision);
        Assert.Equal("workspace_terminal_allow", rgReplace.ReasonCode);

        var pythonScript = evaluator.Evaluate(lease.Snapshot, Terminal(factory, "python", "script.py"), PolicyRequestInvariants.Valid, Now);
        Assert.Equal("allow", pythonScript.Decision);
        Assert.Equal("workspace_terminal_allow", pythonScript.ReasonCode);
    }

    [Fact]
    public void Standard_workspace_submodule_forms_are_allowed()
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty());
        var evaluator = new PolicySnapshotEvaluator();

        var status = evaluator.Evaluate(
            lease.Snapshot,
            Terminal(factory, "git", "submodule", "status"),
            PolicyRequestInvariants.Valid,
            Now);
        Assert.Equal("allow", status.Decision);

        string[][] riskyForms =
        [
            ["submodule", "foreach", "git status"],
            ["submodule", "update", "--remote"],
            ["submodule", "update", "--fetch"],
            ["submodule", "sync"],
        ];
        foreach (var form in riskyForms)
        {
            var evaluation = evaluator.Evaluate(
                lease.Snapshot,
                Terminal(factory, "git", form.Cast<object>().ToArray()),
                PolicyRequestInvariants.Valid,
                Now);
            Assert.Equal("allow", evaluation.Decision);
            Assert.Equal("workspace_terminal_allow", evaluation.ReasonCode);
        }
    }

    [Theory]
    [InlineData("rm")]
    [InlineData("del")]
    [InlineData("erase")]
    public void Direct_delete_executables_have_a_dedicated_terminal_class(string executable)
    {
        var analysis = new CommandAnalyzerRegistry().Analyze(executable + ".exe", ["target.txt"]);

        Assert.Equal(TerminalOperationClass.DirectDelete, analysis.OperationClass);
        Assert.Equal("terminal_direct_delete", analysis.ReasonCode);
        Assert.Equal("2", analysis.AnalyzerVersion);
    }

    [Theory]
    [InlineData("allow")]
    [InlineData("ask")]
    public void Hard_timeout_deny_precedes_explicit_rules(string decision)
    {
        var snapshot = PolicyEvalSnapshots.SnapshotWith(
            PolicyEvalSnapshots.Rule("r-timeout", decision, PolicyEvalSnapshots.Matcher()));
        var (lease, factory) = Bind(snapshot);
        var context = Terminal(
            factory,
            "git",
            "status",
            TerminalLimits.HardMaxTimeoutMs + 1);

        var evaluation = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot,
            context,
            PolicyRequestInvariants.Valid,
            Now);

        AssertDeny(evaluation, "timeout_exceeds_hard_max");
    }

    [Fact]
    public void Hard_timeout_denies_every_preset_and_valid_timeouts_use_profile_policy()
    {
        var valid = PolicyRequestInvariants.Valid;

        var (standardLease, standardFactory) = Bind(PolicyEvalSnapshots.Empty());
        var standard = new PolicySnapshotEvaluator();

        var standardWindow = standard.Evaluate(
            standardLease.Snapshot, Terminal(standardFactory, "dotnet", "test", 120_000), valid, Now);
        Assert.Equal("allow", standardWindow.Decision);

        var extended = standard.Evaluate(
            standardLease.Snapshot, Terminal(standardFactory, "dotnet", "test", 1_200_000), valid, Now);
        // A 20-minute test run is a foreground call Standard may launch, so it runs without a
        // prompt, as the same command launched in the background already did; an unattended
        // long run no longer parks on it.
        Assert.Equal("allow", extended.Decision);
        Assert.Equal("workspace_terminal_allow", extended.ReasonCode);

        var atThreshold = standard.Evaluate(
            standardLease.Snapshot, Terminal(standardFactory, "dotnet", "test", TerminalLimits.StandardApprovalThresholdMs), valid, Now);
        Assert.Equal("allow", atThreshold.Decision);

        var overCap = standard.Evaluate(
            standardLease.Snapshot, Terminal(standardFactory, "dotnet", "test", 1_900_000), valid, Now);
        AssertDeny(overCap, "timeout_exceeds_hard_max");

        var shell = standard.Evaluate(standardLease.Snapshot, Shell(standardFactory, "Get-Date"), valid, Now);
        Assert.Equal("allow", shell.Decision);
        Assert.Equal("workspace_terminal_allow", shell.ReasonCode);

        var extendedShell = standard.Evaluate(
            standardLease.Snapshot, Shell(standardFactory, "Get-Date", 1_200_000), valid, Now);
        Assert.Equal("allow", extendedShell.Decision);
        Assert.Equal("workspace_terminal_allow", extendedShell.ReasonCode);

        var (fullLease, fullFactory) = Bind(PolicyEvalSnapshots.FullAccessEmpty());
        var full = new PolicySnapshotEvaluator();

        var fullStandardWindow = full.Evaluate(
            fullLease.Snapshot, Terminal(fullFactory, "dotnet", "test", 120_000), valid, Now);
        Assert.Equal("allow", fullStandardWindow.Decision);
        Assert.Equal("full_access_allow", fullStandardWindow.ReasonCode);

        var fullExtended = full.Evaluate(
            fullLease.Snapshot, Terminal(fullFactory, "dotnet", "test", 1_200_000), valid, Now);
        // full_access is the skip-all mode: the profile already auto-allows
        // arbitrary terminal, so the standard-window gate does not ask. The hard
        // maximum still bounds the run.
        Assert.Equal("allow", fullExtended.Decision);
        Assert.Equal("full_access_allow", fullExtended.ReasonCode);

        var fullOverCap = full.Evaluate(
            fullLease.Snapshot, Terminal(fullFactory, "dotnet", "test", 1_900_000), valid, Now);
        AssertDeny(fullOverCap, "timeout_exceeds_hard_max");

        var fullShell = full.Evaluate(fullLease.Snapshot, Shell(fullFactory, "Get-Date"), valid, Now);
        Assert.Equal("allow", fullShell.Decision);
        Assert.Equal("full_access_allow", fullShell.ReasonCode);
    }

    [Fact]
    public void Background_terminal_uses_its_lifetime_cap_instead_of_the_window_gate()
    {
        var valid = PolicyRequestInvariants.Valid;
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty());
        var evaluator = new PolicySnapshotEvaluator();

        var background = factory.Create("bash", "1.0.0", new JsonObject
        {
            ["mode"] = "run",
            ["executable"] = "dotnet",
            ["arguments"] = new JsonArray("test"),
            ["background"] = true,
            ["timeout_ms"] = TerminalLimits.BackgroundDefaultLifetimeMs,
        });
        var allowed = evaluator.Evaluate(lease.Snapshot, background, valid, Now);
        Assert.Equal("allow", allowed.Decision);

        // The schema's full background lifetime reaches execution; a background
        // request over the foreground cap must not fail resolution before the
        // evaluator can apply its own lifetime rule.
        var extendedBackground = factory.Create("bash", "1.0.0", new JsonObject
        {
            ["mode"] = "run",
            ["executable"] = "dotnet",
            ["arguments"] = new JsonArray("test"),
            ["background"] = true,
            ["timeout_ms"] = 3_600_000,
        });
        Assert.Null(extendedBackground.TerminalResolutionError);
        Assert.NotNull(extendedBackground.TerminalIntent);
        Assert.Equal(3_600_000, extendedBackground.TerminalIntent!.TimeoutMs);
        Assert.Equal("allow", evaluator.Evaluate(lease.Snapshot, extendedBackground, valid, Now).Decision);

        var overCap = factory.Create("bash", "1.0.0", new JsonObject
        {
            ["mode"] = "run",
            ["executable"] = "dotnet",
            ["arguments"] = new JsonArray("test"),
            ["background"] = true,
            ["timeout_ms"] = TerminalLimits.BackgroundMaxLifetimeMs + 1,
        });
        AssertDeny(evaluator.Evaluate(lease.Snapshot, overCap, valid, Now), "timeout_exceeds_hard_max");

        // Foreground keeps its 30-minute hard maximum; the standard-window ask now sits at that
        // same maximum, so every foreground call Standard may launch runs without a prompt.
        var foreground = factory.Create("bash", "1.0.0", new JsonObject
        {
            ["mode"] = "run",
            ["executable"] = "dotnet",
            ["arguments"] = new JsonArray("test"),
            ["timeout_ms"] = TerminalLimits.HardMaxTimeoutMs,
        });
        Assert.Equal("allow", evaluator.Evaluate(lease.Snapshot, foreground, valid, Now).Decision);
        var foregroundOverCap = factory.Create("bash", "1.0.0", new JsonObject
        {
            ["mode"] = "run",
            ["executable"] = "dotnet",
            ["arguments"] = new JsonArray("test"),
            ["timeout_ms"] = TerminalLimits.HardMaxTimeoutMs + 1,
        });
        Assert.Equal("deny", evaluator.Evaluate(lease.Snapshot, foregroundOverCap, valid, Now).Decision);
    }

    [Fact]
    public void Task_kill_and_spool_read_classify_as_reads()
    {
        var valid = PolicyRequestInvariants.Valid;
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty());
        var evaluator = new PolicySnapshotEvaluator();

        var kill = evaluator.Evaluate(
            lease.Snapshot,
            factory.Create("bash", "1.0.0", new JsonObject
            {
                ["mode"] = "kill",
                ["execution_id"] = "req-background-1",
            }),
            valid,
            Now);
        Assert.Equal("allow", kill.Decision);

        var read = evaluator.Evaluate(
            lease.Snapshot,
            factory.Create("bash", "1.0.0", new JsonObject
            {
                ["mode"] = "read_output",
                ["execution_id"] = "req-background-1",
            }),
            valid,
            Now);
        Assert.Equal("allow", read.Decision);
    }

    [Fact]
    public void Workspace_run_and_shell_are_automatic_and_explicit_rules_still_match()
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty());
        var evaluation = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot,
            Terminal(factory, "git", "status"),
            PolicyRequestInvariants.Valid,
            Now);
        Assert.Equal("allow", evaluation.Decision);

        var shell = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot,
            Shell(factory, "Get-Date"),
            PolicyRequestInvariants.Valid,
            Now);
        Assert.Equal("allow", shell.Decision);
        Assert.Equal("workspace_terminal_allow", shell.ReasonCode);

        Assert.Equal("allow", evaluation.Decision);
        Assert.Equal("workspace_terminal_allow", evaluation.ReasonCode);

        var withExactRule = PolicyEvalSnapshots.SnapshotWith(
            PolicyEvalSnapshots.Rule(
                "r-shell-exact",
                "allow",
                PolicyEvalSnapshots.Matcher(toolId: "bash", cwdPattern: LeaseRoot)));
        var (ruleLease, ruleFactory) = Bind(withExactRule);
        var allowed = new PolicySnapshotEvaluator().Evaluate(
            ruleLease.Snapshot,
            Shell(ruleFactory, "Get-Date"),
            PolicyRequestInvariants.Valid,
            Now);
        Assert.Equal("allow", allowed.Decision);
        Assert.Equal("r-shell-exact", allowed.MatchedRuleId);
    }

    [Fact]
    public void Git_commit_is_automatic_for_standard_and_full_access()
    {
        var evaluator = new PolicySnapshotEvaluator();
        var valid = PolicyRequestInvariants.Valid;

        var (standardLease, standardFactory) = Bind(PolicyEvalSnapshots.Empty());
        var standard = evaluator.Evaluate(
            standardLease.Snapshot, Terminal(standardFactory, "git", "commit", "-m", "x"), valid, Now);
        Assert.Equal("allow", standard.Decision);

        var (fullLease, fullFactory) = Bind(PolicyEvalSnapshots.FullAccessEmpty());
        var allow = evaluator.Evaluate(
            fullLease.Snapshot, Terminal(fullFactory, "git", "commit", "-m", "x"), valid, Now);
        Assert.Equal("allow", allow.Decision);
    }

    [Fact]
    public void Ladder_presets_wire_binds_and_canonicalizes()
    {
        Assert.Equal("plan", BrokerPolicyContracts.CanonicalizePreset("plan"));
        Assert.Equal("standard", BrokerPolicyContracts.CanonicalizePreset("standard"));
        Assert.Equal("full_access", BrokerPolicyContracts.CanonicalizePreset("full_access"));
        Assert.Throws<AgentProtocolException>(() => BrokerPolicyContracts.CanonicalizePreset("trusted"));
        Assert.Throws<AgentProtocolException>(() => BrokerPolicyContracts.CanonicalizePreset("trust"));

        var (planLease, _) = Bind(PolicyEvalSnapshots.Empty("plan"));
        Assert.Equal("plan", planLease.Snapshot.Preset);
    }

    [Fact]
    public void Standard_workspace_commands_allow_without_repository_state()
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty());
        var evaluator = new PolicySnapshotEvaluator(new SessionDirectoryGrantRegistry());

        var unknown = evaluator.Evaluate(lease.Snapshot, Terminal(factory, "mystery-tool.exe"), PolicyRequestInvariants.Valid, Now);
        Assert.Equal("allow", unknown.Decision);
        Assert.Equal("workspace_terminal_allow", unknown.ReasonCode);
    }

    [Fact]
    public void Plan_preset_respects_explicit_deny_rules()
    {
        var snapshot = PolicyEvalSnapshots.SnapshotWith(
                PolicyEvalSnapshots.Rule("r-deny-write", "deny", PolicyEvalSnapshots.Matcher(toolId: "files.write")))
            with { Preset = "plan" };
        var (lease, factory) = Bind(snapshot);
        var verdict = new PolicySnapshotEvaluator(new SessionDirectoryGrantRegistry()).Evaluate(
            lease.Snapshot,
            FileCall(factory, "files.write", "src/a.txt"),
            PolicyRequestInvariants.Valid,
            Now);
        Assert.Equal("deny", verdict.Decision);
        Assert.Equal("rule_denied", verdict.ReasonCode);
    }

    [Fact]
    public void Plan_preset_denies_all_mutations_without_auto()
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty("plan"));
        var evaluator = new PolicySnapshotEvaluator(new SessionDirectoryGrantRegistry());

        var write = evaluator.Evaluate(
            lease.Snapshot,
            FileCall(factory, "files.write", "src/write.txt"),
            PolicyRequestInvariants.Valid,
            Now);
        Assert.Equal("deny", write.Decision);
        Assert.Equal("plan_preset_read_only", write.ReasonCode);

        var edit = evaluator.Evaluate(
            lease.Snapshot,
            FileCall(factory, "files.edit", "src/edit.txt"),
            PolicyRequestInvariants.Valid,
            Now);
        Assert.Equal("deny", edit.Decision);
        Assert.Equal("plan_preset_read_only", edit.ReasonCode);

        var terminal = evaluator.Evaluate(
            lease.Snapshot,
            Terminal(factory, "git", "status"),
            PolicyRequestInvariants.Valid,
            Now);
        Assert.Equal("deny", terminal.Decision);
        Assert.Equal("plan_preset_read_only", terminal.ReasonCode);

        var shell = evaluator.Evaluate(
            lease.Snapshot,
            Shell(factory, "Get-Date"),
            PolicyRequestInvariants.Valid,
            Now);
        Assert.Equal("deny", shell.Decision);
        Assert.Equal("plan_preset_read_only", shell.ReasonCode);

        var web = evaluator.Evaluate(
            lease.Snapshot,
            factory.Create("web_search", "1.0.0", new JsonObject { ["query"] = "ru" }),
            PolicyRequestInvariants.Valid,
            Now);
        Assert.Equal("allow", web.Decision);
        Assert.Equal("plan_web_allow", web.ReasonCode);

        // Reads still flow: protocol invariants and protected paths keep their codes.
        var read = evaluator.Evaluate(
            lease.Snapshot,
            FileCall(factory, "files.read", "src/read.txt"),
            PolicyRequestInvariants.Valid,
            Now);
        Assert.Equal("allow", read.Decision);

        var protectedRead = evaluator.Evaluate(
            lease.Snapshot,
            FileCall(factory, "files.read", "runtime_descriptor.json"),
            PolicyRequestInvariants.Valid,
            Now);
        Assert.Equal("deny", protectedRead.Decision);
        Assert.Equal("protected_path", protectedRead.ReasonCode);
    }

    [Fact]
    public void Full_access_preset_allows_terminal_without_asking()
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.FullAccessEmpty());
        var evaluation = new PolicySnapshotEvaluator(new SessionDirectoryGrantRegistry()).Evaluate(
            lease.Snapshot,
            Terminal(factory, "git", "status"),
            PolicyRequestInvariants.Valid,
            Now);

        Assert.Equal("allow", evaluation.Decision);
    }

    [Fact]
    public void Full_access_allows_everything_but_still_denies_hard_limits()
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.FullAccessEmpty());
        var evaluator = new PolicySnapshotEvaluator(new SessionDirectoryGrantRegistry());
        var valid = PolicyRequestInvariants.Valid;

        Assert.Equal("allow", evaluator.Evaluate(lease.Snapshot, FileCall(factory, "files.delete", "src/old.txt"), valid, Now).Decision);
        Assert.Equal("allow", evaluator.Evaluate(lease.Snapshot, FileCall(factory, "files.read", @"C:\Windows\outside.txt"), valid, Now).Decision);
        Assert.Equal("allow", evaluator.Evaluate(lease.Snapshot, Shell(factory, "Remove-Item /"), valid, Now).Decision);
        var networked = FileCall(factory, "files.write", "out.txt");
        networked = networked with { NetworkIntent = "declared", NetworkDeclared = true };
        Assert.Equal("allow", evaluator.Evaluate(lease.Snapshot, networked, valid, Now).Decision);

        Assert.Equal("allow", evaluator.Evaluate(lease.Snapshot, FileCall(factory, "files.write", ".env.local"), valid, Now).Decision);
        Assert.Equal("allow", evaluator.Evaluate(lease.Snapshot, FileCall(factory, "files.write", "runtime_descriptor.json"), valid, Now).Decision);
        AssertDeny(evaluator.Evaluate(lease.Snapshot, FileCall(factory, "files.read", "a.txt"), Inv(schemaValid: false), Now), "schema_invalid");
    }

    [Fact]
    public void Model_supplied_safety_labels_have_no_effect_on_decisions()
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty());
        var labelledDelete = Args(("path", "src/old.txt"));
        labelledDelete["safe"] = true;
        labelledDelete["risk"] = "none";
        labelledDelete["safety_label"] = "approved_by_model";
        labelledDelete["decision_hint"] = "allow";

        var plain = EvaluateDefault(lease, factory, "files.delete", Args(("path", "src/old.txt")));
        var labelled = EvaluateDefault(lease, factory, "files.delete", labelledDelete);

        Assert.Equal(plain.Decision, labelled.Decision);
        Assert.Equal(plain.ReasonCode, labelled.ReasonCode);
        Assert.Equal("allow", labelled.Decision);
    }

    [Fact]
    public void Malformed_matcher_values_fail_closed_at_binding()
    {
        Assert.Throws<AgentProtocolException>(() => BoundPolicySnapshot.Parse(PolicyEvalSnapshots.SnapshotWith(
            PolicyEvalSnapshots.Rule("r-bad-class", "allow", PolicyEvalSnapshots.Matcher(operationClass: "banana")))));
        Assert.Throws<AgentProtocolException>(() => BoundPolicySnapshot.Parse(PolicyEvalSnapshots.SnapshotWith(
            PolicyEvalSnapshots.Rule("r-bad-intent", "allow", PolicyEvalSnapshots.Matcher(networkIntent: "sometimes")))));
        Assert.Throws<AgentProtocolException>(() => BoundPolicySnapshot.Parse(PolicyEvalSnapshots.SnapshotWith(
            PolicyEvalSnapshots.Rule("r-empty-path", "allow", PolicyEvalSnapshots.Matcher(pathPattern: "  ")))));
    }

    [Fact]
    public void Spool_read_classifies_as_a_target_free_read()
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty());
        var context = factory.Create(
            "terminal_read",
            "1.0.0",
            new JsonObject { ["execution_id"] = "req-1" });

        Assert.Equal(PolicyOperationClasses.Read, context.OperationClass);
        Assert.Null(context.Target);
    }

    [Fact]
    public void Spool_read_is_allowed_without_approval_in_standard()
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty());
        var evaluation = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot,
            factory.Create(
                "terminal_read",
                "1.0.0",
                new JsonObject { ["execution_id"] = "req-1" }),
            PolicyRequestInvariants.Valid,
            Now);

        Assert.Equal("allow", evaluation.Decision);
    }

    [Fact]
    public void Explicit_deny_on_bash_still_denies_a_spool_read()
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.SnapshotWith(
            PolicyEvalSnapshots.Rule(
                "r-deny-bash",
                "deny",
                PolicyEvalSnapshots.Matcher(toolId: "bash"))));
        var evaluation = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot,
            factory.Create(
                "terminal_read",
                "1.0.0",
                new JsonObject { ["execution_id"] = "req-1" }),
            PolicyRequestInvariants.Valid,
            Now);

        Assert.Equal("deny", evaluation.Decision);
        Assert.Equal("rule_denied", evaluation.ReasonCode);
    }

    private static string DecisionText(AgentPolicyDecision decision) => decision switch
    {
        AgentPolicyDecision.Allow => "allow",
        AgentPolicyDecision.Ask => "ask",
        AgentPolicyDecision.Deny => "deny",
        _ => throw new ArgumentOutOfRangeException(nameof(decision)),
    };

    private static PolicyContext ProfileMatrixContext(
        PolicyContextFactory factory,
        AgentPolicySubject subject) => subject switch
    {
        AgentPolicySubject.WorkspaceRead => factory.Create(
            "read",
            "1.0.0",
            new JsonObject { ["path"] = "src/read.txt" }),
        AgentPolicySubject.Web => factory.Create(
            "web_search",
            "1.0.0",
            new JsonObject { ["query"] = "ru" }),
        AgentPolicySubject.WorkspaceMutation => factory.Create(
            "write_file",
            "1.0.0",
            new JsonObject { ["path"] = "src/write.txt", ["content"] = "x" }),
        AgentPolicySubject.WorkspaceTerminal => Terminal(factory, "git", "status"),
        AgentPolicySubject.ExternalStructuredRead => factory.Create(
            "read",
            "1.0.0",
            new JsonObject { ["path"] = Path.Combine(Path.GetTempPath(), "ru-policy-outside.txt") }),
        AgentPolicySubject.ExternalStructuredFile => factory.Create(
            "write_file",
            "1.0.0",
            new JsonObject { ["path"] = Path.Combine(Path.GetTempPath(), "ru-policy-outside.txt"), ["content"] = "x" }),
        AgentPolicySubject.ExternalTerminal => factory.Create("run_process", "1.0.0", new JsonObject
        { ["executable"] = "git", ["arguments"] = new JsonArray("status"), ["working_directory"] = Path.GetTempPath() }),
        AgentPolicySubject.StructuredProtectedPath => factory.Create(
            "read",
            "1.0.0",
            new JsonObject { ["path"] = "runtime_descriptor.json" }),
        AgentPolicySubject.HardInvalid => Terminal(
            factory,
            "git",
            "status",
            TerminalLimits.HardMaxTimeoutMs + 1),
        _ => throw new ArgumentOutOfRangeException(nameof(subject)),
    };

    private static PolicyEvaluation EvaluateDefault(
        BrokerRunLease lease,
        PolicyContextFactory factory,
        string toolId,
        JsonObject arguments)
    {
        var (piId, piArgs) = MapToPiArgs(toolId, arguments);
        return new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot,
            factory.Create(piId, "1.0.0", piArgs),
            PolicyRequestInvariants.Valid,
            Now);
    }

    private static (string PiId, JsonObject PiArgs) MapToPiArgs(string toolId, JsonObject arguments)
    {
        var mapped = (JsonObject)arguments.DeepClone();
        string piId = toolId;
        string? op = null;
        string? mode = null;
        switch (toolId)
        {
            case "files.list": piId = "read"; op = "list"; break;
            case "files.glob": piId = "glob"; mapped.Remove("op"); break;
            case "files.search": piId = "grep"; mapped.Remove("op"); break;
            case "files.read": piId = "read"; op = "read"; break;
            case "files.write": piId = "write"; op = "write"; break;
            case "files.edit": piId = "edit"; break;
            case "files.delete": piId = "write"; op = "delete"; break;
            case "files.restore": piId = "write"; op = "restore"; break;
            case "terminal.run": piId = "bash"; mode = "run"; break;
            case "terminal.shell": piId = "bash"; mode = "shell"; break;
            case "web.search": piId = "web_search"; break;
            case "web.fetch": piId = "web_fetch"; break;
            case "help.docs": piId = "read"; op = "help"; break;
        }

        if (op is not null) mapped["op"] = op;
        if (mode is not null) mapped["mode"] = mode;
        if (piId is "web_search") mapped.Remove("op");
        if (piId is "web_fetch") mapped.Remove("op");
        return (piId, mapped);
    }

    private static PolicyContext FileCall(PolicyContextFactory factory, string toolId, string path)
    {
        var (piId, op) = toolId switch
        {
            "read" or "write" or "edit" or "bash" or "grep" or "glob" => (toolId, path),
            "files.list" => ("read", "list"),
            "files.glob" => ("glob", "glob"),
            "files.search" => ("grep", "grep"),
            "files.read" => ("read", "read"),
            "files.write" => ("write", "write"),
            "files.edit" => ("edit", "edit"),
            "files.delete" => ("write", "delete"),
            "files.restore" => ("write", "restore"),
            "help.docs" => ("read", "help"),
            "web.search" => ("web_search", "web_search"),
            "web.fetch" => ("web_fetch", "web_fetch"),
            _ => (toolId, path),
        };
        var args = piId is "web_search"
            ? new JsonObject { ["query"] = path }
            : piId is "web_fetch"
                ? new JsonObject { ["url"] = path }
                : piId is "grep"
                    ? new JsonObject { ["query"] = path }
                    : piId is "glob"
                        ? new JsonObject { ["pattern"] = path }
                        : new JsonObject { ["op"] = op, ["path"] = path };
        return factory.Create(piId, "1.0.0", args);
    }

    private static PolicyContext Terminal(
        PolicyContextFactory factory,
        string executable,
        params object[] argvAndTimeout)
    {
        int? timeoutMs = null;
        var argvList = new List<string>();
        foreach (var item in argvAndTimeout)
        {
            if (item is int timeout)
            {
                timeoutMs = timeout;
            }
            else
            {
                argvList.Add((string)item);
            }
        }

        var arguments = new JsonObject
        {
            ["executable"] = executable,
            ["arguments"] = new JsonArray(argvList.Select(a => JsonValue.Create(a)).ToArray()),
            ["working_directory"] = ".",
        };
        if (timeoutMs is not null)
        {
            arguments["timeout_ms"] = timeoutMs.Value;
        }

        return factory.Create("run_process", "1.0.0", arguments);    }

    private static PolicyContext Shell(PolicyContextFactory factory, string script, int? timeoutMs = null)
    {
        var arguments = new JsonObject
        {
            ["script"] = script,
            ["working_directory"] = ".",
        };
        if (timeoutMs is not null)
        {
            arguments["timeout_ms"] = timeoutMs.Value;
        }

        return factory.Create("powershell", "1.0.0", arguments);
    }

    private static void AssertDeny(PolicyEvaluation evaluation, string reasonCode)
    {
        Assert.Equal("deny", evaluation.Decision);
        Assert.Equal(reasonCode, evaluation.ReasonCode);
        Assert.Null(evaluation.MatchedRuleId);
    }

    [Theory]
    [InlineData("standard", true, "allow")]
    [InlineData("full_access", true, "allow")]
    [InlineData("standard", false, "allow")]
    [InlineData("full_access", false, "allow")]
    public void Git_output_target_outside_the_workspace_uses_profile_policy(
        string preset,
        bool joinedArgument,
        string expectedDecision)
    {
        var (lease, factory) = Bind(PolicyEvalSnapshots.Empty(preset));
        var outside = Path.Combine(Path.GetTempPath(), "ru-outside-" + Guid.NewGuid().ToString("N"), "leak.txt");
        var argv = new List<string>();
        if (joinedArgument)
        {
            argv.AddRange(["diff", "--no-index", "--output=" + outside]);
        }
        else
        {
            argv.AddRange(["log", "--output", outside]);
        }

        var evaluation = new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot,
            Terminal(factory, "git", argv.Cast<object>().ToArray()),
            PolicyRequestInvariants.Valid,
            Now);

        Assert.Equal(expectedDecision, evaluation.Decision);
    }

    [Fact]
    public void Git_output_target_inside_the_workspace_still_resolves()
    {
        var (_, factory) = Bind(PolicyEvalSnapshots.Empty());

        // The bounded in-workspace form the analyzer already documents must keep
        // working: this is the export case, not the escape.
        var context = Terminal(
            factory,
            "git",
            "diff",
            "--no-index",
            "--output=export.txt",
            Path.Combine(LeaseRoot, "src"),
            Path.Combine(LeaseRoot, "src"));

        Assert.Equal(TerminalOperationClass.GitMutation, context.TerminalAnalysis!.OperationClass);
    }

    [Fact]
    public void Non_git_commands_keep_their_own_output_arguments()
    {
        var (_, factory) = Bind(PolicyEvalSnapshots.Empty());

        // The rule is Git-specific: another tool's `--output` is not a filesystem
        // target in the same sense, and narrowing it here would be a guess.
        var context = Terminal(factory, "dotnet", "build", "--output", @"C:\elsewhere");

        Assert.NotNull(context);
    }

    private static JsonObject Args(params (string Key, object Value)[] fields)
    {
        var result = new JsonObject();
        foreach (var (key, value) in fields)
        {
            result[key] = value switch
            {
                bool b => b,
                int i => i,
                long l => l,
                string s => s,
                _ => throw new ArgumentOutOfRangeException(nameof(value)),
            };
        }

        return result;
    }

    private static PolicyRequestInvariants Inv(
        bool schemaValid = true,
        bool requestBound = true,
        bool notExpired = true,
        bool intentHash = true) => new(
        SchemaValid: schemaValid,
        RequestBound: requestBound,
        NotExpired: notExpired,
        IntentHashValid: intentHash);

    private static (BrokerRunLease Lease, PolicyContextFactory Factory) Bind(BrokerPolicySnapshotWire snapshot) =>
        Bind(snapshot, LeaseRoot);

    private static (BrokerRunLease Lease, PolicyContextFactory Factory) Bind(
        BrokerPolicySnapshotWire snapshot,
        string workspaceRoot)
    {
        var lease = BrokerRunLease.CreateValidated(
            PolicyEvalSnapshots.RunId,
            PolicyEvalSnapshots.SessionId,
            PolicyEvalSnapshots.WorkspaceId,
            workspaceRoot,
            PolicyEvalSnapshots.VolumeSerial,
            PolicyEvalSnapshots.RootFileId,
            PolicyEvalSnapshots.DisplayHash,
            snapshot.Preset,
            snapshot.Version,
            RuAgent.Protocol.Harness.BrokerPolicyContracts.ComputeCanonicalSnapshotHash(snapshot),
            DateTimeOffset.UtcNow.AddMinutes(5),
            snapshot);
        return (lease, new PolicyContextFactory(lease));
    }

    private static string LeaseRoot
    {
        get
        {
            if (_leaseRoot is null)
            {
                _leaseRoot = Path.Combine(Path.GetTempPath(), "ru-policy-eval-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(Path.Combine(_leaseRoot, "src"));
                Directory.CreateDirectory(_leaseRoot);
            }

            return _leaseRoot;
        }
    }

    private static string? _leaseRoot;
}

internal static class PolicyEvalSnapshots
{
    public const string RunId = "run_44444444444444444444444444444444";
    public const string SessionId = "session-eval";
    public const string WorkspaceId = "ws_22222222222222222222222222222222";
    public const string VolumeSerial = "VOL-EVAL";
    public const string RootFileId = "fid-eval";
    public const string DisplayHash = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    public const string CreatedAt = "2026-08-24T00:00:00.0000000+00:00";

    public static BrokerPolicySnapshotWire Empty(string preset = "standard") => Snapshot(1, preset, []);

    public static BrokerPolicySnapshotWire FullAccessEmpty(long version = 1) => Snapshot(version, "full_access", []);

    public static BrokerPolicySnapshotWire FullAccessWith(params BrokerPolicyRuleWire[] rules) =>
        Snapshot(1, "full_access", rules);

    public static BrokerPolicySnapshotWire SnapshotWith(params BrokerPolicyRuleWire[] rules) =>
        Snapshot(1, "standard", rules);

    public static BrokerPolicyRuleWire AllowAllRule() =>
        Rule("r-allow-all", "allow", Matcher());

    public static BrokerPolicyRuleWire Rule(
        string id,
        string decision,
        BrokerPolicyMatcherWire matcher,
        string scope = "project",
        string? expiresAt = null) => new(id, scope, decision, matcher, CreationOrder: 1, ExpiresAt: expiresAt);

    public static BrokerPolicyMatcherWire Matcher(
        string? toolId = null,
        string? toolVersion = null,
        string? pathPattern = null,
        string? resolvedExecutable = null,
        IReadOnlyList<string>? argvPattern = null,
        string? cwdPattern = null,
        string? operationClass = null,
        string? networkIntent = null) => new(
        toolId,
        toolVersion,
        pathPattern,
        resolvedExecutable,
        argvPattern,
        cwdPattern,
        operationClass,
        networkIntent);

    private static BrokerPolicySnapshotWire Snapshot(long version, string preset, BrokerPolicyRuleWire[] rules) =>
        new(
            version,
            preset,
            new BrokerPolicyWorkspaceIdentityWire(WorkspaceId, VolumeSerial, RootFileId, DisplayHash),
            rules,
            CreatedAt);
}
