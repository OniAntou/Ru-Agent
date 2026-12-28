using System.Text.Json.Nodes;
using RuAgent.Broker.Runtime;
using RuAgent.Protocol;
using RuAgent.Protocol.Harness;
using RuAgent.Protocol.Subagents;
using Xunit;

namespace RuAgent.Broker.Tests;

public sealed partial class SubagentPolicyTests
{
    [Theory]
    [InlineData(SubagentRole.Coding)]
    [InlineData(SubagentRole.Review)]
    public async Task A_child_may_send_and_list_but_no_other_agent_control(SubagentRole role)
    {
        await Open("parent", "parent", EnvelopeTestSnapshots.StandardEmpty());
        // Plan/Review children read the parent workspace directly; coding children run in
        // their private copy. Both are bound to the parent ceiling.
        await Open("child", role == SubagentRole.Review ? "parent" : "child", EnvelopeTestSnapshots.StandardEmpty());
        await _runtime.BindDelegationAsync("run_parent", "run_child", role, default);

        var send = await EvaluateWithCall("child", "agent_send",
            new JsonObject { ["agent_id"] = "lead", ["message"] = "Blocked on schema" }, 'a');
        Assert.Null(send.Error);
        Assert.Equal("allow", send.Decision!.Decision);
        var sibling = await EvaluateWithCall("child", "agent_send",
            new JsonObject { ["agent_id"] = "sibling", ["message"] = "Check edge case" }, 'b');
        Assert.Equal("allow", sibling.Decision!.Decision);
        var list = await EvaluateWithCall("child", "agent_list", new JsonObject(), 'c');
        Assert.Equal("allow", list.Decision!.Decision);

        foreach (var (tool, arguments, call) in new (string, JsonObject, char)[]
        {
            ("agent_spawn", new JsonObject { ["task"] = "Nested delegation" }, 'd'),
            ("agent_wait", new JsonObject { ["agent_ids"] = new JsonArray("sibling"), ["timeout_ms"] = 0 }, 'e'),
            ("agent_cancel", new JsonObject { ["agent_id"] = "sibling" }, 'f'),
        })
        {
            var denied = await EvaluateWithCall("child", tool, arguments, call);
            Assert.Equal("deny", denied.Decision!.Decision);
            Assert.Equal("subagent_depth_denied", denied.Decision.ReasonCode);
        }

        // The lead may still address the child by name; the root lease accepts both directions.
        var lead = await EvaluateWithCall("parent", "agent_send",
            new JsonObject { ["agent_id"] = "researcher", ["message"] = "Follow up" }, 'g');
        Assert.Equal("allow", lead.Decision!.Decision);
        var leadList = await EvaluateWithCall("parent", "agent_list", new JsonObject(), 'h');
        Assert.Equal("allow", leadList.Decision!.Decision);
    }

    private Task<ToolEvaluateResult> EvaluateWithCall(string id, string tool, JsonObject arguments, char call) =>
        _runtime.EvaluateAsync(new AgentEnvelope(2, "eval-call-" + id, AgentMessageTypes.ToolEvaluate, id, null, 10000,
            new JsonObject
            {
                ["run_id"] = "run_" + id,
                ["tool_id"] = tool,
                ["tool_version"] = "1.0.0",
                ["tool_call_id"] = "call_" + new string(call, 32),
                ["arguments"] = arguments,
            }), default);
}
