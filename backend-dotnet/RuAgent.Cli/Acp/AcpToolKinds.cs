using RuAgent.Client;
using RuAgent.Protocol.Harness;

namespace RuAgent.Cli.Acp;

/// <summary>Which activity rows are tool calls on the ACP wire, and their generic kind and title.</summary>
internal static class AcpToolKinds
{
    /// <summary>The ACP tool kind, or null for a row that is not a tool call (thinking, narration, notes).</summary>
    public static string? For(AgentActivityModel activity) => activity.Kind switch
    {
        AgentActivityKind.Explore or AgentActivityKind.Analyze => "read",
        AgentActivityKind.Search => "search",
        AgentActivityKind.Edit => "edit",
        AgentActivityKind.Terminal or AgentActivityKind.Program => "execute",
        AgentActivityKind.Web => "fetch",
        AgentActivityKind.Mcp or AgentActivityKind.Computer or AgentActivityKind.Skill or AgentActivityKind.Advisor
            or AgentActivityKind.Deliverable => "other",
        AgentActivityKind.Status when !string.IsNullOrWhiteSpace(activity.ToolDisplay) => "other",
        _ => null,
    };

    public static string Title(AgentActivityModel activity)
    {
        var name = string.IsNullOrWhiteSpace(activity.ToolDisplay) ? activity.Kind.ToString() : activity.ToolDisplay!;
        var target = activity.RelativePath ?? activity.FileName ?? FirstLine(activity.Detail);
        var title = string.IsNullOrWhiteSpace(target) ? name : $"{name} {target}";
        return title.Length <= 200 ? title : title[..199] + "…";
    }

    private static string? FirstLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var line = text.Split('\n', 2)[0].Trim();
        return line.Length == 0 ? null : line;
    }
}
