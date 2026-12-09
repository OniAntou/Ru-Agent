using System.Text.Json.Nodes;
using RuAgent.Broker.Policy;
using RuAgent.Broker.Tools.Paths;
using RuAgent.Protocol.Harness;
using Xunit;
using BrokerRunLease = RuAgent.Broker.Runtime.BrokerRunLease;

namespace RuAgent.Broker.Tests;

/// <summary>
/// ADR 0018 amendment 2026-12-10: "Always allow" on a terminal run launched outside the workspace remembers
/// the launch folder's subtree, so the same command prefix runs in a subfolder without another ask, while a
/// protected subfolder still asks.
/// </summary>
public sealed class ExternalCwdSubtreeRememberTests : IDisposable
{
    private const string ExternalCwdReason = "terminal_external_cwd_requires_approval";
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    private readonly string _parent;
    private readonly string _workspace;
    private readonly string _outside;
    private readonly string _sub;
    private readonly string _sibling;

    public ExternalCwdSubtreeRememberTests()
    {
        _parent = Path.Combine(Path.GetTempPath(), "ru-cwd-subtree-" + Guid.NewGuid().ToString("N"));
        _workspace = Path.Combine(_parent, "workspace");
        _outside = Path.Combine(_parent, "outside");
        _sub = Path.Combine(_outside, "a", "b");
        _sibling = Path.Combine(_parent, "outside-other");
        Directory.CreateDirectory(_workspace);
        Directory.CreateDirectory(_sub);
        Directory.CreateDirectory(_sibling);
    }

    public void Dispose() => Directory.Delete(_parent, recursive: true);

    [Fact]
    public void Always_allow_outside_the_workspace_remembers_the_launch_folder_subtree()
    {
        var context = Run(Factory(), _outside, "git", "status");
        var plan = ApprovalRememberPolicy.Build(context, "run_process", "1.0.0", ExternalCwdReason, externalDirectoryRequested: false);

        Assert.Equal(context.CanonicalCwd, plan.SessionMatcher!.CwdPattern);
        Assert.Equal(context.CanonicalCwd!.TrimEnd('\\') + "\\**", plan.DurableMatcher!.CwdPattern);
        Assert.Equal(new[] { "status" }, plan.DurableMatcher.ArgvPattern);
    }

    [Fact]
    public void The_remembered_subtree_allows_the_same_command_in_a_subfolder_only()
    {
        var durable = DurableFor(Run(Factory(), _outside, "git", "status"));
        var (lease, factory) = Bind(PolicyEvalSnapshots.SnapshotWith(PolicyEvalSnapshots.Rule("r-subtree", "allow", durable)));

        var inSub = Evaluate(lease, Run(factory, _sub, "git", "status"));
        Assert.Equal("allow", inSub.Decision);
        Assert.Equal("r-subtree", inSub.MatchedRuleId);

        Assert.Equal("allow", Evaluate(lease, Run(factory, _outside, "git", "status")).Decision);

        var otherCommand = Evaluate(lease, Run(factory, _sub, "git", "push"));
        Assert.Equal("ask", otherCommand.Decision);
        Assert.Equal(ExternalCwdReason, otherCommand.ReasonCode);

        var sibling = Evaluate(lease, Run(factory, _sibling, "git", "status"));
        Assert.Equal("ask", sibling.Decision);
        Assert.Equal(ExternalCwdReason, sibling.ReasonCode);
    }

    [Fact]
    public void A_protected_subfolder_still_asks_under_a_remembered_subtree()
    {
        var durable = DurableFor(Run(Factory(), _outside, "git", "status"));
        var (lease, factory) = Bind(PolicyEvalSnapshots.SnapshotWith(PolicyEvalSnapshots.Rule("r-subtree", "allow", durable)));
        var context = Run(factory, _sub, "git", "status");
        context = context with
        {
            WorkingDirectory = context.WorkingDirectory! with { Classification = PathClassification.Protected },
        };

        var evaluation = Evaluate(lease, context);

        Assert.Equal("ask", evaluation.Decision);
        Assert.Equal("terminal_protected_path_requires_approval", evaluation.ReasonCode);
    }

    [Fact]
    public void A_workspace_launch_keeps_the_exact_cwd()
    {
        var context = Run(Factory(), ".", "git", "status");
        var plan = ApprovalRememberPolicy.Build(context, "run_process", "1.0.0", "terminal_timeout_requires_approval", externalDirectoryRequested: false);

        Assert.Null(ApprovalRememberPolicy.ExternalCwdSubtreePattern(context));
        Assert.Equal(context.CanonicalCwd, plan.DurableMatcher!.CwdPattern);
    }

    [Fact]
    public void A_root_launch_folder_keeps_the_exact_cwd()
    {
        var context = Run(Factory(), _outside, "git", "status");
        var root = Path.GetPathRoot(context.CanonicalCwd)!;
        context = context with
        {
            CanonicalCwd = root,
            WorkingDirectory = context.WorkingDirectory! with { CanonicalPath = root },
        };

        Assert.Null(ApprovalRememberPolicy.ExternalCwdSubtreePattern(context));
        var plan = ApprovalRememberPolicy.Build(context, "run_process", "1.0.0", ExternalCwdReason, externalDirectoryRequested: false);
        Assert.Equal(root, plan.DurableMatcher!.CwdPattern);
    }

    private static BrokerPolicyMatcherWire DurableFor(PolicyContext context) =>
        ApprovalRememberPolicy.Build(context, "run_process", "1.0.0", ExternalCwdReason, externalDirectoryRequested: false)
            .DurableMatcher!;

    private static PolicyEvaluation Evaluate(BrokerRunLease lease, PolicyContext context) =>
        new PolicySnapshotEvaluator().Evaluate(lease.Snapshot, context, PolicyRequestInvariants.Valid, Now);

    private PolicyContextFactory Factory() => Bind(PolicyEvalSnapshots.Empty()).Factory;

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

    private static PolicyContext Run(PolicyContextFactory factory, string cwd, string executable, params string[] argv) =>
        factory.Create(
            "run_process",
            "1.0.0",
            new JsonObject
            {
                ["executable"] = executable,
                ["arguments"] = new JsonArray(argv.Select(argument => (JsonNode?)JsonValue.Create(argument)).ToArray()),
                ["working_directory"] = cwd,
            });
}
