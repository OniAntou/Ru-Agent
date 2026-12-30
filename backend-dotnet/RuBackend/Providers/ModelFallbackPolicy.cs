using System.Text.Json;
using System.Text.Json.Nodes;
using RuAgent.Harness.Core;
using RuAgent.Harness.Persistence;
using RuBackend.Business.Settings;

namespace RuBackend.Providers;

/// <summary>
/// A run's pinned place in its model fallback chain (ADR 0066): how many fallbacks led to it
/// and the models still left to try, in the user's order.
/// </summary>
internal sealed record ModelFallbackPin(int Hop, IReadOnlyList<ModelFallbackCandidate> Remaining);

/// <summary>
/// The user-configured model fallback chain (ADR 0066). The setting is an ordered list of up to
/// four provider/model pairs, each with an optional reasoning effort, empty by default, which means a run never falls back. When a root
/// run pins its selection, the chain minus the run's own model is stored in the
/// <c>_ru_model_fallback_v1</c> marker, which is removed before any option reaches a provider.
/// A fallback run pins its parent's remaining chain, never the current setting, so a chain is
/// bounded once it starts: at most five models answer one request (the selected model and four
/// fallbacks).
/// </summary>
internal static class ModelFallbackPolicy
{
    internal const string SettingField = "model_fallback_chain";
    internal const string PinField = "_ru_model_fallback_v1";

    /// <summary>The selected model plus its fallbacks.</summary>
    internal const int MaximumModels = 5;

    internal const int MaximumFallbacks = MaximumModels - 1;

    internal const string UnavailableCode = "model_fallback_unavailable";
    internal const string ExhaustedCode = "model_fallback_exhausted";
    internal const string IneligibleCode = "model_fallback_ineligible";
    internal const string ExistsCode = "model_fallback_exists";
    internal const string WorkspaceMismatchCode = "model_fallback_workspace_mismatch";

    private const int MaximumModelChars = 256;

    /// <summary>
    /// The terminal codes a fallback answers: an account limit (<c>provider_quota_exhausted</c>,
    /// <c>provider_payment_required</c>) or a rate limit the runner's bounded retries could not
    /// outlast (<c>provider_rate_limited</c>). Timeouts, server and transport errors are not a
    /// reason to change models.
    /// </summary>
    internal static bool IsEligibleCode(string? code) =>
        code is "provider_quota_exhausted" or "provider_payment_required" or "provider_rate_limited";

    /// <summary>
    /// Applies a settings save. The value is an array of <c>{backend, model, reasoning_effort?}</c>
    /// objects, at most <see cref="MaximumFallbacks"/>, each backend known and each pair listed
    /// once; an absent, null or <c>default</c> effort is the provider's default. Null or an empty
    /// array clears the chain. Anything else is an invalid payload. Whether the model offers the
    /// effort is decided when a fallback pins it: one that no longer does is skipped.
    /// </summary>
    internal static void Apply(JsonObject payload, JsonObject raw)
    {
        if (!payload.TryGetPropertyValue(SettingField, out var node)) return;
        if (node is null)
        {
            raw.Remove(SettingField);
            return;
        }

        if (node is not JsonArray items || items.Count > MaximumFallbacks)
            throw new ArgumentException($"{SettingField} must be an array of at most {MaximumFallbacks} models.", nameof(payload));
        var chain = new List<ModelFallbackCandidate>(items.Count);
        foreach (var item in items)
        {
            if (item is not JsonObject entry
                || entry.Any(field => field.Key is not ("backend" or "model" or EffortField))
                || Text(entry, "backend") is not { } backendText
                || Text(entry, "model") is not { } model
                || model.Length > MaximumModelChars || model.Any(char.IsControl)
                || !TryReadEffort(entry, out var effort))
                throw new ArgumentException(
                    $"{SettingField} entries are {{backend, model, {EffortField}?}} strings.", nameof(payload));
            var backend = SettingsTransitionService.TryNormalizeBackend(backendText)
                ?? throw new ArgumentException($"{SettingField} names an unknown provider.", nameof(payload));
            var candidate = new ModelFallbackCandidate(new RunProviderIntent(backend, model), effort);
            if (chain.Any(existing => existing.Intent == candidate.Intent))
                throw new ArgumentException($"{SettingField} lists a model twice.", nameof(payload));
            chain.Add(candidate);
        }

        if (chain.Count == 0) raw.Remove(SettingField);
        else raw[SettingField] = ToJson(chain);
    }

    /// <summary>The saved chain. A stored value that no longer parses is treated as no chain.</summary>
    internal static IReadOnlyList<ModelFallbackCandidate> Read(SettingsSnapshot settings) =>
        Parse(settings.Raw[SettingField]) ?? [];

    /// <summary>
    /// The marker a new root run pins: the saved chain without the run's own model. Null when
    /// no chain is saved, so runs of users who never set one pin exactly what they did before.
    /// </summary>
    internal static JsonObject? RootMarker(SettingsSnapshot current, string backend, string model)
    {
        var chain = Read(current);
        if (chain.Count == 0) return null;
        var own = new RunProviderIntent(backend, model);
        return Marker(0, chain.Where(candidate => candidate.Intent != own).Take(MaximumFallbacks).ToArray());
    }

    internal static JsonObject Marker(int hop, IReadOnlyList<ModelFallbackCandidate> remaining)
    {
        if (hop is < 0 or > MaximumFallbacks || remaining.Count > MaximumFallbacks - hop)
            throw new ArgumentOutOfRangeException(nameof(hop));
        return new JsonObject { ["hop"] = hop, ["remaining"] = ToJson(remaining) };
    }

    /// <summary>Removes the marker from options bound for a provider; a malformed marker fails closed.</summary>
    internal static ModelFallbackPin? TakePinnedCapability(JsonObject options)
    {
        if (!options.Remove(PinField, out var marker)) return null;
        return ParseMarker(marker) ?? throw new ProviderCatalogException("provider_selection_invalid");
    }

    /// <summary>The run's pinned chain position; runs pinned without a chain have none.</summary>
    internal static ModelFallbackPin? ReadPinned(AgentRunProviderSelection? selection)
    {
        if (selection is null) return null;
        try
        {
            return JsonNode.Parse(selection.RequestOptionsJson) is JsonObject options
                && options.TryGetPropertyValue(PinField, out var marker)
                ? ParseMarker(marker)
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static ModelFallbackPin? ParseMarker(JsonNode? marker)
    {
        if (marker is not JsonObject value || value.Count != 2
            || value["hop"] is not JsonValue hopValue || !hopValue.TryGetValue<int>(out var hop)
            || hop is < 0 or > MaximumFallbacks
            || Parse(value["remaining"]) is not { } remaining
            || remaining.Count > MaximumFallbacks - hop)
            return null;
        return new ModelFallbackPin(hop, remaining);
    }

    /// <summary>
    /// The effort a fallback run pins: the one its source run's chain names for the run's own
    /// model, or "default" for none. Null when the source chain does not list that model.
    /// </summary>
    internal static string? EffortFor(ModelFallbackPin? source, RunProviderIntent target) =>
        source?.Remaining.FirstOrDefault(candidate => candidate.Intent == target) is { } candidate
            ? candidate.ReasoningEffort ?? "default"
            : null;

    private static IReadOnlyList<ModelFallbackCandidate>? Parse(JsonNode? node)
    {
        if (node is not JsonArray items || items.Count > MaximumFallbacks) return null;
        var chain = new List<ModelFallbackCandidate>(items.Count);
        foreach (var item in items)
        {
            if (item is not JsonObject entry || Text(entry, "backend") is not { } backend
                || Text(entry, "model") is not { } model
                || !TryReadEffort(entry, out var effort))
                return null;
            try { chain.Add(new ModelFallbackCandidate(new RunProviderIntent(backend, model), effort)); }
            catch (ArgumentException) { return null; }
        }

        return chain.Select(candidate => candidate.Intent).Distinct().Count() == chain.Count ? chain : null;
    }

    private const string EffortField = "reasoning_effort";

    /// <summary>An absent or null effort is no choice; anything but a bounded string is malformed.</summary>
    private static bool TryReadEffort(JsonObject entry, out string? effort)
    {
        effort = null;
        if (!entry.TryGetPropertyValue(EffortField, out var node) || node is null) return true;
        if (node is not JsonValue value || !value.TryGetValue<string>(out var text)) return false;
        try { effort = ModelFallbackCandidate.NormalizeEffort(text); }
        catch (ArgumentException) { return false; }
        return true;
    }

    private static JsonArray ToJson(IReadOnlyList<ModelFallbackCandidate> chain) =>
        new(chain.Select(item =>
        {
            var entry = new JsonObject { ["backend"] = item.Intent.Backend, ["model"] = item.Intent.Model };
            if (item.ReasoningEffort is { } effort) entry[EffortField] = effort;
            return (JsonNode)entry;
        }).ToArray());

    private static string? Text(JsonObject value, string key) =>
        value[key] is JsonValue node && node.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text)
            ? text.Trim()
            : null;
}
