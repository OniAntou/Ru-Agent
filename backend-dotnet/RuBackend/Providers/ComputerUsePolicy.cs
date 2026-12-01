using System.Text.Json;
using System.Text.Json.Nodes;
using RuAgent.Harness.Persistence;
using RuBackend.Business.Settings;

namespace RuBackend.Providers;

/// <summary>
/// Computer use (ADR 0031) is always available to a new root run whose model accepts image
/// input: the run's provider selection carries a marker that is removed before any option
/// reaches a provider. What the run may then control is still decided by the permission
/// preset and the per-application grants, never by this marker.
/// </summary>
internal static class ComputerUsePolicy
{
    internal const string PinField = "_ru_computer_use_v1";

    /// <summary>The retired Host setting. Older builds saved it; it is dropped on read and a save that sends it is refused.</summary>
    internal const string RetiredSettingField = "computer_use_enabled";

    /// <summary>Removes the marker from options bound for a provider; a malformed marker fails closed.</summary>
    internal static bool TakePinnedCapability(JsonObject options)
    {
        if (!options.Remove(PinField, out var marker)) return false;
        if (marker is not JsonValue value || !value.TryGetValue<bool>(out var pinned) || !pinned)
            throw new ProviderCatalogException("provider_selection_invalid");
        return true;
    }

    /// <summary>Whether a run pinned computer use; runs pinned before this marker never use it.</summary>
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
