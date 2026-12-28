using System.Text.Json.Nodes;
using RuAgent.Broker.Policy;
using RuAgent.Protocol;
using RuAgent.Protocol.Subagents;
using Xunit;

namespace RuAgent.Broker.Tests;

public sealed partial class SubagentPolicyTests
{
    [Fact]
    public async Task Shared_workspace_coding_may_write_the_parent_root_under_the_same_policy()
    {
        await Open("parent", "parent", EnvelopeTestSnapshots.FullAccessEmpty());
        await Open("child", "parent", EnvelopeTestSnapshots.FullAccessEmpty());
        await _runtime.BindDelegationAsync("run_parent", "run_child", SubagentRole.Coding, default,
            null, null, detached: false, sharedWorkspace: true);
        var decision = await Evaluate("child", "write_file", new JsonObject
        {
            ["path"] = Path.Combine(_root, "parent", "shared.txt"),
            ["content"] = "shared",
        });
        Assert.Equal("allow", decision.Decision!.Decision);
    }

    [Fact]
    public async Task Shared_workspace_coding_still_cannot_escape_its_root_or_delegate_further()
    {
        await Open("parent", "parent", EnvelopeTestSnapshots.FullAccessEmpty());
        await Open("child", "parent", EnvelopeTestSnapshots.FullAccessEmpty());
        await Open("grandchild", "parent", EnvelopeTestSnapshots.FullAccessEmpty());
        await _runtime.BindDelegationAsync("run_parent", "run_child", SubagentRole.Coding, default,
            null, null, detached: false, sharedWorkspace: true);
        var outside = await Evaluate("child", "write_file", new JsonObject
        {
            ["path"] = Path.Combine(_root, "outside.txt"),
            ["content"] = "outside",
        });
        Assert.Equal("deny", outside.Decision!.Decision);
        await Assert.ThrowsAsync<AgentProtocolException>(() => _runtime.BindDelegationAsync(
            "run_child", "run_grandchild", SubagentRole.Coding, default));
    }

    [Fact]
    public async Task Shared_workspace_requires_coding_role_same_root_and_matching_policy()
    {
        await Open("parent", "parent", EnvelopeTestSnapshots.FullAccessEmpty());
        await Open("child", "parent", EnvelopeTestSnapshots.FullAccessEmpty());
        await Open("review", "parent", EnvelopeTestSnapshots.FullAccessEmpty());
        var review = await Assert.ThrowsAsync<AgentProtocolException>(() => _runtime.BindDelegationAsync(
            "run_parent", "run_review", SubagentRole.Review, default,
            null, null, detached: false, sharedWorkspace: true));
        Assert.Equal("subagent_workspace_invalid", review.Code);
        await Open("elsewhere", "child", EnvelopeTestSnapshots.FullAccessEmpty());
        var elsewhere = await Assert.ThrowsAsync<AgentProtocolException>(() => _runtime.BindDelegationAsync(
            "run_parent", "run_elsewhere", SubagentRole.Coding, default,
            null, null, detached: false, sharedWorkspace: true));
        Assert.Equal("subagent_workspace_invalid", elsewhere.Code);
        // Same preset but a different policy snapshot version is the shared-workspace refusal.
        await Open("different", "parent", EnvelopeTestSnapshots.FullAccessEmpty(version: 2));
        var different = await Assert.ThrowsAsync<AgentProtocolException>(() => _runtime.BindDelegationAsync(
            "run_parent", "run_different", SubagentRole.Coding, default,
            null, null, detached: false, sharedWorkspace: true));
        Assert.Equal("subagent_workspace_invalid", different.Code);
        // A different preset is refused earlier by the general delegation guard.
        await Open("other_preset", "parent", EnvelopeTestSnapshots.StandardEmpty());
        var otherPreset = await Assert.ThrowsAsync<AgentProtocolException>(() => _runtime.BindDelegationAsync(
            "run_parent", "run_other_preset", SubagentRole.Coding, default,
            null, null, detached: false, sharedWorkspace: true));
        Assert.Equal("subagent_delegation_denied", otherPreset.Code);
    }

    [Fact]
    public async Task Shared_workspace_child_still_cannot_ask_for_approval()
    {
        var ask = PolicyEvalSnapshots.Rule("parent-ask", "ask", PolicyEvalSnapshots.Matcher(toolId: "list"));
        var ceiling = EnvelopeTestSnapshots.StandardWithRules(ask);
        await Open("parent", "parent", ceiling);
        await Open("child", "parent", ceiling);
        await _runtime.BindDelegationAsync("run_parent", "run_child", SubagentRole.Coding, default,
            null, null, detached: false, sharedWorkspace: true);
        var blocked = (await Evaluate("child", "list", new JsonObject { ["path"] = "." })).Decision!;
        Assert.Equal("deny", blocked.Decision);
        Assert.Equal("subagent_parent_action_required", blocked.ReasonCode);
        Assert.Null(blocked.ApprovalId);
    }

    [Fact]
    public async Task Private_coding_still_rejects_the_parent_root()
    {
        await Open("parent", "parent", EnvelopeTestSnapshots.FullAccessEmpty());
        await Open("child", "parent", EnvelopeTestSnapshots.FullAccessEmpty());
        var error = await Assert.ThrowsAsync<AgentProtocolException>(() => _runtime.BindDelegationAsync(
            "run_parent", "run_child", SubagentRole.Coding, default));
        Assert.Equal("subagent_workspace_invalid", error.Code);
    }
}
