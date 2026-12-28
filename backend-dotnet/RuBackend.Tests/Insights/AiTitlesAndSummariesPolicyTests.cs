using System.Text.Json.Nodes;
using RuAgent.Client;
using RuAgent.Harness.Persistence;
using RuBackend.Business.Settings;
using RuBackend.Providers;
using Xunit;

namespace RuBackend.Tests.Insights;

public sealed class AiTitlesAndSummariesPolicyTests
{
    [Fact]
    public void Defaults_to_on_and_applies_only_boolean_values()
    {
        var raw = new JsonObject { ["backend"] = "openai" };
        var settings = Snapshot(raw);
        Assert.True(AiTitlesAndSummariesPolicy.IsEnabled(settings));

        AiTitlesAndSummariesPolicy.Apply(new JsonObject { ["ai_titles_and_summaries_enabled"] = false }, raw);
        Assert.False(AiTitlesAndSummariesPolicy.IsEnabled(settings));
        Assert.Equal("openai", raw["backend"]!.GetValue<string>());

        Assert.Throws<ArgumentException>(() => AiTitlesAndSummariesPolicy.Apply(
            new JsonObject { ["ai_titles_and_summaries_enabled"] = "false" }, raw));
        Assert.False(AiTitlesAndSummariesPolicy.IsEnabled(settings));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Pin_marker_roundtrips_boolean_choice_and_is_removed_before_wire(bool enabled)
    {
        var settings = Snapshot(new JsonObject { [AiTitlesAndSummariesPolicy.SettingField] = enabled });
        var options = new JsonObject { ["reasoning_effort"] = "low" };
        AiTitlesAndSummariesPolicy.PinNew(options, settings);

        var pin = Pin(options.ToJsonString());
        Assert.Equal(enabled, AiTitlesAndSummariesPolicy.IsPinned(pin));

        Assert.Equal(enabled, AiTitlesAndSummariesPolicy.TakePinned(options));
        Assert.False(options.ContainsKey(AiTitlesAndSummariesPolicy.PinField));
        Assert.Equal("low", options["reasoning_effort"]!.GetValue<string>());
    }

    [Fact]
    public void Malformed_pin_marker_fails_closed_and_unpinned_old_runs_read_false()
    {
        var malformed = new JsonObject { [AiTitlesAndSummariesPolicy.PinField] = "yes" };
        var error = Assert.Throws<RuBackend.Providers.ProviderCatalogException>(
            () => AiTitlesAndSummariesPolicy.TakePinned(malformed));
        Assert.Equal("provider_selection_invalid", error.Code);

        Assert.False(AiTitlesAndSummariesPolicy.IsPinned(null));
        Assert.False(AiTitlesAndSummariesPolicy.IsPinned(Pin("{}")));
        Assert.False(AiTitlesAndSummariesPolicy.IsPinned(Pin("not json")));
    }

    [Fact]
    public void Usage_safe_code_matches_shared_context_reading_policy()
    {
        Assert.Equal(SessionUsageReplayPolicy.AiSummaryUsageSafeCode, AiTitlesAndSummariesPolicy.UsageSafeCode);
    }

    private static SettingsSnapshot Snapshot(JsonObject raw) =>
        new(raw, "", "", "", "", "", "");

    private static AgentRunProviderSelection Pin(string json) =>
        new("Custom", "custom", "chat_completions", "https://provider.invalid/v1", "model-a", null, json, null);
}
