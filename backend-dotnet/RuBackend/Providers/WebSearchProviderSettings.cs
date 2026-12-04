using System.Text.Json.Nodes;
using RuAgent.Broker.Tools.Web;
using RuBackend.Business.Settings;

namespace RuBackend.Providers;

/// <summary>
/// The search API web_search uses with the user's own key. The choice is a plain setting;
/// each provider's key is its own credential, so a key is only ever sent to the service
/// it was saved for. Without a choice, web_search races the free engines.
/// </summary>
internal static class WebSearchProviderSettings
{
    internal const string SettingField = "web_search_provider";
    internal const string KeyField = "web_search_api_key";
    /// <summary>Read-only response field: the providers that have a stored key.</summary>
    internal const string KeysField = "web_search_keys";
    internal const string KeyRequiredCode = "web_search_key_required";

    internal static readonly IReadOnlyList<string> Ids = ["brave", "tavily", "exa"];

    internal static string Account(string id) => $"web_search_{id}_api_key";

    internal static string? Read(SettingsSnapshot settings) =>
        settings.Raw[SettingField] is JsonValue value && value.TryGetValue<string>(out var id) && Ids.Contains(id) ? id : null;

    internal static WebSearchProvider ToProvider(string id) => id switch
    {
        "brave" => WebSearchProvider.Brave,
        "tavily" => WebSearchProvider.Tavily,
        "exa" => WebSearchProvider.Exa,
        _ => throw new ArgumentOutOfRangeException(nameof(id)),
    };

    /// <summary>The provider a save names: null clears the choice, anything unknown is an invalid payload.</summary>
    internal static void Apply(JsonObject payload, JsonObject raw)
    {
        if (!payload.TryGetPropertyValue(SettingField, out var node)) return;
        if (node is null)
        {
            raw.Remove(SettingField);
            return;
        }

        if (node is not JsonValue value || !value.TryGetValue<string>(out var id) || !Ids.Contains(id))
            throw new ArgumentException("web_search_provider is not a known search provider.", nameof(payload));
        raw[SettingField] = id;
    }

    /// <summary>
    /// The credential account a save's key belongs to. A key must name its provider in the
    /// same save, so it can never land under another service's account.
    /// </summary>
    internal static string? KeyAccount(JsonObject payload)
    {
        if (!payload.ContainsKey(KeyField)) return null;
        return payload[SettingField] is JsonValue value && value.TryGetValue<string>(out var id) && Ids.Contains(id)
            ? Account(id)
            : throw new ArgumentException("web_search_api_key needs its web_search_provider.", nameof(payload));
    }
}
