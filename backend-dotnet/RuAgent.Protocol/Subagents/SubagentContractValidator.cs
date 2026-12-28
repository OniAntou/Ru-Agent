using System.Text;
using System.Text.Json;

namespace RuAgent.Protocol.Subagents;

/// <summary>Wire validation only; ownership, role and policy require Broker authority.</summary>
public static class SubagentContractValidator
{
    private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);

    public static bool IsControlTool(string toolId) => toolId is "agent_spawn" or "agent_send" or "agent_wait" or "agent_cancel" or "agent_list";

    public static bool IsTeamTaskTool(string toolId) =>
        toolId is SubagentTaskLimits.CreateTool or SubagentTaskLimits.ListTool
            or SubagentTaskLimits.GetTool or SubagentTaskLimits.UpdateTool;

    public static bool ValidateTeamTask(string toolId, JsonElement arguments)
    {
        try { return ValidateTeamTaskCore(toolId, arguments); }
        catch (Exception error) when (error is InvalidOperationException or EncoderFallbackException)
        { return false; }
    }

    private static bool ValidateTeamTaskCore(string toolId, JsonElement arguments)
    {
        if (arguments.ValueKind != JsonValueKind.Object) return false;
        string[] fields = toolId switch
        {
            SubagentTaskLimits.CreateTool => ["subject", "description", "blocked_by", "write_scopes", "required_access"],
            SubagentTaskLimits.ListTool => ["status", "owner", "unowned", "ready", "cursor", "limit"],
            SubagentTaskLimits.GetTool => ["task_id"],
            SubagentTaskLimits.UpdateTool => ["task_id", "expected_revision", "change", "subject", "description", "blocked_by", "write_scopes", "owner"],
            _ => [],
        };
        if (fields.Length == 0) return false;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in arguments.EnumerateObject())
            if (!fields.Contains(field.Name, StringComparer.Ordinal) || !seen.Add(field.Name)) return false;
        return toolId switch
        {
            SubagentTaskLimits.CreateTool =>
                Text(arguments, "subject", SubagentTaskLimits.MaxSubjectChars, out _)
                && OptionalDescription(arguments)
                && OptionalTaskIds(arguments, "blocked_by")
                && OptionalScopes(arguments, "write_scopes")
                && OptionalEnum(arguments, "required_access", "any", "workspace_write"),
            SubagentTaskLimits.ListTool =>
                OptionalEnum(arguments, "status", "pending", "in_progress", "completed")
                && OptionalText(arguments, "owner", 128)
                && OptionalBool(arguments, "unowned") && OptionalBool(arguments, "ready")
                && OptionalInteger(arguments, "cursor", 0, 1_000_000)
                && OptionalInteger(arguments, "limit", 1, 100)
                && !(arguments.TryGetProperty("owner", out _) && arguments.TryGetProperty("unowned", out _)),
            SubagentTaskLimits.GetTool => arguments.TryGetProperty("task_id", out var id)
                && id.ValueKind == JsonValueKind.String && SubagentTaskRules.IsValidTaskId(id.GetString()),
            SubagentTaskLimits.UpdateTool => arguments.TryGetProperty("task_id", out var updateId)
                && updateId.ValueKind == JsonValueKind.String && SubagentTaskRules.IsValidTaskId(updateId.GetString())
                && arguments.TryGetProperty("expected_revision", out var revision) && revision.ValueKind == JsonValueKind.Number
                && revision.TryGetInt64(out var expected) && expected >= 1
                && arguments.TryGetProperty("change", out var change) && change.ValueKind == JsonValueKind.String
                && change.GetString() is "claim" or "release" or "edit" or "set_dependencies" or "complete" or "reopen" or "reassign" or "delete"
                && OptionalText(arguments, "subject", SubagentTaskLimits.MaxSubjectChars)
                && OptionalDescription(arguments)
                && OptionalTaskIds(arguments, "blocked_by")
                && OptionalScopes(arguments, "write_scopes")
                && OptionalNullableText(arguments, "owner", 128),
            _ => false,
        };
    }

    private static bool OptionalText(JsonElement arguments, string name, int maximum) =>
        !arguments.TryGetProperty(name, out _) || Text(arguments, name, maximum, out _);

    // Reassign accepts explicit JSON null to unassign; every other optional text stays string-only.
    private static bool OptionalNullableText(JsonElement arguments, string name, int maximum)
    {
        if (!arguments.TryGetProperty(name, out var value)) return true;
        return value.ValueKind == JsonValueKind.Null || Text(arguments, name, maximum, out _);
    }

    private static bool OptionalDescription(JsonElement arguments)
    {
        if (!arguments.TryGetProperty("description", out var value)) return true;
        return value.ValueKind == JsonValueKind.String
            && value.GetString()!.Length <= SubagentTaskLimits.MaxDescriptionChars
            && StrictUtf8.GetByteCount(value.GetString()!) >= 0;
    }

    private static bool OptionalBool(JsonElement arguments, string name) =>
        !arguments.TryGetProperty(name, out var value) || value.ValueKind is JsonValueKind.True or JsonValueKind.False;

    private static bool OptionalInteger(JsonElement arguments, string name, long minimum, long maximum) =>
        !arguments.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Number
            && value.TryGetInt64(out var parsed) && parsed >= minimum && parsed <= maximum;

    private static bool OptionalEnum(JsonElement arguments, string name, params string[] values) =>
        !arguments.TryGetProperty(name, out var value)
        || value.ValueKind == JsonValueKind.String && values.Contains(value.GetString(), StringComparer.Ordinal);

    private static bool OptionalTaskIds(JsonElement arguments, string name)
    {
        if (!arguments.TryGetProperty(name, out var value)) return true;
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() > SubagentTaskLimits.MaxDependencies) return false;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in value.EnumerateArray())
            if (item.ValueKind != JsonValueKind.String || !SubagentTaskRules.IsValidTaskId(item.GetString()) || !seen.Add(item.GetString()!)) return false;
        return true;
    }

    private static bool OptionalScopes(JsonElement arguments, string name)
    {
        if (!arguments.TryGetProperty(name, out var value)) return true;
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() > SubagentTaskLimits.MaxWriteScopes) return false;
        foreach (var item in value.EnumerateArray())
            if (item.ValueKind != JsonValueKind.String || SubagentTaskRules.NormalizeWriteScope(item.GetString()) is null) return false;
        return true;
    }

    public static SubagentValidationResult Validate(string toolId, JsonElement arguments)
    {
        try
        {
            return ValidateCore(toolId, arguments)
                ? SubagentValidationResult.Valid : SubagentValidationResult.Invalid;
        }
        catch (Exception error) when (error is InvalidOperationException or EncoderFallbackException)
        {
            return SubagentValidationResult.Invalid;
        }
    }

    private static bool ValidateCore(string toolId, JsonElement arguments)
    {
        if (arguments.ValueKind != JsonValueKind.Object) return false;
        string[] fields = toolId switch
        {
            "agent_spawn" => ["role", "task", "context", "model", "provider_id", "profile", "workspace", "name", "detached", "detached_request"],
            "agent_send" => ["agent_id", "message"],
            "agent_wait" => ["agent_ids", "timeout_ms"],
            "agent_cancel" => ["agent_id"],
            "agent_apply" => ["agent_id", "result_version"],
            "agent_list" => ["cursor", "limit"],
            _ => [],
        };
        if (fields.Length == 0) return false;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in arguments.EnumerateObject())
            if (!fields.Contains(field.Name, StringComparer.Ordinal) || !seen.Add(field.Name)) return false;

        return toolId switch
        {
            // role is no longer advertised: one general child exists (the preset decides whether it
            // may write). A legacy value is still accepted so persisted spawns stay readable.
            "agent_spawn" => (!arguments.TryGetProperty("role", out _) || Text(arguments, "role", 6, out var role) && role is "coding" or "review")
                && Text(arguments, "task", SubagentLimits.MaxTaskCharacters, out _)
                && (!arguments.TryGetProperty("context", out var context)
                    || context.ValueKind == JsonValueKind.String
                    && StrictUtf8.GetByteCount(context.GetString()!) <= SubagentLimits.MaxContextBytes)
                && (!arguments.TryGetProperty("model", out _) || Text(arguments, "model", 256, out _))
                && (!arguments.TryGetProperty("provider_id", out _) || Text(arguments, "provider_id", 128, out _) && Text(arguments, "model", 256, out _))
                && (!arguments.TryGetProperty("profile", out _)
                    || Text(arguments, "profile", 32, out var profile) && IsValidProfileId(profile))
                && (!arguments.TryGetProperty("workspace", out var workspace)
                    || Text(arguments, "workspace", 16, out var workspaceValue) && workspaceValue is "private" or "shared")
                && (!arguments.TryGetProperty("name", out var name)
                    || Text(arguments, "name", SubagentNames.MaxCharacters, out var nameValue) && SubagentNames.IsValid(nameValue))
                && Detached(arguments),
            "agent_send" => AgentId(arguments) && Text(arguments, "message", SubagentLimits.MaxTaskCharacters, out _),
            "agent_wait" => Wait(arguments),
            "agent_cancel" => AgentId(arguments),
            "agent_apply" => AgentId(arguments)
                && arguments.TryGetProperty("result_version", out var version)
                && version.ValueKind == JsonValueKind.Number && version.TryGetInt64(out var number) && number is >= 1 and <= SubagentLimits.MaxAttempts,
            "agent_list" => OptionalInteger(arguments, "cursor", 0, 1_000_000)
                && OptionalInteger(arguments, "limit", 1, 50),
            _ => false,
        };
    }

    public static bool IsValidId(string? id) => id is { Length: > 0 and <= 128 }
        && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');

    public static bool IsValidProfileId(string? id) => id is { Length: > 0 and <= 32 }
        && char.IsAsciiLetterOrDigit(id[0])
        && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');

    // Legacy opt-in shape, no longer advertised: persisted spawns that carried it stay valid.
    // detached=true came with the user's words; detached_request never travelled without it.
    private static bool Detached(JsonElement arguments)
    {
        var hasFlag = arguments.TryGetProperty("detached", out var flag);
        if (hasFlag && flag.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return false;
        var detached = hasFlag && flag.ValueKind == JsonValueKind.True;
        var hasRequest = arguments.TryGetProperty("detached_request", out _);
        if (!detached) return !hasRequest;
        return hasRequest && Text(arguments, "detached_request", SubagentLimits.MaxDetachedRequestCharacters, out _);
    }

    private static bool AgentId(JsonElement arguments) =>
        Text(arguments, "agent_id", 128, out var id) && IsValidId(id);

    private static bool Text(JsonElement arguments, string key, int maximum, out string? text)
    {
        text = null;
        if (!arguments.TryGetProperty(key, out var value) || value.ValueKind != JsonValueKind.String) return false;
        text = value.GetString();
        if (string.IsNullOrWhiteSpace(text) || text.Length > maximum) return false;
        _ = StrictUtf8.GetByteCount(text);
        return true;
    }

    private static bool Wait(JsonElement arguments)
    {
        if (!arguments.TryGetProperty("agent_ids", out var ids) || ids.ValueKind != JsonValueKind.Array
            || ids.GetArrayLength() < 1) return false;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in ids.EnumerateArray())
        {
            if (id.ValueKind != JsonValueKind.String || !IsValidId(id.GetString()) || !seen.Add(id.GetString()!)) return false;
        }
        return !arguments.TryGetProperty("timeout_ms", out var timeout)
            || timeout.ValueKind == JsonValueKind.Number && timeout.TryGetInt32(out var milliseconds)
                && milliseconds is >= 0 and <= SubagentLimits.MaxWaitMilliseconds;
    }
}
