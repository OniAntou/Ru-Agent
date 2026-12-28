using System.Text.Json;
using System.Text.Json.Nodes;
using RuAgent.Harness.Persistence;
using RuAgent.Runtime.Adapters.Bootstrap;
using RuBackend.Business.Settings;

namespace RuBackend.Providers;

/// <summary>
/// AI session titles and turn activity summaries (ADR 0076). On by default; a new root
/// run pins the choice and removes the marker before options reach a provider.
/// </summary>
public static class AiTitlesAndSummariesPolicy
{
    public const string SettingField = "ai_titles_and_summaries_enabled";
    public const string PinField = "_ru_ai_titles_v1";

    /// <summary>Bills the run's model but is a separate request, never its context reading.</summary>
    public const string UsageSafeCode = "ai_summary_usage";

    public static bool IsEnabled(SettingsSnapshot settings) =>
        settings.Raw[SettingField] is not JsonValue value || !value.TryGetValue<bool>(out var enabled) || enabled;

    public static void Apply(JsonObject payload, JsonObject raw)
    {
        if (!payload.TryGetPropertyValue(SettingField, out var node)) return;
        if (node is not JsonValue value || !value.TryGetValue<bool>(out var enabled))
            throw new ArgumentException("ai_titles_and_summaries_enabled must be a boolean.", nameof(payload));
        raw[SettingField] = enabled;
    }

    /// <summary>Stores the boolean choice on every new root pin so later runs never read live settings.</summary>
    public static void PinNew(JsonObject options, SettingsSnapshot settings) =>
        options[PinField] = IsEnabled(settings);

    /// <summary>Removes the marker from options bound for a provider; non-boolean fails closed.</summary>
    public static bool TakePinned(JsonObject options)
    {
        if (!options.Remove(PinField, out var marker)) return false;
        if (marker is not JsonValue value || !value.TryGetValue<bool>(out var pinned))
            throw new ProviderCatalogException("provider_selection_invalid");
        return pinned;
    }

    /// <summary>Whether the run pinned the feature on; runs pinned before it never use it.</summary>
    public static bool IsPinned(AgentRunProviderSelection? selection)
    {
        if (selection is null) return false;
        try
        {
            return JsonNode.Parse(selection.RequestOptionsJson) is JsonObject options
                && options[PinField] is JsonValue value
                && value.TryGetValue<bool>(out var pinned)
                && pinned;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
