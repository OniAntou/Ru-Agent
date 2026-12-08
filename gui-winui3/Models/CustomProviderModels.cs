using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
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
    /// <summary>One limit a provider reports (ADR 0064).</summary>
    public sealed class ProviderQuotaMeterDto
    {
        [JsonPropertyName("label")]
        public string Label { get; set; } = string.Empty;

        /// <summary>The share already used, when the limit has a size.</summary>
        [JsonPropertyName("percent")]
        public int? Percent { get; set; }

        [JsonPropertyName("detail")]
        public string Detail { get; set; } = string.Empty;

        [JsonPropertyName("resets_at")]
        public DateTimeOffset? ResetsAt { get; set; }
    }

    public sealed class ProviderQuotaDto
    {
        [JsonPropertyName("backend")]
        public string Backend { get; set; } = string.Empty;

        [JsonPropertyName("meters")]
        public List<ProviderQuotaMeterDto> Meters { get; set; } = new();
    }

    public enum QuotaLevel
    {
        Normal,
        Warning,
        Reached,
    }

    /// <summary>One meter as the quota card draws it. Only the time left changes in place.</summary>
    public sealed partial class QuotaMeterRow(
        string label, string detail, string reset, double percent, bool hasPercent, QuotaLevel level) : ObservableObject
    {
        public string Label { get; } = label;
        public string Detail { get; } = detail;
        public double Percent { get; } = percent;
        public bool HasPercent { get; } = hasPercent;
        public QuotaLevel Level { get; } = level;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasReset), nameof(AutomationName))]
        public partial string Reset { get; set; } = reset;

        public bool HasReset => Reset.Length > 0;
        public string AutomationName => HasReset ? $"{Label}, {Detail}, {Reset}" : $"{Label}, {Detail}";

        /// <summary>The same figures, whatever time is now left.</summary>
        public bool SameFigures(QuotaMeterRow other) =>
            (Label, Detail, Percent, HasPercent, Level)
            == (other.Label, other.Detail, other.Percent, other.HasPercent, other.Level);
    }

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
