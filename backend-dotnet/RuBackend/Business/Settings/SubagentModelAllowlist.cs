using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace RuBackend.Business.Settings;

/// <summary>
/// One provider/model route configured by the user for child runs. A child requested on an
/// allowlisted route still resolves through the signed-in catalog; the allowlist only replaces
/// the authenticated-user-prompt evidence rule for that exact route.
/// </summary>
public sealed record SubagentModelRoute
{
    public SubagentModelRoute(string backend, string model, string? reasoningEffort = null)
    {
        Backend = SubagentModelAllowlist.NormalizeBackendOrThrow(backend);
        Model = SubagentModelAllowlist.NormalizeModelEntry(model);
        ReasoningEffort = SubagentModelAllowlist.NormalizeEffort(reasoningEffort);
    }

    public string Backend { get; }
    public string Model { get; }
    public string? ReasoningEffort { get; }
}

/// <summary>
/// The user-configured child model allowlist (<c>subagent_model_allowlist</c>): an ordered list
/// of at most <see cref="MaximumEntries"/> <c>{backend, model, reasoning_effort?}</c> routes.
/// It is host settings only: workspace files, profiles, skills and tool output never add a route.
/// A stored value that no longer parses is treated as no allowlist (fail closed), so the normal
/// user-prompt evidence rule applies. Omitted or <c>null</c> effort keeps the route's saved effort
/// preference; <c>default</c> explicitly pins no reasoning effort.
/// </summary>
public static class SubagentModelAllowlist
{
    public const string Field = SettingsSnapshot.SubagentModelAllowlistField;
    public const int MaximumEntries = 32;
    public const int MaximumBackendChars = 128;
    public const int MaximumModelChars = 256;
    public const int MaximumEffortChars = 32;
    private const string EffortField = "reasoning_effort";

    /// <summary>The saved allowlist; malformed storage reads as empty.</summary>
    public static IReadOnlyList<SubagentModelRoute> Read(SettingsSnapshot settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return Read(settings.Raw);
    }

    /// <summary>The saved allowlist; malformed storage reads as empty.</summary>
    public static IReadOnlyList<SubagentModelRoute> Read(JsonObject raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        return Parse(raw[Field]) ?? [];
    }

    /// <summary>Applies a settings save; any invalid entry rejects the whole payload.</summary>
    internal static void Apply(JsonObject payload, JsonObject raw)
    {
        if (!payload.TryGetPropertyValue(Field, out var node)) return;
        if (node is null)
        {
            raw.Remove(Field);
            return;
        }

        var routes = ParseForSave(node);
        if (routes.Count == 0) raw.Remove(Field);
        else raw[Field] = ToJson(routes);
    }

    /// <summary>Validates a direct store save without mutating it.</summary>
    internal static void Validate(JsonObject raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        if (!raw.TryGetPropertyValue(Field, out var node) || node is null) return;
        _ = ParseForSave(node);
    }

    /// <summary>Canonicalizes a validated save in place; throws for an invalid value.</summary>
    internal static void NormalizeForSave(JsonObject raw)
    {
        if (!raw.TryGetPropertyValue(Field, out var node)) return;
        if (node is null)
        {
            raw.Remove(Field);
            return;
        }

        var routes = ParseForSave(node);
        if (routes.Count == 0) raw.Remove(Field);
        else raw[Field] = ToJson(routes);
    }

    /// <summary>Fail-closed normalization for the read path: malformed storage is dropped.</summary>
    internal static void NormalizeStored(JsonObject raw)
    {
        if (!raw.TryGetPropertyValue(Field, out var node)) return;
        var routes = Parse(node);
        if (routes is null || routes.Count == 0) raw.Remove(Field);
        else if (node is not JsonArray || !JsonNode.DeepEquals(node, ToJson(routes))) raw[Field] = ToJson(routes);
    }

    /// <summary>The canonical backend for a provider name, alias or backend value; unknown values stay trimmed.</summary>
    public static string CanonicalBackend(string? value) =>
        TryNormalizeBackend(value) ?? value?.Trim() ?? string.Empty;

    public static bool SameBackend(string left, string right) =>
        string.Equals(CanonicalBackend(left), CanonicalBackend(right), StringComparison.OrdinalIgnoreCase);

    public static string? TryNormalizeBackend(string? value) =>
        SettingsTransitionService.TryNormalizeBackend(value?.Trim() ?? string.Empty);

    internal static string NormalizeBackendOrThrow(string? value)
    {
        var trimmed = value?.Trim() ?? string.Empty;
        if (trimmed.Length == 0 || trimmed.Length > MaximumBackendChars || trimmed.Any(char.IsControl))
            throw new ArgumentException("Invalid backend in subagent_model_allowlist.", nameof(value));
        return TryNormalizeBackend(trimmed) ?? throw new ArgumentException(
            "Unknown provider in subagent_model_allowlist.", nameof(value));
    }

    internal static string NormalizeModelEntry(string? value)
    {
        var trimmed = value?.Trim() ?? string.Empty;
        if (trimmed.Length == 0 || trimmed.Length > MaximumModelChars || trimmed.Any(char.IsControl)
            || NormalizeModel(trimmed).Length == 0)
            throw new ArgumentException("Invalid model in subagent_model_allowlist.", nameof(value));
        return trimmed;
    }

    internal static string? NormalizeEffort(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        if (trimmed.Length > MaximumEffortChars || trimmed.Any(char.IsControl))
            throw new ArgumentException("Invalid reasoning_effort in subagent_model_allowlist.", nameof(value));
        return trimmed;
    }

    /// <summary>Model identity normalization shared with catalog matching.</summary>
    public static string NormalizeModel(string value) => string.Join(" ",
        Regex.Matches(value, @"[\p{L}]+|[0-9]+").Select(match => match.Value.ToLowerInvariant()));

    /// <summary>Catalog matching: punctuation/case and a catalog's dated suffix preserve model version.</summary>
    public static bool MatchesModel(string catalogId, string requested) =>
        NormalizeModel(catalogId) == NormalizeModel(requested)
        || NormalizeModel(catalogId.Split('/').Last()) == NormalizeModel(requested)
        || NormalizeModel(Regex.Replace(catalogId.Split('/').Last(), @"-\d{8}$", "")) == NormalizeModel(requested);

    /// <summary>Either side may carry the catalog's dated suffix.</summary>
    public static bool ModelMatches(string left, string right) =>
        MatchesModel(left, right) || MatchesModel(right, left);

    private static IReadOnlyList<SubagentModelRoute>? Parse(JsonNode? node)
    {
        if (node is not JsonArray items || items.Count > MaximumEntries) return null;
        try { return ParseEntries(items); }
        catch (ArgumentException) { return null; }
    }

    private static IReadOnlyList<SubagentModelRoute> ParseForSave(JsonNode node)
    {
        if (node is not JsonArray items || items.Count > MaximumEntries)
            throw new ArgumentException($"{Field} must be an array of at most {MaximumEntries} routes.");
        return ParseEntries(items);
    }

    private static IReadOnlyList<SubagentModelRoute> ParseEntries(JsonArray items)
    {
        var routes = new List<SubagentModelRoute>(items.Count);
        foreach (var item in items)
        {
            if (item is not JsonObject entry
                || entry.Any(field => field.Key is not ("backend" or "model" or EffortField))
                || Text(entry, "backend") is not { } backend
                || Text(entry, "model") is not { } model
                || !TryReadEffort(entry, out var effort))
                throw new ArgumentException($"{Field} entries are {{backend, model, {EffortField}?}} strings.");
            var route = new SubagentModelRoute(backend, model, effort);
            if (routes.Any(existing => SameBackend(existing.Backend, route.Backend)
                && NormalizeModel(existing.Model) == NormalizeModel(route.Model)))
                throw new ArgumentException($"{Field} lists a route twice.");
            routes.Add(route);
        }

        return routes;
    }

    private static bool TryReadEffort(JsonObject entry, out string? effort)
    {
        effort = null;
        if (!entry.TryGetPropertyValue(EffortField, out var node) || node is null) return true;
        if (node is not JsonValue value || !value.TryGetValue<string>(out var text)) return false;
        try { effort = NormalizeEffort(text); }
        catch (ArgumentException) { return false; }
        return true;
    }

    private static JsonArray ToJson(IReadOnlyList<SubagentModelRoute> routes) =>
        new(routes.Select(route =>
        {
            var entry = new JsonObject { ["backend"] = route.Backend, ["model"] = route.Model };
            if (route.ReasoningEffort is { } effort) entry[EffortField] = effort;
            return (JsonNode)entry;
        }).ToArray());

    private static string? Text(JsonObject value, string key) =>
        value[key] is JsonValue node && node.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text)
            ? text.Trim()
            : null;
}