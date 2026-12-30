using System.Text.Json;
using System.Text.Json.Nodes;
using RuAgent.Client;

namespace RuAgent.Cli.Rpc;

/// <summary>
/// The settings a client's settings panel edits: the model fallback chain, the two
/// auto-compaction triggers, the web search provider, and a session's advisor. The read
/// answers only these fields, never a key; each setter posts exactly its own fields, so a
/// save can never carry another setting the GUI changed meanwhile.
/// </summary>
public sealed partial class RpcDispatcher
{
    /// <summary>Fallback models after the selected one, as the Host allows (ADR 0066).</summary>
    private const int MaxFallbacks = 4;

    private const string FallbackField = "model_fallback_chain";
    private const string RunTriggerField = "compaction_trigger_tokens";
    private const string SubagentTriggerField = "subagent_compaction_trigger_tokens";
    private const string SearchProviderField = "web_search_provider";
    private const string SearchKeysField = "web_search_keys";

    /// <summary>The search APIs the Host knows; anything else is refused before it is sent.</summary>
    private static readonly string[] SearchProviders = ["brave", "tavily", "exa"];

    private async Task<JsonNode> SettingsGetAsync(RpcRequest request, CancellationToken ct)
    {
        var sessionId = OptionalString(request, "sessionId", 128);
        var settings = await _settingsClient.GetAsync(ct).ConfigureAwait(false);
        var result = new JsonObject
        {
            ["fallback"] = ReadFallback(settings),
            ["compaction"] = new JsonObject
            {
                ["run"] = ReadTokens(settings, RunTriggerField),
                ["subagent"] = ReadTokens(settings, SubagentTriggerField),
            },
            ["web_search"] = new JsonObject
            {
                ["provider"] = settings.TryGetProperty(SearchProviderField, out var chosen)
                    && chosen.ValueKind == JsonValueKind.String
                    && SearchProviders.Contains(chosen.GetString())
                        ? chosen.GetString()
                        : null,
                // Which providers have a stored key: names only, never a key.
                ["keys"] = new JsonArray([.. ReadStrings(settings, SearchKeysField)
                    .Where(SearchProviders.Contains).Select(id => (JsonNode)JsonValue.Create(id))]),
                ["providers"] = new JsonArray([.. SearchProviders.Select(id => (JsonNode)JsonValue.Create(id))]),
            },
        };
        // A session's advisor is the session's own; a client with none open gets no field.
        if (sessionId is not null)
        {
            var advisor = await _settingsClient.GetSessionAdvisorAsync(sessionId, ct).ConfigureAwait(false);
            result["advisor"] = advisor is null ? null : new JsonObject { ["backend"] = advisor.Backend, ["model"] = advisor.Model };
        }

        return result;
    }

    /// <summary>
    /// Saves the whole chain the client shows: <c>chain</c> is an array of
    /// <c>{backend, model, reasoning_effort?}</c>, at most four; empty clears it. A client keeps
    /// each entry's effort as it read it, so a change to one model leaves the other's alone.
    /// </summary>
    private async Task<JsonNode> SettingsFallbackSetAsync(RpcRequest request, CancellationToken ct)
    {
        if (!request.Params.TryGetProperty("chain", out var chain) || chain.ValueKind != JsonValueKind.Array
            || chain.GetArrayLength() > MaxFallbacks)
            throw new RpcDispatchException(RpcProtocol.InvalidParams, $"invalid_params: chain must be an array of at most {MaxFallbacks} models.");
        var entries = new JsonArray();
        foreach (var item in chain.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object
                || Bounded(item, "backend", 128) is not { } backend
                || Bounded(item, "model", 256) is not { } model)
                throw new RpcDispatchException(RpcProtocol.InvalidParams, "invalid_params: each chain entry needs a backend and a model.");
            var entry = new JsonObject { ["backend"] = backend, ["model"] = model };
            if (Bounded(item, "reasoning_effort", 32) is { } effort) entry["reasoning_effort"] = effort;
            entries.Add(entry);
        }

        await _settingsClient.UpdateAsync(new JsonObject { [FallbackField] = entries.DeepClone() }, ct).ConfigureAwait(false);
        return new JsonObject { ["fallback"] = entries };
    }

    /// <summary><c>agent</c> is <c>run</c> or <c>subagent</c>; <c>tokens</c> null returns it to automatic.</summary>
    private async Task<JsonNode> SettingsCompactionSetAsync(RpcRequest request, CancellationToken ct)
    {
        var field = RequireString(request, "agent", 16) switch
        {
            "run" => RunTriggerField,
            "subagent" => SubagentTriggerField,
            _ => throw new RpcDispatchException(RpcProtocol.InvalidParams, "invalid_params: agent must be run or subagent."),
        };
        var tokens = OptionalLong(request, "tokens");
        await _settingsClient.UpdateAsync(new JsonObject { [field] = tokens }, ct).ConfigureAwait(false);
        return new JsonObject { ["agent"] = field == RunTriggerField ? "run" : "subagent", ["tokens"] = tokens };
    }

    /// <summary>
    /// <c>provider</c> null goes back to the free engines. A <c>key</c> is sent only with its
    /// provider; without one the stored key stays. A failure answers with a fixed code and
    /// fixed text: never the Host's message, which could quote the request that held the key.
    /// </summary>
    private async Task<JsonNode> SettingsWebSearchSetAsync(RpcRequest request, CancellationToken ct)
    {
        var provider = OptionalString(request, "provider", 16);
        if (provider is not null && !SearchProviders.Contains(provider))
            throw Refuse("invalid_search_provider", "invalid_search_provider: use brave, tavily or exa.");
        var key = OptionalString(request, "key", ProviderKeyMaxLength)?.Trim() ?? string.Empty;
        if (key.Length > 0 && provider is null)
            throw Refuse("web_search_key_needs_provider", "web_search_key_needs_provider: a key is saved with its provider.");
        var payload = new JsonObject { [SearchProviderField] = provider };
        if (key.Length > 0) payload["web_search_api_key"] = key;
        try
        {
            await _settingsClient.UpdateAsync(payload, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (AgentApiException ex) when (ex.ErrorCode is "web_search_key_required" or "provider_key_malformed")
        {
            throw ex.ErrorCode == "web_search_key_required"
                ? Refuse("web_search_key_required", "web_search_key_required: enter this provider's API key.")
                : Refuse("provider_key_malformed", "provider_key_malformed: the key has a line break or another control character.");
        }
        catch (Exception)
        {
            throw Refuse("web_search_save_failed", "web_search_save_failed: could not save the search provider; check the logs before trying again.");
        }
        finally
        {
            payload.Clear();
        }

        return new JsonObject { ["provider"] = provider };
    }

    /// <summary>Sets <c>sessionId</c>'s advisor; <c>backend</c> and <c>model</c> both null turn it off.</summary>
    private async Task<JsonNode> AdvisorSetAsync(RpcRequest request, CancellationToken ct)
    {
        var sessionId = RequireString(request, "sessionId", 128);
        var backend = OptionalString(request, "backend", 128);
        var model = OptionalString(request, "model", 256);
        if (backend is null != model is null)
            throw new RpcDispatchException(RpcProtocol.InvalidParams, "invalid_params: backend and model are sent together.");
        var advisor = await _settingsClient.SetSessionAdvisorAsync(
            sessionId, backend is null ? null : new SessionAdvisor(backend, model!), ct).ConfigureAwait(false);
        return new JsonObject
        {
            ["advisor"] = advisor is null ? null : new JsonObject { ["backend"] = advisor.Backend, ["model"] = advisor.Model },
        };
    }

    private static JsonArray ReadFallback(JsonElement settings)
    {
        var chain = new JsonArray();
        if (!settings.TryGetProperty(FallbackField, out var items) || items.ValueKind != JsonValueKind.Array) return chain;
        foreach (var item in items.EnumerateArray().Take(MaxFallbacks))
        {
            if (item.ValueKind != JsonValueKind.Object
                || Bounded(item, "backend", 128) is not { } backend
                || Bounded(item, "model", 256) is not { } model)
                continue;
            var entry = new JsonObject { ["backend"] = backend, ["model"] = model };
            if (Bounded(item, "reasoning_effort", 32) is { } effort) entry["reasoning_effort"] = effort;
            chain.Add(entry);
        }

        return chain;
    }

    private static long? ReadTokens(JsonElement settings, string field) =>
        settings.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var tokens)
            ? tokens
            : null;

    private static IEnumerable<string> ReadStrings(JsonElement settings, string field) =>
        settings.TryGetProperty(field, out var items) && items.ValueKind == JsonValueKind.Array
            ? items.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.String).Select(item => item.GetString()!)
            : [];

    private static string? Bounded(JsonElement item, string name, int maxLength) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
        && value.GetString() is { Length: > 0 } text && text.Length <= maxLength
            ? text
            : null;
}
