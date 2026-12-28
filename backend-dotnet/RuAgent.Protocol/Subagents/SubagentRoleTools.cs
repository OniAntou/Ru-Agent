namespace RuAgent.Protocol.Subagents;

/// <summary>Role eligibility only; advertised tools still require Broker policy and run-bound authorization.</summary>
public static class SubagentRoleTools
{
    /// <summary>
    /// Role eligibility only; profile and advertisement still gate what a run sees.
    /// Defaults to the current profile (v5 lets children message the lead or a sibling and
    /// list the family); a v4-pinned child never sees those collaboration tools because the
    /// prompt projection passes its pinned profile explicitly.
    /// </summary>
    public static bool Includes(SubagentRole role, string toolId) => Includes(role, toolId, AgentToolProfiles.Current);

    public static bool Includes(SubagentRole role, string toolId, string profile)
    {
        if (toolId is "agent_send" or "agent_list")
            return profile == AgentToolProfiles.Current && role is SubagentRole.Coding or SubagentRole.Review;
        return role switch
    {
        SubagentRole.Review => toolId is "read" or "read_file" or "list" or "help" or "grep" or "glob"
            or "web_search" or "web_fetch" or "skill" or "todo_write"
            or "team_task_create" or "team_task_list" or "team_task_get" or "team_task_update",
        SubagentRole.Coding => toolId is "read" or "read_file" or "list" or "help" or "grep" or "glob"
            or "web_search" or "web_fetch" or "skill" or "todo_write" or "write_file" or "edit_file" or "file_delete" or "file_restore"
            or "powershell" or "run_process" or "terminal_read" or "terminal_stop" or "apply_patch"
            // Coding children execute the root's file/network/desktop/browser/program/advisor
            // capabilities through the same Broker policy ceiling. Delegation controls stay
            // root-only (also denied by the agent_* depth guard), ask_user stays root-only,
            // and goal/present remain root-only because they describe the user's session.
            or "run_code" or "mcp" or "computer" or "browser" or "advisor"
            or "team_task_create" or "team_task_list" or "team_task_get" or "team_task_update",
        _ => false,
    };
    }
}
