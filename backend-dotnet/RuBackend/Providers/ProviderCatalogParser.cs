using System.Text.Json;
using System.Text.Json.Nodes;

namespace RuBackend.Providers;

/// <summary>Parses provider-owned metadata; never infers effort from a model name.</summary>
public static class ProviderCatalogParser
{
    private static readonly HashSet<string> Efforts = ["none", "minimal", "low", "medium", "high", "xhigh", "max"];

    public static IReadOnlyList<CatalogModel> Parse(string backend, string json) => Parse(backend, json, skipInvalidEntries: false);

    /// <summary>
    /// Parses a custom provider's discovery response (ADR 0034). Entries without a
    /// usable id are skipped rather than failing the list, since the user picks
    /// from the result instead of running against it; the envelope still has to
    /// be a <c>data</c> array.
    /// </summary>
    public static IReadOnlyList<CatalogModel> ParseDiscovery(string json) => Parse("custom discovery", json, skipInvalidEntries: true);

    private static IReadOnlyList<CatalogModel> Parse(string backend, string json, bool skipInvalidEntries)
    {
        if (backend == ChatGptPlan.ChatGptPlan.Backend) return ParseChatGptPlan(json);
        try
        {
            var root = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { MaxDepth = 32 });
            if (root?["data"] is not JsonArray data || data.Count > 5000) throw new JsonException();
            var result = new List<CatalogModel>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var alias = backend switch
            {
                "OpenAI" => "openai",
                "Anthropic" => "anthropic",
                _ => null,
            };
            foreach (var node in data)
            {
                if (node is not JsonObject item || Text(item["id"]) is not { } id
                    || id.Length is 0 or > 256 || id.Any(char.IsControl))
                {
                    if (skipInvalidEntries) continue;
                    throw new JsonException();
                }
                if (!seen.Add(id)) continue;
                int? contextLength = null;
                if (item["context_length"] is JsonValue ctxVal && ctxVal.TryGetValue<int>(out var cl) && cl > 0)
                {
                    contextLength = cl;
                }
                else if (item["max_model_len"] is JsonValue servedVal && servedVal.TryGetValue<int>(out var served) && served > 0)
                {
                    // vLLM publishes the length it actually serves under this name.
                    contextLength = served;
                }
                else if (item["top_provider"] is JsonObject topProv && topProv["context_length"] is JsonValue topCtx && topCtx.TryGetValue<int>(out var tcl) && tcl > 0)
                {
                    contextLength = tcl;
                }
                if (alias is not null && ProviderCapabilityRegistry.TryGet(alias, id, out var capability))
                {
                    result.Add(new(id, true, capability.Protocol, new("levels", capability.ReasoningOptions.Keys.ToArray())) { WireOptions = capability.ReasoningOptions, ContextLength = contextLength });
                    continue;
                }
                if (alias is not null)
                {
                    result.Add(new(id, false, alias == "openai" ? "openai_responses" : "anthropic_messages", new("unsupported", [])) { ContextLength = contextLength });
                    continue;
                }
                var protocol = Text(item["protocol"]) ?? "chat_completions";
                if (protocol.Length is 0 or > 64 || protocol.Any(char.IsControl)) throw new JsonException();
                var supported = protocol == "chat_completions";
                var options = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
                if (item["supported_parameters"] is JsonArray parameters
                    && parameters.Any(p => Text(p) == "reasoning_effort")
                    && item["reasoning_efforts"] is JsonArray levels)
                {
                    foreach (var value in levels.Take(16))
                    {
                        if (Text(value) is { } effort && Efforts.Contains(effort))
                            options.TryAdd(effort, new JsonObject { ["reasoning_effort"] = effort });
                    }
                }
                var state = options.Count > 0 ? "levels" : "unknown";
                if (options.Count > 0 && options.Keys.All(key => key is "enabled" or "disabled")) state = "toggle";
                if (item["reasoning"] is JsonValue flag && flag.TryGetValue<bool>(out var enabled) && !enabled)
                {
                    state = "unsupported";
                    options.Clear();
                }
                if (!supported) { options.Clear(); state = "unsupported"; }
                // Every Ru request declares tools. OpenRouter publishes which models accept
                // them, so one that does not is offered as unsupported instead of failing a run.
                var takesTools = backend != "models.dev:" + ProviderOverrides.OpenRouterId
                    || item["supported_parameters"] is not JsonArray accepted
                    || accepted.Any(p => Text(p) == "tools");
                result.Add(new(id, supported && takesTools, protocol, new(state, options.Keys.ToArray())) { WireOptions = options, ContextLength = contextLength });
            }
            return result;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            throw new ProviderCatalogException("catalog_malformed");
        }
    }

    /// <summary>
    /// The plan's model list (ADR 0060): <c>models[]</c> entries named by <c>slug</c>, of
    /// which only those with <c>visibility</c> "list" are offered. Reasoning levels and the
    /// context window are read only when the entry publishes them.
    /// </summary>
    private static IReadOnlyList<CatalogModel> ParseChatGptPlan(string json)
    {
        try
        {
            var root = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { MaxDepth = 32 });
            if (root?["models"] is not JsonArray models || models.Count > 5000) throw new JsonException();
            var result = new List<CatalogModel>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in models.OfType<JsonObject>())
            {
                if (Text(item["visibility"]) != "list"
                    || Text(item["slug"]) is not { Length: > 0 and <= 256 } id
                    || id.Any(char.IsControl) || !seen.Add(id)) continue;
                var options = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
                if (item["supported_reasoning_levels"] is JsonArray levels)
                {
                    foreach (var level in levels.Take(16))
                    {
                        var effort = level is JsonObject entry ? Text(entry["effort"]) : Text(level);
                        if (effort is not null && Efforts.Contains(effort))
                            options.TryAdd(effort, new JsonObject { ["reasoning"] = new JsonObject { ["effort"] = effort } });
                    }
                }
                int? contextLength = item["context_window"] is JsonValue window && window.TryGetValue<int>(out var tokens)
                    && tokens > 0 ? tokens : null;
                result.Add(new(id, true, "openai_responses", new(options.Count > 0 ? "levels" : "unknown", options.Keys.ToArray()))
                {
                    WireOptions = options,
                    ContextLength = contextLength,
                });
            }
            return result;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            throw new ProviderCatalogException("catalog_malformed");
        }
    }

    private static bool TryReasoning(JsonObject input, out JsonObject safe)
    {
        safe = new JsonObject();
        foreach (var pair in input)
        {
            switch (pair.Key)
            {
                case "effort" when Text(pair.Value) is { } effort && Efforts.Contains(effort):
                    safe["effort"] = effort; break;
                case "enabled" when pair.Value is JsonValue flag && flag.TryGetValue<bool>(out var enabled):
                    safe["enabled"] = enabled; break;
                case "max_tokens" when pair.Value is JsonValue count && count.TryGetValue<int>(out var tokens) && tokens is > 0 and <= 1000000:
                    safe["max_tokens"] = tokens; break;
                default: return false;
            }
        }
        return safe.Count > 0;
    }

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
