using System.Text.Json.Nodes;
using RuAgent.Protocol.Subagents;

namespace RuAgent.Protocol;

public static class AgentToolProfiles
{
    /// <summary>Earlier default, kept so runs already pinned to it continue.</summary>
    public const string Minimal = "coding_v2";
    /// <summary>
    /// The single default since ADR 0043: coding_v2 plus apply_patch and run_code.
    /// Level-2 collaboration built on it: coding_v4 added the shared team task tools;
    /// coding_v5 adds agent_list and lets children message the lead or a sibling.
    /// </summary>
    public const string Current = "coding_v5";
    /// <summary>Earlier default, kept so runs pinned to it continue without agent_list or child-to-lead messaging.</summary>
    public const string Previous = "coding_v4";
    /// <summary>Pre-team-tools default, kept pinned runs working without the task board or collaboration tools.</summary>
    public const string LegacyV3 = "coding_v3";
    public const string PinField = "ru_tool_profile";

    // A versioned profile is an explicit inventory: future catalog additions must
    // not silently appear in an already-pinned run after an application update.
    // advisor is in the inventory but, like computer, browser, goal and present, is advertised only to a
    // run that pinned its marker (ADR 0047, ADR 0055, ADR 0069, ADR 0070), so runs pinned before it never see it.
    private static readonly IReadOnlySet<string> Common = new HashSet<string>(
        ["read", "list", "help", "todo_write", "grep", "glob", "web_search", "web_fetch", "skill", "ask_user", "advisor", "mcp", "computer", "browser", "goal", "present",
         "agent_spawn", "agent_send", "agent_wait", "agent_cancel", "agent_apply", "agent_list",
         SubagentTaskLimits.CreateTool, SubagentTaskLimits.ListTool, SubagentTaskLimits.GetTool, SubagentTaskLimits.UpdateTool], StringComparer.Ordinal);
    private static readonly IReadOnlySet<string> Coding = new HashSet<string>(
        ["read_file", "write_file", "edit_file", "file_delete", "file_restore", "powershell", "run_process", "terminal_read", "terminal_stop"], StringComparer.Ordinal);

    public static string ReadPin(JsonObject options)
    {
        if (!options.ContainsKey(PinField)) throw new AgentProtocolException("tool_profile_required");
        if (options[PinField] is JsonValue value && value.TryGetValue<string>(out var profile)
            && profile is Minimal or LegacyV3 or Previous or Current) return profile;
        throw new AgentProtocolException("tool_profile_invalid");
    }

    // Querying an unsupported historical record must not create executable
    // metadata or invent a replacement pin. Execution always uses ReadPin.
    public static string? ReadSupportedLabel(JsonObject options) =>
        options[PinField] is JsonValue value && value.TryGetValue<string>(out var profile)
            && profile is Minimal or LegacyV3 or Previous or Current ? profile : null;

    public static bool Includes(string profile, string toolId) => profile switch
    {
        Minimal => (Common.Contains(toolId) && !IsTeamTask(toolId) && toolId != "agent_list") || Coding.Contains(toolId),
        LegacyV3 => (Common.Contains(toolId) && !IsTeamTask(toolId) && toolId != "agent_list") || Coding.Contains(toolId) || toolId is "run_code" or "apply_patch",
        Previous => (Common.Contains(toolId) && toolId != "agent_list") || Coding.Contains(toolId) || toolId is "run_code" or "apply_patch",
        Current => Common.Contains(toolId) || Coding.Contains(toolId) || toolId is "run_code" or "apply_patch",
        _ => throw new AgentProtocolException("tool_profile_invalid"),
    };

    private static bool IsTeamTask(string toolId) => toolId.StartsWith("team_task_", StringComparison.Ordinal);

    public static string ForNewRun(string? configured = null)
    {
        if (configured is not null)
            return ReadPin(new JsonObject { [PinField] = configured });
        // One inventory for every model; a model-name guess is not quality evidence.
        return Current;
    }
}
