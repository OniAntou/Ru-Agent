using System.Text.Json.Nodes;
using RuAgent.Harness.Core;
using RuAgent.Harness.Persistence;
using RuBackend.Business;
using RuBackend.Business.Settings;
using RuBackend.Providers;
using RuBackend.Tests.Harness;
using Xunit;

namespace RuBackend.Tests.Providers;

/// <summary>
/// ADR 0066: a new root run pins the saved fallback chain without its own model, a run of a
/// user without a chain pins nothing new, and the marker never reaches the provider.
/// </summary>
public sealed partial class AgentProviderSnapshotTests
{
    [Fact]
    public async Task Root_pin_records_the_saved_chain_without_its_own_model_and_strips_it_from_the_wire()
    {
        var (pinned, bootstrap) = await PinWithFallbackChainAsync(
            new JsonArray(Entry("Custom OpenAI", "a"), Entry("Custom OpenAI", "b")));

        var pin = ModelFallbackPolicy.ReadPinned(pinned);
        Assert.NotNull(pin);
        Assert.Equal(0, pin!.Hop);
        Assert.Equal([new RunProviderIntent("Custom OpenAI", "b")], pin.Remaining);
        Assert.False(bootstrap.RequestOptions?.ContainsKey(ModelFallbackPolicy.PinField) ?? false);
    }

    [Fact]
    public async Task Root_pin_without_a_saved_chain_has_no_fallback_marker()
    {
        var (pinned, _) = await PinWithFallbackChainAsync(null);

        Assert.Null(ModelFallbackPolicy.ReadPinned(pinned));
        Assert.DoesNotContain(ModelFallbackPolicy.PinField, pinned!.RequestOptionsJson, StringComparison.Ordinal);
    }

    [Fact]
    public void Settings_save_validates_and_normalizes_the_chain()
    {
        var raw = new JsonObject();
        ModelFallbackPolicy.Apply(new JsonObject
        {
            [ModelFallbackPolicy.SettingField] = new JsonArray(Entry("openai", "gpt-x"), Entry("Anthropic", "claude-x")),
        }, raw);
        var saved = ModelFallbackPolicy.Read(new SettingsSnapshot(raw, "OpenAI", "m", "m", "", "m", "m"));
        Assert.Equal([new RunProviderIntent("OpenAI", "gpt-x"), new RunProviderIntent("Anthropic", "claude-x")], saved);

        ModelFallbackPolicy.Apply(new JsonObject { [ModelFallbackPolicy.SettingField] = new JsonArray() }, raw);
        Assert.False(raw.ContainsKey(ModelFallbackPolicy.SettingField));

        foreach (var invalid in new JsonNode?[]
                 {
                     new JsonArray(Entry("OpenAI", "a"), Entry("OpenAI", "b"), Entry("OpenAI", "c")),
                     new JsonArray(Entry("OpenAI", "a"), Entry("OpenAI", "a")),
                     new JsonArray(Entry("not-a-provider", "a")),
                     new JsonArray(new JsonObject { ["backend"] = "OpenAI" }),
                     JsonValue.Create("OpenAI/a"),
                 })
        {
            Assert.Throws<ArgumentException>(() =>
                ModelFallbackPolicy.Apply(new JsonObject { [ModelFallbackPolicy.SettingField] = invalid }, new JsonObject()));
        }
    }

    [Theory]
    [InlineData("provider_quota_exhausted", true)]
    [InlineData("provider_payment_required", true)]
    [InlineData("provider_rate_limited", true)]
    [InlineData("provider_timeout", false)]
    [InlineData("provider_server_error", false)]
    [InlineData("provider_auth", false)]
    [InlineData(null, false)]
    public void Only_limit_codes_are_eligible(string? code, bool eligible) =>
        Assert.Equal(eligible, ModelFallbackPolicy.IsEligibleCode(code));

    [Fact]
    public void A_marker_beyond_the_three_model_cap_does_not_parse()
    {
        Assert.Null(ModelFallbackPolicy.ParseMarker(new JsonObject
        {
            ["hop"] = 1,
            ["remaining"] = new JsonArray(Entry("OpenAI", "a"), Entry("OpenAI", "b")),
        }));
        Assert.Null(ModelFallbackPolicy.ParseMarker(new JsonObject { ["hop"] = 3, ["remaining"] = new JsonArray() }));
        Assert.NotNull(ModelFallbackPolicy.ParseMarker(new JsonObject { ["hop"] = 2, ["remaining"] = new JsonArray() }));
    }

    private static JsonObject Entry(string backend, string model) => new() { ["backend"] = backend, ["model"] = model };

    private async Task<(AgentRunProviderSelection? Pinned, RuAgent.Runtime.Adapters.Bootstrap.ProviderBootstrapData Bootstrap)>
        PinWithFallbackChainAsync(JsonArray? chain)
    {
        var store = new SettingsStore(DataPaths.Resolve(_root, _root, _root, _root));
        var current = await store.ReadAsync(default);
        var raw = current.Raw.DeepClone().AsObject();
        if (chain is not null) raw[ModelFallbackPolicy.SettingField] = chain;
        await store.SaveAsync(current with
        { Raw = raw, Backend = "Custom OpenAI", CustomModel = "a", CustomUrl = "https://provider.invalid/v1" }, default);
        await using var harness = await BackendHarnessTestFixture.CreateAsync();
        var run = await harness.SeedRunAsync();
        var credentials = new Credentials();
        var catalog = new ProviderCatalogService(new HttpClient(new Handler()), credentials, TimeProvider.System);
        var selections = new SqliteAgentRunProviderSelectionStore(harness.Options);
        await using var factory = new AgentProviderSnapshotFactory(
            store, credentials, catalog, selections, (_, _) => Task.FromResult(false));

        var bootstrap = await factory.GetAsync(run.Run.RunId, default);
        return ((await selections.GetAsync(run.Run.RunId, default))!.Selection, bootstrap);
    }
}
