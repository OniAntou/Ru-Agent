using System.Text.Json;
using System.Text.Json.Nodes;

namespace RuAgent.Protocol;

/// <summary>Schema-based repair feedback only; never authorizes or rewrites a call.</summary>
public sealed record ToolArgumentIssue(string Field, string Expected, string Received, string Signature)
{
    // A missing field needs only its name; the quoting advice is for a present value of the
    // wrong shape. Callers prepend their own repair text and bound the result, so the
    // missing-field case stays short enough to survive intact.
    public string Hint => Received == "missing"
        ? $"Missing required argument {Field}."
        : Received == "a longer string"
            ? $"Invalid argument {Field}: expected {Expected}; received {Received}. "
                + $"Shorten the value or split large content across several smaller calls; one call's arguments, including JSON escaping, must fit {AgentToolArgumentLimits.MaximumArgumentBytes / (1024 * 1024)} MiB."
            : $"Invalid argument {Field}: expected {Expected}; received {Received}. "
                + "Send the exact schema value without added quotes or whitespace; changing the path/content does not repair this field.";
}

public static class ToolArgumentDiagnostics
{
    private static readonly IReadOnlyDictionary<string, JsonObject> Schemas = AgentToolDefinitionCatalog.Get()
        .ToDictionary(tool => tool.ToolId + "/" + tool.ToolVersion, tool => tool.InputSchema);

    public static ToolArgumentIssue? Find(string toolId, string version, JsonElement arguments)
    {
        if (!Schemas.TryGetValue(toolId + "/" + version, out var schema)
            || arguments.ValueKind != JsonValueKind.Object) return null;
        if (schema["required"] is JsonArray required)
            foreach (var name in required.Select(value => value!.GetValue<string>()))
                if (!arguments.TryGetProperty(name, out _)) return Issue(name, "a required field", "missing");
        foreach (var property in schema["properties"]!.AsObject())
        {
            if (!arguments.TryGetProperty(property.Key, out var actual)) continue;
            var definition = property.Value!.AsObject();
            var type = definition["type"]?.GetValue<string>();
            bool matches = type switch
            {
                "string" => actual.ValueKind == JsonValueKind.String,
                "array" => actual.ValueKind == JsonValueKind.Array,
                "object" => actual.ValueKind == JsonValueKind.Object,
                "boolean" => actual.ValueKind is JsonValueKind.True or JsonValueKind.False,
                "integer" => actual.ValueKind == JsonValueKind.Number && actual.TryGetInt64(out _),
                "number" => actual.ValueKind == JsonValueKind.Number,
                _ => true,
            };
            // Type diagnostics never echo arbitrary file content, scripts or paths.
            if (!matches) return Issue(property.Key, type!, actual.ValueKind.ToString());
            if (type == "integer" && actual.TryGetInt64(out var number))
            {
                var low = NumericBound(definition, "minimum");
                var high = NumericBound(definition, "maximum");
                if ((low is { } lowest && number < lowest) || (high is { } highest && number > highest))
                {
                    var expected = (low, high) switch
                    {
                        ({ } from, { } to) => $"an integer from {from} to {to}",
                        ({ } from, null) => $"an integer of at least {from}",
                        (null, { } to) => $"an integer of at most {to}",
                        _ => "an integer in range",
                    };
                    return Issue(property.Key, expected, number.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
            }
            if (actual.ValueKind == JsonValueKind.String && definition["minLength"] is JsonValue minimum
                && minimum.TryGetValue<int>(out var minLength) && actual.GetString()!.Length < minLength)
                return Issue(property.Key, $"a string of at least {minLength} characters", "a shorter string");
            // A too-long text field is the schema's half of the 1 MiB argument transport
            // bound: report it by name so the model shortens or splits instead of getting
            // only a generic rejection. The value itself is never echoed.
            if (actual.ValueKind == JsonValueKind.String && definition["maxLength"] is JsonValue maximum
                && maximum.TryGetValue<int>(out var maxLength) && actual.GetString()!.Length > maxLength)
                return Issue(property.Key, $"a string of at most {maxLength} characters", "a longer string");
            if (definition["enum"] is JsonArray choices
                && !choices.Any(choice => choice!.GetValue<string>() == actual.GetString()))
            {
                var received = JsonSerializer.Serialize(actual.GetString());
                // Only short enum values are useful; cap without exposing scripts.
                if (received.Length > 80) received = "a string longer than 80 characters";
                return Issue(property.Key, choices.ToJsonString(), received);
            }
        }
        return null;

        static long? NumericBound(JsonObject definition, string name)
        {
            if (definition[name] is not JsonValue bound) return null;
            if (bound.TryGetValue<long>(out var value)) return value;
            return bound.TryGetValue<int>(out var small) ? small : null;
        }

        ToolArgumentIssue Issue(string field, string expected, string received) =>
            new(field, expected, received, toolId + "/" + version + ":" + field + ":" + expected + ":" + received);
    }
}
