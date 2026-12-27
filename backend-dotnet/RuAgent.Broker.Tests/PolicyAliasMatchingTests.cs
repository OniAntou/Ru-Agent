using System.Text.Json.Nodes;
using RuAgent.Broker.Policy;
using RuAgent.Protocol.Harness;
using Xunit;
using BrokerRunLease = RuAgent.Broker.Runtime.BrokerRunLease;

namespace RuAgent.Broker.Tests;

/// <summary>
/// Legacy rule names (files.*, help.docs) must keep constraining the modern advertised tools
/// that implement the same operation (ADR 0029): read_file/read, list and help.
/// These go through the production PolicyContextFactory and rule evaluator, not synthetic
/// PolicyContext rows, so the legacy alias rows are exercised against real call shapes.
/// </summary>
public sealed class PolicyAliasMatchingTests
{
    [Theory]
    [InlineData("files.read", "read_file", """{"path":"src/read.txt"}""")]
    [InlineData("files.read", "read", """{"path":"src/read.txt"}""")]
    [InlineData("files.list", "list", """{"path":"."}""")]
    [InlineData("help.docs", "help", """{"query":"approval"}""")]
    public void Legacy_deny_rule_matches_its_modern_operation(string ruleToolId, string callToolId, string argumentsJson)
    {
        var evaluation = EvaluateWithDenyRule(ruleToolId, callToolId, argumentsJson);

        Assert.Equal("deny", evaluation.Decision);
        Assert.Equal("rule_denied", evaluation.ReasonCode);
        Assert.Equal("r-legacy-deny", evaluation.MatchedRuleId);
    }

    [Theory]
    [InlineData("files.read", "list", """{"path":"."}""")]
    [InlineData("files.read", "help", """{"query":"approval"}""")]
    [InlineData("files.list", "read_file", """{"path":"src/read.txt"}""")]
    [InlineData("files.list", "read", """{"path":"src/read.txt"}""")]
    [InlineData("files.list", "help", """{"query":"approval"}""")]
    [InlineData("help.docs", "read_file", """{"path":"src/read.txt"}""")]
    [InlineData("help.docs", "read", """{"path":"src/read.txt"}""")]
    [InlineData("help.docs", "list", """{"path":"."}""")]
    [InlineData("files.search", "read_file", """{"path":"src/read.txt"}""")]
    public void Legacy_deny_rule_does_not_match_a_different_operation(string ruleToolId, string callToolId, string argumentsJson)
    {
        var evaluation = EvaluateWithDenyRule(ruleToolId, callToolId, argumentsJson);

        Assert.Equal("allow", evaluation.Decision);
        Assert.Null(evaluation.MatchedRuleId);
    }

    private static PolicyEvaluation EvaluateWithDenyRule(string ruleToolId, string callToolId, string argumentsJson)
    {
        var snapshot = PolicyEvalSnapshots.SnapshotWith(
            PolicyEvalSnapshots.Rule("r-legacy-deny", "deny", PolicyEvalSnapshots.Matcher(toolId: ruleToolId)));
        var (lease, factory) = Bind(snapshot);
        var context = factory.Create(callToolId, "1.0.0", (JsonObject)JsonNode.Parse(argumentsJson)!);
        return new PolicySnapshotEvaluator().Evaluate(
            lease.Snapshot, context, PolicyRequestInvariants.Valid, DateTimeOffset.UtcNow);
    }

    private static (BrokerRunLease Lease, PolicyContextFactory Factory) Bind(BrokerPolicySnapshotWire snapshot)
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-policy-alias-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "src"));
        var lease = BrokerRunLease.CreateValidated(
            PolicyEvalSnapshots.RunId,
            PolicyEvalSnapshots.SessionId,
            PolicyEvalSnapshots.WorkspaceId,
            root,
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
