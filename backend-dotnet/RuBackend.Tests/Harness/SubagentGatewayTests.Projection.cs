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
        Assert.DoesNotContain(tools, id => id.StartsWith("agent_", StringComparison.Ordinal));
        var codingTools = new[]
        {
            "write_file", "edit_file", "file_delete", "file_restore",
            "powershell", "run_process", "terminal_read", "terminal_stop",
        };
        foreach (var tool in codingTools)
            Assert.Equal(role == SubagentRole.Coding, tools.Contains(tool));
        Assert.Equal(AgentToolDefinitionCatalog.Get().Where(t => AgentToolProfiles.Includes(AgentToolProfiles.Current, t.ToolId)).Select(t => t.ToolId),
            AgentToolRuntimeProjection.Select(new(true, true, McpEnabled: true, ComputerUseEnabled: true, AdvisorEnabled: true, BrowserEnabled: true, GoalEnabled: true, PresentEnabled: true)).Select(t => t.ToolId));
        // MCP is advertised only while the user declares a server, and never to a child.
        Assert.DoesNotContain("mcp", AgentToolRuntimeProjection.Select(new(true, true)).Select(t => t.ToolId));
        Assert.DoesNotContain("mcp", AgentToolRuntimeProjection.Select(new(true, true, role, McpEnabled: true)).Select(t => t.ToolId));
        // Computer use needs the run's opt-in pin and never reaches a child (ADR 0031).
        Assert.DoesNotContain("computer", AgentToolRuntimeProjection.Select(new(true, true, McpEnabled: true)).Select(t => t.ToolId));
        Assert.DoesNotContain("computer", AgentToolRuntimeProjection.Select(new(true, true, role, ComputerUseEnabled: true)).Select(t => t.ToolId));
        // The built-in browser needs the run's marker and never reaches a child (ADR 0055).
        Assert.DoesNotContain("browser", AgentToolRuntimeProjection.Select(new(true, true, McpEnabled: true)).Select(t => t.ToolId));
        Assert.DoesNotContain("browser", AgentToolRuntimeProjection.Select(new(true, true, role, BrowserEnabled: true)).Select(t => t.ToolId));
        // The advisor needs the run's marker and never reaches a child (ADR 0047).
        Assert.DoesNotContain("advisor", AgentToolRuntimeProjection.Select(new(true, true, role, AdvisorEnabled: true)).Select(t => t.ToolId));
        // The session goal needs the run's marker and stays with the root run (ADR 0069).
        Assert.DoesNotContain("goal", AgentToolRuntimeProjection.Select(new(true, true)).Select(t => t.ToolId));
        Assert.Contains("goal", AgentToolRuntimeProjection.Select(new(true, true, GoalEnabled: true)).Select(t => t.ToolId));
        Assert.DoesNotContain("goal", AgentToolRuntimeProjection.Select(new(true, true, role, GoalEnabled: true)).Select(t => t.ToolId));
        // A deliverable is the root run's to declare (ADR 0070).
        Assert.DoesNotContain("present", AgentToolRuntimeProjection.Select(new(true, true)).Select(t => t.ToolId));
        Assert.DoesNotContain("present", AgentToolRuntimeProjection.Select(new(true, true, role, PresentEnabled: true)).Select(t => t.ToolId));
        Assert.False(SubagentRoleTools.Includes(role, "agent_spawn"));
        Assert.False(SubagentRoleTools.Includes(role, "future_unknown_tool"));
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
