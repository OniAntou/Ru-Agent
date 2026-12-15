using System.Text.Json;
using System.Text.Json.Nodes;
using RuAgent.Harness.Persistence;

namespace RuBackend.Providers;

/// <summary>
/// The present tool (ADR 0070) is advertised to every new root run: the run's provider selection
/// carries a marker that is removed before any option reaches a provider. Runs pinned before
/// the marker existed never see the tool.
/// </summary>
internal static class PresentPolicy
{
    internal const string PinField = "_ru_present_v1";

    internal static void PinNew(JsonObject options) => options[PinField] = true;

    /// <summary>Removes the marker from options bound for a provider; a malformed marker fails closed.</summary>
    internal static bool TakePinnedCapability(JsonObject options)
    {
        if (!options.Remove(PinField, out var marker)) return false;
        if (marker is not JsonValue value || !value.TryGetValue<bool>(out var pinned) || !pinned)
            throw new ProviderCatalogException("provider_selection_invalid");
        return true;
    }

    /// <summary>Whether a run pinned the present tool; runs pinned before the marker never did.</summary>
    internal static bool IsPinned(AgentRunProviderSelection? selection)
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
