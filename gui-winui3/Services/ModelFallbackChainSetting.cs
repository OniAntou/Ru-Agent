using System.Text.Json;
using System.Text.Json.Nodes;

namespace RuApp.Services;

/// <summary>
/// One model in the fallback chain and the reasoning effort chosen for it; null is the provider's
/// default. Two entries are the same model when the pair matches, whatever the effort.
/// </summary>
public sealed record ModelFallbackEntry(string Backend, string Model, string? ReasoningEffort = null)
{
    public bool IsSameModel(string backend, string model) =>
        string.Equals(Backend, backend.Trim(), StringComparison.Ordinal)
        && string.Equals(Model, model.Trim(), StringComparison.Ordinal);
}

/// <summary>
/// The user's model fallback chain (ADR 0066): up to two models tried, in order, when a run
/// fails on a quota, payment or rate limit. Empty, the default, means a run never falls back.
/// The Host stores and validates the chain; this is only its wire shape.
/// </summary>
public static class ModelFallbackChainSetting
{
    public const string Field = "model_fallback_chain";

    private const string EffortField = "reasoning_effort";

    /// <summary>Fallback models after the selected one: three models answer a request at most.</summary>
    public const int MaximumEntries = 2;

    /// <summary>Reads the chain off a <c>/settings</c> response; anything malformed reads as no chain.</summary>
    public static IReadOnlyList<ModelFallbackEntry> Read(JsonElement settings)
    {
        if (!settings.TryGetProperty(Field, out var chain) || chain.ValueKind != JsonValueKind.Array)
            return [];
        var entries = new List<ModelFallbackEntry>();
        foreach (var item in chain.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object
                || !item.TryGetProperty("backend", out var backend) || backend.ValueKind != JsonValueKind.String
                || !item.TryGetProperty("model", out var model) || model.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(backend.GetString()) || string.IsNullOrWhiteSpace(model.GetString()))
                return [];
            string? effort = item.TryGetProperty(EffortField, out var level) && level.ValueKind == JsonValueKind.String
                ? NormalizeEffort(level.GetString())
                : null;
            entries.Add(new ModelFallbackEntry(backend.GetString()!, model.GetString()!, effort));
        }

        return entries.Count <= MaximumEntries ? entries : [];
    }

    /// <summary>
    /// The chain to save from the rows the user filled, in order: a blank row is skipped and a
    /// model listed twice is kept once, so a half-filled card never sends what the Host refuses.
    /// </summary>
    public static IReadOnlyList<ModelFallbackEntry> FromRows(IEnumerable<(string? Backend, string? Model)> rows) =>
        FromRows(rows.Select(row => (row.Backend, row.Model, (string?)null)));

    /// <inheritdoc cref="FromRows(IEnumerable{ValueTuple{string, string}})"/>
    public static IReadOnlyList<ModelFallbackEntry> FromRows(
        IEnumerable<(string? Backend, string? Model, string? Effort)> rows)
    {
        var entries = new List<ModelFallbackEntry>();
        foreach (var (backend, model, effort) in rows)
        {
            if (string.IsNullOrWhiteSpace(backend) || string.IsNullOrWhiteSpace(model)) continue;
            if (entries.Any(entry => entry.IsSameModel(backend, model)) || entries.Count >= MaximumEntries) continue;
            entries.Add(new ModelFallbackEntry(backend.Trim(), model.Trim(), NormalizeEffort(effort)));
        }

        return entries;
    }

    /// <summary>Null for no choice or "default", which both mean the provider's default.</summary>
    public static string? NormalizeEffort(string? effort) =>
        string.IsNullOrWhiteSpace(effort) || string.Equals(effort.Trim(), "default", StringComparison.OrdinalIgnoreCase)
            ? null
            : effort.Trim();

    /// <summary>
    /// Whether picking (<paramref name="backend"/>, <paramref name="model"/>) for row
    /// <paramref name="index"/> repeats another row. The same model on another provider is a
    /// different entry, so only the pair counts.
    /// </summary>
    public static bool RepeatsAnotherRow(IReadOnlyList<ModelFallbackEntry> chain, int index, string backend, string model) =>
        chain.Where((_, i) => i != index).Any(entry => entry.IsSameModel(backend, model));

    /// <summary>The settings payload; an empty chain is saved as null, which clears it.</summary>
    public static JsonObject Payload(IReadOnlyList<ModelFallbackEntry> chain)
    {
        JsonNode? value = null;
        if (chain.Count > 0)
        {
            var array = new JsonArray();
            foreach (var entry in chain)
            {
                var item = new JsonObject { ["backend"] = entry.Backend, ["model"] = entry.Model };
                if (NormalizeEffort(entry.ReasoningEffort) is { } effort) item[EffortField] = effort;
                array.Add(item);
            }
            value = array;
        }

        return new JsonObject { [Field] = value };
    }
}
