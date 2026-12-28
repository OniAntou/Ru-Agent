using RuAgent.Protocol;
using RuAgent.Protocol.Subagents;

namespace RuBackend.Harness.Prompting;

public readonly record struct AgentToolRuntimeAvailability(
    bool WebSearchEnabled,
    bool WebFetchEnabled,
    SubagentRole? ChildRole = null,
    bool McpEnabled = false,
    string ToolProfile = AgentToolProfiles.Current,
    bool ComputerUseEnabled = false,
    bool ProviderWebSearch = false,
    bool AdvisorEnabled = false,
    bool BrowserEnabled = false,
    bool GoalEnabled = false,
    bool PresentEnabled = false);

public static class AgentToolRuntimeProjection
{
    public static IReadOnlyList<AgentToolDefinition> Select(AgentToolRuntimeAvailability availability)
    {
        if (availability.ChildRole is { } role && !Enum.IsDefined(role))
            throw new ArgumentOutOfRangeException(nameof(availability));
        return AgentToolDefinitionCatalog.Get()
            .Where(definition => AgentToolProfiles.Includes(availability.ToolProfile, definition.ToolId))
            .Where(definition => availability.ChildRole is not { } childRole || SubagentRoleTools.Includes(childRole, definition.ToolId, availability.ToolProfile))
            .Where(definition => definition.ToolId switch
            {
                // A run that searches through its provider (ADR 0033) has one search tool:
                // the provider's, which carries the same name.
                "web_search" => availability.WebSearchEnabled && !availability.ProviderWebSearch,
                "web_fetch" => availability.WebFetchEnabled,
                // Advertised only while the user's ~/.ru/mcp.json declares a server.
                "mcp" => availability.McpEnabled,
                // Advertised only for a run that pinned the opt-in with image input (ADR 0031);
                // the role allowlist above decides whether a child receives it.
                "computer" => availability.ComputerUseEnabled,
                // Advertised only for a run that pinned the built-in browser marker (ADR 0055);
                // the role allowlist above decides whether a child receives it.
                "browser" => availability.BrowserEnabled,
                // Advertised only for a run that pinned the advisor marker (ADR 0047); the role
                // allowlist above decides whether a child receives it.
                "advisor" => availability.AdvisorEnabled,
                // Advertised only for a root run that pinned the goal marker (ADR 0069). A child
                // session's goal is not the user's session, so the role allowlist also excludes it.
                "goal" => availability.GoalEnabled && availability.ChildRole is null,
                // A deliverable is the root run's to declare (ADR 0070); a child workspace is private.
                "present" => availability.PresentEnabled && availability.ChildRole is null,
                _ => true,
            })
            .ToArray();
    }
}
