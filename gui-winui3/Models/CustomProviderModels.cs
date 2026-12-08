using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace RuApp.Models
{
    /// <summary>A named custom provider as Settings stores it (ADR 0034); never carries a key.</summary>
    public sealed class CustomProviderDto
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;

        [JsonPropertyName("display_name")]
        public string DisplayName { get; set; } = string.Empty;

        [JsonPropertyName("base_url")]
        public string BaseUrl { get; set; } = string.Empty;

        [JsonPropertyName("protocol")]
        public string Protocol { get; set; } = "chat_completions";

        [JsonPropertyName("models")]
        public List<CustomProviderModelDto> Models { get; set; } = new();
    }

    public sealed class CustomProviderModelDto
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;

        [JsonPropertyName("context_window")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? ContextWindow { get; set; }
    }

    /// <summary>A local model server the Host found (ADR 0063).</summary>
    public sealed class LocalModelServerDto
    {
        [JsonPropertyName("kind")]
        public string Kind { get; set; } = string.Empty;

        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("base_url")]
        public string BaseUrl { get; set; } = string.Empty;

        [JsonPropertyName("skipped_without_tools")]
        public int SkippedWithoutTools { get; set; }

        [JsonPropertyName("models")]
        public List<CustomProviderModelDto> Models { get; set; } = new();
    }

    /// <summary>The Host's verdict on a custom provider save.</summary>
    /// <param name="DefinitionSaved">
    /// The provider list was stored even though <paramref name="Success"/> is false: the
    /// key, checked separately after it, was refused or not confirmed.
    /// </param>
    public sealed record CustomProviderSaveResult(bool Success, string? Code, string Message, bool DefinitionSaved = false);
}
