using System.Text.Json.Nodes;
using RuAgent.Protocol.Tools;

namespace RuAgent.Protocol.Subagents;

/// <summary>
/// Model-facing shared task board tools (level 2). They are coordination metadata; task state
/// never grants execution authority, approval or verification evidence. Coding and review
/// children may use them; delegation/apply controls stay root-only.
/// </summary>
public static class TeamTaskToolDefinitions
{
    public static IReadOnlyList<AgentToolDefinition> Get() => Array.AsReadOnly(
        AgentToolDescriptorTable.TeamTasks.Select(row => row.ToDefinition()).ToArray());

    internal static JsonObject CreateSchema() => Object(["subject"],
        ("subject", Text(SubagentTaskLimits.MaxSubjectChars)),
        ("description", Text(SubagentTaskLimits.MaxDescriptionChars, 0)),
        ("blocked_by", TaskIds()),
        ("write_scopes", Scopes()),
        ("required_access", new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("any", "workspace_write") }));

    internal static JsonObject ListSchema() => Object([],
        ("status", new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("pending", "in_progress", "completed") }),
        ("owner", Text(128)),
        ("unowned", new JsonObject { ["type"] = "boolean" }),
        ("ready", new JsonObject { ["type"] = "boolean" }),
        ("cursor", Integer(0, 1_000_000)),
        ("limit", Integer(1, 100)));

    internal static JsonObject GetSchema() => Object(["task_id"], ("task_id", TaskId()));

    internal static JsonObject UpdateSchema() => Object(["task_id", "expected_revision", "change"],
        ("task_id", TaskId()),
        ("expected_revision", Integer(1, long.MaxValue)),
        ("change", new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("claim", "release", "edit", "set_dependencies", "complete", "reopen", "reassign", "delete") }),
        ("subject", Text(SubagentTaskLimits.MaxSubjectChars)),
        ("description", Text(SubagentTaskLimits.MaxDescriptionChars, 0)),
        ("blocked_by", TaskIds()),
        ("write_scopes", Scopes()),
        // Reassign to null unassigns the task (Lead-only); omission has the same store effect.
        ("owner", NullableText(128)));

    private static JsonObject TaskId() => new() { ["type"] = "string", ["pattern"] = "^task-[1-9][0-9]{0,8}$" };

    private static JsonObject TaskIds() => new()
    {
        ["type"] = "array", ["maxItems"] = SubagentTaskLimits.MaxDependencies,
        ["items"] = TaskId(),
    };

    private static JsonObject Scopes() => new()
    {
        ["type"] = "array", ["maxItems"] = SubagentTaskLimits.MaxWriteScopes,
        ["items"] = new JsonObject { ["type"] = "string", ["maxLength"] = SubagentTaskLimits.MaxScopeChars },
    };

    private static JsonObject NullableText(int maximum) => new()
    {
        ["type"] = new JsonArray("string", "null"),
        ["minLength"] = 1,
        ["maxLength"] = maximum,
    };

    private static JsonObject Text(int maximum, int minimum = 1) =>
        new() { ["type"] = "string", ["minLength"] = minimum, ["maxLength"] = maximum };

    private static JsonObject Integer(long minimum, long maximum) =>
        new() { ["type"] = "integer", ["minimum"] = minimum, ["maximum"] = maximum };

    private static JsonObject Object(string[] required, params (string Name, JsonObject Schema)[] properties)
    {
        var fields = new JsonObject();
        foreach (var property in properties) fields.Add(property.Name, property.Schema);
        return new JsonObject { ["type"] = "object", ["additionalProperties"] = false,
            ["required"] = new JsonArray(required.Select(s => (JsonNode?)JsonValue.Create(s)).ToArray()), ["properties"] = fields };
    }
}
