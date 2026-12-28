using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Prompting;
using RuAgent.Protocol;
using RuAgent.Protocol.Subagents;
using RuBackend.Harness.Prompting;
using Xunit;

namespace RuBackend.Tests.Harness;

public sealed partial class SubagentGatewayTests
{
    [Theory]
    [InlineData(SubagentRole.Coding)]
    [InlineData(SubagentRole.Review)]
    public void Child_projection_omits_user_questions_and_controls_and_keeps_web_availability(SubagentRole role)
    {
        var tools = AgentToolRuntimeProjection.Select(new(false, true, role)).Select(t => t.ToolId).ToArray();
        Assert.Contains("read", tools);
        Assert.Contains("web_fetch", tools);
        Assert.DoesNotContain("web_search", tools);
        Assert.DoesNotContain("ask_user", tools);
        // v5 children may message the lead or a sibling and list the family; every other
        // agent_* control stays root-only, and a v4-pinned child never sees either tool.
        Assert.Contains("agent_send", tools);
        Assert.Contains("agent_list", tools);
        foreach (var tool in new[] { "agent_spawn", "agent_wait", "agent_cancel", "agent_apply" })
            Assert.DoesNotContain(tool, tools);
        var v4 = AgentToolRuntimeProjection.Select(new(false, true, role, ToolProfile: AgentToolProfiles.Previous))
            .Select(t => t.ToolId).ToArray();
        Assert.DoesNotContain(v4, id => id.StartsWith("agent_", StringComparison.Ordinal));
        var codingTools = new[]
        {
            "write_file", "edit_file", "file_delete", "file_restore",
            "powershell", "run_process", "terminal_read", "terminal_stop",
        };
        foreach (var tool in codingTools)
            Assert.Equal(role == SubagentRole.Coding, tools.Contains(tool));
        Assert.Equal(AgentToolDefinitionCatalog.Get().Where(t => AgentToolProfiles.Includes(AgentToolProfiles.Current, t.ToolId)).Select(t => t.ToolId),
            AgentToolRuntimeProjection.Select(new(true, true, McpEnabled: true, ComputerUseEnabled: true, AdvisorEnabled: true, BrowserEnabled: true, GoalEnabled: true, PresentEnabled: true)).Select(t => t.ToolId));
        // MCP is advertised only while the user declares a server; coding children may use it
        // through the same allowlist and policy ceiling, review children never do.
        Assert.DoesNotContain("mcp", AgentToolRuntimeProjection.Select(new(true, true)).Select(t => t.ToolId));
        Assert.Equal(role == SubagentRole.Coding,
            AgentToolRuntimeProjection.Select(new(true, true, role, McpEnabled: true)).Any(t => t.ToolId == "mcp"));
        // Computer use needs the run's opt-in pin; coding children may use it (ADR 0031 amended).
        Assert.DoesNotContain("computer", AgentToolRuntimeProjection.Select(new(true, true, McpEnabled: true)).Select(t => t.ToolId));
        Assert.Equal(role == SubagentRole.Coding,
            AgentToolRuntimeProjection.Select(new(true, true, role, ComputerUseEnabled: true)).Any(t => t.ToolId == "computer"));
        // The built-in browser needs the run's marker; coding children may use it (ADR 0055 amended).
        Assert.DoesNotContain("browser", AgentToolRuntimeProjection.Select(new(true, true, McpEnabled: true)).Select(t => t.ToolId));
        Assert.Equal(role == SubagentRole.Coding,
            AgentToolRuntimeProjection.Select(new(true, true, role, BrowserEnabled: true)).Any(t => t.ToolId == "browser"));
        // The advisor needs the run's marker; coding children may consult the inherited pin (ADR 0047 amended).
        Assert.DoesNotContain("advisor", AgentToolRuntimeProjection.Select(new(true, true)).Select(t => t.ToolId));
        Assert.Equal(role == SubagentRole.Coding,
            AgentToolRuntimeProjection.Select(new(true, true, role, AdvisorEnabled: true)).Any(t => t.ToolId == "advisor"));
        // The session goal needs the run's marker and stays with the root run (ADR 0069).
        Assert.DoesNotContain("goal", AgentToolRuntimeProjection.Select(new(true, true)).Select(t => t.ToolId));
        Assert.Contains("goal", AgentToolRuntimeProjection.Select(new(true, true, GoalEnabled: true)).Select(t => t.ToolId));
        Assert.DoesNotContain("goal", AgentToolRuntimeProjection.Select(new(true, true, role, GoalEnabled: true)).Select(t => t.ToolId));
        // A deliverable is the root run's to declare (ADR 0070).
        Assert.DoesNotContain("present", AgentToolRuntimeProjection.Select(new(true, true)).Select(t => t.ToolId));
        Assert.DoesNotContain("present", AgentToolRuntimeProjection.Select(new(true, true, role, PresentEnabled: true)).Select(t => t.ToolId));
        // run_code belongs to the current profile and is open to coding children, not review.
        Assert.Equal(role == SubagentRole.Coding, tools.Contains("run_code"));
        Assert.Equal(role == SubagentRole.Coding, tools.Contains("apply_patch"));
        Assert.False(SubagentRoleTools.Includes(role, "agent_spawn"));
        Assert.False(SubagentRoleTools.Includes(role, "agent_apply"));
        Assert.False(SubagentRoleTools.Includes(role, "ask_user"));
        Assert.False(SubagentRoleTools.Includes(role, "goal"));
        Assert.False(SubagentRoleTools.Includes(role, "present"));
        Assert.False(SubagentRoleTools.Includes(role, "future_unknown_tool"));
    }

    [Fact]
    public void Coding_child_inventory_opens_executable_capabilities_and_keeps_controls_root_only()
    {
        var coding = AgentToolRuntimeProjection.Select(new(true, true, SubagentRole.Coding, McpEnabled: true,
                ComputerUseEnabled: true, AdvisorEnabled: true, BrowserEnabled: true, GoalEnabled: true, PresentEnabled: true))
            .Select(t => t.ToolId).ToArray();
        foreach (var tool in new[] { "run_code", "mcp", "computer", "browser", "advisor", "apply_patch", "powershell", "write_file" })
            Assert.Contains(tool, coding);
        foreach (var tool in new[] { "ask_user", "goal", "present", "agent_spawn", "agent_wait", "agent_cancel", "agent_apply" })
            Assert.DoesNotContain(tool, coding);
        Assert.Contains("agent_send", coding);
        Assert.Contains("agent_list", coding);

        var review = AgentToolRuntimeProjection.Select(new(true, true, SubagentRole.Review, McpEnabled: true,
                ComputerUseEnabled: true, AdvisorEnabled: true, BrowserEnabled: true, GoalEnabled: true, PresentEnabled: true))
            .Select(t => t.ToolId).ToArray();
        foreach (var tool in new[] { "run_code", "mcp", "computer", "browser", "advisor", "apply_patch", "powershell", "write_file", "ask_user", "goal", "present" })
            Assert.DoesNotContain(tool, review);
        Assert.Contains("read", review);
        Assert.Contains("agent_send", review);
        Assert.Contains("agent_list", review);
        foreach (var tool in new[] { "agent_spawn", "agent_wait", "agent_cancel", "agent_apply" })
            Assert.DoesNotContain(tool, review);
        // A v4-pinned root keeps its existing inventory (no agent_list); its children keep
        // their old role inventory (no agent_send/agent_list at all).
        var v4Root = AgentToolRuntimeProjection.Select(new(true, true, ToolProfile: AgentToolProfiles.Previous))
            .Select(t => t.ToolId).ToArray();
        Assert.Contains("agent_send", v4Root);
        Assert.DoesNotContain("agent_list", v4Root);
        foreach (var role in new[] { SubagentRole.Coding, SubagentRole.Review })
        {
            var v4Child = AgentToolRuntimeProjection.Select(new(true, true, role, ToolProfile: AgentToolProfiles.Previous))
                .Select(t => t.ToolId).ToArray();
            Assert.DoesNotContain(v4Child, id => id.StartsWith("agent_", StringComparison.Ordinal));
        }
    }

    private sealed class CapabilityCapture(IModelStepRunner inner) : IModelStepRunner
    {
        public string[] Tools { get; private set; } = [];
        public Task<ModelStepResult> RunStepAsync(ModelStepRequest request,
            Func<AssistantDelta, ValueTask> publishDelta, CancellationToken ct)
        {
            Tools = request.PromptContext.Capabilities.Select(c => c.Id).ToArray();
            return inner.RunStepAsync(request, publishDelta, ct);
        }
    }
}
