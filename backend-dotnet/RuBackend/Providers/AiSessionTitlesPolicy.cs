using System.Text.Json;
using System.Text.Json.Nodes;
using RuAgent.Harness.Persistence;
using RuBackend.Business.Settings;

namespace RuBackend.Providers;

/// <summary>
/// AI session titles (ADR 0076). On by default; a new root run pins the choice and
/// removes the marker before options reach a provider.
/// </summary>
public static class AiSessionTitlesPolicy
{
    public const string SettingField = "ai_session_titles_enabled";

    /// <summary>Field written by an earlier build before activity summaries were removed.</summary>
    public const string LegacySettingField = "ai_titles_and_summaries_enabled";

    public const string PinField = "_ru_ai_titles_v1";

    /// <summary>Bills the run's model but is a separate request, never its context reading.</summary>
    public const string UsageSafeCode = "ai_title_usage";

    public static bool IsEnabled(SettingsSnapshot settings)
    {
        if (settings.Raw[SettingField] is JsonValue value && value.TryGetValue<bool>(out var enabled))
            return enabled;
        if (settings.Raw[LegacySettingField] is JsonValue legacy && legacy.TryGetValue<bool>(out var old))
            return old;
        return true;
    }

    public static void Apply(JsonObject payload, JsonObject raw)
    {
        // Migrate a stored legacy choice so an unrelated partial save never drops it.
        if (raw[LegacySettingField] is JsonValue legacyValue && legacyValue.TryGetValue<bool>(out var legacyEnabled)
            && !raw.ContainsKey(SettingField))
            raw[SettingField] = legacyEnabled;
        raw.Remove(LegacySettingField);

        JsonNode? node = null;
        bool present = payload.TryGetPropertyValue(SettingField, out node)
            || payload.TryGetPropertyValue(LegacySettingField, out node);
        if (!present) return;
        if (node is not JsonValue value || !value.TryGetValue<bool>(out var enabled))
            throw new ArgumentException("ai_session_titles_enabled must be a boolean.", nameof(payload));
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
