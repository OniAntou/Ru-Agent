using System.Text.Json.Nodes;
using Xunit;

namespace RuAgent.Protocol.Tests;

public sealed class CodingToolContractTests
{
    [Theory]
    [InlineData("write_file", "path", "content")]
    [InlineData("edit_file", "path", "edits")]
    [InlineData("powershell", "script", null)]
    [InlineData("run_process", "executable", null)]
    [InlineData("terminal_read", "execution_id", null)]
    [InlineData("terminal_stop", "execution_id", null)]
    public void Simple_tools_express_required_arguments_without_mode_or_op(string id, string first, string? second)
    {
        var definition = Assert.IsType<AgentToolDefinition>(AgentToolDefinitionCatalog.Find(id, "1.0.0"));
        var required = definition.InputSchema["required"]!.AsArray().Select(value => value!.GetValue<string>()).ToArray();
        Assert.Contains(first, required);
        if (second is not null) Assert.Contains(second, required);
        Assert.DoesNotContain("op", required);
        Assert.DoesNotContain("mode", required);
    }

    [Fact]
    public void Windows_command_surface_cannot_choose_a_different_mode()
    {
        var args = CodingToolArguments.ToAdapterArguments("powershell", new JsonObject { ["script"] = "dotnet test" });
        Assert.Equal("shell", args["mode"]!.GetValue<string>());
        Assert.Equal("powershell", args["shell"]!.GetValue<string>());
        Assert.Throws<ArgumentException>(() => CodingToolArguments.ToAdapterArguments("powershell",
            new JsonObject { ["script"] = "dotnet test", ["mode"] = "run" }));
    }

    [Fact]
    public void Profiles_require_an_explicit_supported_pin_and_retired_tools_are_absent()
    {
        Assert.Equal("tool_profile_required", Assert.Throws<AgentProtocolException>(() => AgentToolProfiles.ReadPin(new JsonObject())).Code);
        Assert.Throws<AgentProtocolException>(() => AgentToolProfiles.ReadPin(new JsonObject { [AgentToolProfiles.PinField] = "unknown" }));
        Assert.Throws<AgentProtocolException>(() => AgentToolProfiles.ReadPin(new JsonObject { [AgentToolProfiles.PinField] = "legacy_v1" }));
        foreach (var tool in new[] { "write", "edit", "bash" }) Assert.Null(AgentToolDefinitionCatalog.Find(tool, "1.0.0"));
        Assert.False(AgentToolProfiles.Includes(AgentToolProfiles.Minimal, "write"));
        Assert.True(AgentToolProfiles.Includes(AgentToolProfiles.Minimal, "write_file"));
        Assert.False(AgentToolProfiles.Includes(AgentToolProfiles.Minimal, "bash"));
        Assert.True(AgentToolProfiles.Includes(AgentToolProfiles.Minimal, "powershell"));
        foreach (var profile in new[] { AgentToolProfiles.Minimal, AgentToolProfiles.Current })
            Assert.False(AgentToolProfiles.Includes(profile, "future_catalog_tool"));
        Assert.False(AgentToolProfiles.Includes(AgentToolProfiles.Minimal, "run_code"));
        Assert.False(AgentToolProfiles.Includes(AgentToolProfiles.Minimal, "apply_patch"));
        Assert.Equal(AgentToolProfiles.Minimal, AgentToolProfiles.ForNewRun("coding_v2"));
    }

    [Fact]
    public void The_default_profile_carries_every_editing_tool_and_programs()
    {
        // ADR 0043: one default inventory instead of opt-in patch/program experiments.
        Assert.Equal(AgentToolProfiles.Current, AgentToolProfiles.ForNewRun());
        foreach (var tool in new[] { "write_file", "edit_file", "apply_patch", "run_code", "powershell", "run_process" })
            Assert.True(AgentToolProfiles.Includes(AgentToolProfiles.Current, tool), tool);
        var current = AgentToolDefinitionCatalog.Get().Count(tool => AgentToolProfiles.Includes(AgentToolProfiles.Current, tool.ToolId));
        Assert.Equal(AgentToolDefinitionCatalog.Get().Count, current);
    }

    [Theory]
    [InlineData("patch_v2")]
    [InlineData("coding_code_v1")]
    public void Retired_experiment_profiles_fail_closed_without_substitution(string retired)
    {
        var pin = new JsonObject { [AgentToolProfiles.PinField] = retired };
        Assert.Equal("tool_profile_invalid", Assert.Throws<AgentProtocolException>(() => AgentToolProfiles.ReadPin(pin)).Code);
        Assert.Null(AgentToolProfiles.ReadSupportedLabel(pin));
        Assert.Throws<AgentProtocolException>(() => AgentToolProfiles.ForNewRun(retired));
    }

    [Fact]
    public void Removed_semantic_profile_is_rejected_without_substitution()
    {
        var pin = new JsonObject { [AgentToolProfiles.PinField] = "coding_semantic_v1" };
        Assert.Equal("tool_profile_invalid", Assert.Throws<AgentProtocolException>(() => AgentToolProfiles.ReadPin(pin)).Message);
        Assert.Null(AgentToolProfiles.ReadSupportedLabel(pin));
        Assert.Throws<AgentProtocolException>(() => AgentToolProfiles.ForNewRun("coding_semantic_v1"));
        Assert.Equal(AgentToolProfiles.Current, AgentToolProfiles.ForNewRun());
        Assert.DoesNotContain(AgentToolDefinitionCatalog.Get(), tool => tool.ToolId == "code_intelligence");
    }

    [Fact]
    public void Collaboration_tools_are_versioned_so_v4_pins_never_see_agent_list()
    {
        Assert.Equal("coding_v5", AgentToolProfiles.Current);
        Assert.Equal("coding_v4", AgentToolProfiles.Previous);
        Assert.Equal("coding_v2", AgentToolProfiles.Minimal);
        foreach (var pin in new[] { "coding_v2", "coding_v3", "coding_v4", "coding_v5" })
        {
            var options = new JsonObject { [AgentToolProfiles.PinField] = pin };
            Assert.Equal(pin, AgentToolProfiles.ReadPin(options));
            Assert.Equal(pin, AgentToolProfiles.ReadSupportedLabel(options));
        }
        // v4 already had the team board and send, but not the new list tool.
        Assert.True(AgentToolProfiles.Includes(AgentToolProfiles.Previous, "team_task_create"));
        Assert.True(AgentToolProfiles.Includes(AgentToolProfiles.Previous, "agent_send"));
        Assert.False(AgentToolProfiles.Includes(AgentToolProfiles.Previous, "agent_list"));
        // v3 predates the task board and the list tool.
        Assert.True(AgentToolProfiles.Includes(AgentToolProfiles.LegacyV3, "run_code"));
        Assert.False(AgentToolProfiles.Includes(AgentToolProfiles.LegacyV3, "team_task_create"));
        Assert.False(AgentToolProfiles.Includes(AgentToolProfiles.LegacyV3, "agent_list"));
        Assert.False(AgentToolProfiles.Includes(AgentToolProfiles.Minimal, "agent_list"));
        Assert.True(AgentToolProfiles.Includes(AgentToolProfiles.Current, "agent_list"));
        Assert.DoesNotContain(AgentToolDefinitionCatalog.Get()
            .Where(tool => AgentToolProfiles.Includes(AgentToolProfiles.Previous, tool.ToolId)), tool => tool.ToolId == "agent_list");
    }
}
