using System.Text.Json.Nodes;
using RuAgent.Client;
using RuAgent.Harness.Persistence;
using RuBackend.Business.Settings;
using RuBackend.Providers;
using Xunit;

namespace RuBackend.Tests.Insights;

public sealed class AiSessionTitlesPolicyTests
{
    [Fact]
    public void Defaults_to_on_and_applies_only_boolean_values()
    {
        var raw = new JsonObject { ["backend"] = "openai" };
        var settings = Snapshot(raw);
        Assert.True(AiSessionTitlesPolicy.IsEnabled(settings));

        AiSessionTitlesPolicy.Apply(new JsonObject { ["ai_session_titles_enabled"] = false }, raw);
        Assert.False(AiSessionTitlesPolicy.IsEnabled(settings));
        Assert.Equal("openai", raw["backend"]!.GetValue<string>());

        Assert.Throws<ArgumentException>(() => AiSessionTitlesPolicy.Apply(
            new JsonObject { ["ai_session_titles_enabled"] = "false" }, raw));
        Assert.False(AiSessionTitlesPolicy.IsEnabled(settings));
    }

    [Fact]
    public void Legacy_combined_setting_is_read_and_migrated_by_the_next_save()
    {
        var legacyRaw = new JsonObject { [AiSessionTitlesPolicy.LegacySettingField] = false };
        Assert.False(AiSessionTitlesPolicy.IsEnabled(Snapshot(legacyRaw)));

        // An unrelated partial save keeps the choice and writes it under the new field.
        AiSessionTitlesPolicy.Apply(new JsonObject(), legacyRaw);
        Assert.False(AiSessionTitlesPolicy.IsEnabled(Snapshot(legacyRaw)));
        Assert.False(legacyRaw[AiSessionTitlesPolicy.SettingField]!.GetValue<bool>());
        Assert.False(legacyRaw.ContainsKey(AiSessionTitlesPolicy.LegacySettingField));

        // A legacy writer still updates the migrated field.
        AiSessionTitlesPolicy.Apply(new JsonObject { [AiSessionTitlesPolicy.LegacySettingField] = true }, legacyRaw);
        Assert.True(AiSessionTitlesPolicy.IsEnabled(Snapshot(legacyRaw)));
        Assert.False(legacyRaw.ContainsKey(AiSessionTitlesPolicy.LegacySettingField));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Pin_marker_roundtrips_boolean_choice_and_is_removed_before_wire(bool enabled)
    {
        var settings = Snapshot(new JsonObject { [AiSessionTitlesPolicy.SettingField] = enabled });
        var options = new JsonObject { ["reasoning_effort"] = "low" };
        AiSessionTitlesPolicy.PinNew(options, settings);

        var pin = Pin(options.ToJsonString());
        Assert.Equal(enabled, AiSessionTitlesPolicy.IsPinned(pin));

        Assert.Equal(enabled, AiSessionTitlesPolicy.TakePinned(options));
        Assert.False(options.ContainsKey(AiSessionTitlesPolicy.PinField));
        Assert.Equal("low", options["reasoning_effort"]!.GetValue<string>());
    }

    [Fact]
    public void Malformed_pin_marker_fails_closed_and_unpinned_old_runs_read_false()
    {
        var malformed = new JsonObject { [AiSessionTitlesPolicy.PinField] = "yes" };
        var error = Assert.Throws<RuBackend.Providers.ProviderCatalogException>(
            () => AiSessionTitlesPolicy.TakePinned(malformed));
        Assert.Equal("provider_selection_invalid", error.Code);

        Assert.False(AiSessionTitlesPolicy.IsPinned(null));
        Assert.False(AiSessionTitlesPolicy.IsPinned(Pin("{}")));
        Assert.False(AiSessionTitlesPolicy.IsPinned(Pin("not json")));
    }

    [Fact]
    public void Usage_safe_code_matches_shared_context_reading_policy()
    {
        Assert.Equal(SessionUsageReplayPolicy.AiTitleUsageSafeCode, AiSessionTitlesPolicy.UsageSafeCode);
        Assert.Equal("ai_title_usage", AiSessionTitlesPolicy.UsageSafeCode);
    }

    private static SettingsSnapshot Snapshot(JsonObject raw) =>
        new(raw, "", "", "", "", "", "");

    private static AgentRunProviderSelection Pin(string json) =>
        new("Custom", "custom", "chat_completions", "https://provider.invalid/v1", "model-a", null, json, null);
}
