using System.Text.Json.Nodes;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Persistence;
using RuBackend.Business;
using RuBackend.Business.Settings;
using RuBackend.Harness;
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
            new JsonArray(Entry("Custom OpenAI", "a", "low"), Entry("Custom OpenAI", "b", "high")));

        var pin = ModelFallbackPolicy.ReadPinned(pinned);
        Assert.NotNull(pin);
        Assert.Equal(0, pin!.Hop);
        // The run's own model is dropped by its pair, whatever effort its row named.
        Assert.Equal([new ModelFallbackCandidate(new RunProviderIntent("Custom OpenAI", "b"), "high")], pin.Remaining);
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
    public async Task Root_pin_carries_four_fallbacks_in_order_and_strips_the_marker_from_the_wire()
    {
        var (pinned, bootstrap) = await PinWithFallbackChainAsync(new JsonArray(
            Entry("Custom OpenAI", "b"), Entry("Custom OpenAI", "c", "high"),
            Entry("Custom OpenAI", "d"), Entry("Custom OpenAI", "e")));

        var pin = ModelFallbackPolicy.ReadPinned(pinned);
        Assert.NotNull(pin);
        Assert.Equal(0, pin!.Hop);
        Assert.Equal(["b", "c", "d", "e"], pin.Remaining.Select(candidate => candidate.Intent.Model));
        Assert.Equal("high", pin.Remaining[1].ReasoningEffort);
        Assert.False(bootstrap.RequestOptions?.ContainsKey(ModelFallbackPolicy.PinField) ?? false);
    }

    [Fact]
    public void Settings_save_validates_and_normalizes_the_chain()
    {
        var raw = new JsonObject();
        ModelFallbackPolicy.Apply(new JsonObject
        {
            [ModelFallbackPolicy.SettingField] = new JsonArray(Entry("openai", "gpt-x", " high "), Entry("Anthropic", "claude-x", "default")),
        }, raw);
        var saved = ModelFallbackPolicy.Read(new SettingsSnapshot(raw, "OpenAI", "m", "m", "", "m", "m"));
        Assert.Equal([
            new ModelFallbackCandidate(new RunProviderIntent("OpenAI", "gpt-x"), "high"),
            new ModelFallbackCandidate(new RunProviderIntent("Anthropic", "claude-x")),
        ], saved);
        // "default" is stored as no choice, not as a level.
        Assert.False(((JsonObject)((JsonArray)raw[ModelFallbackPolicy.SettingField]!)[1]!).ContainsKey("reasoning_effort"));

        // A pair without an effort still saves: the provider default.
        ModelFallbackPolicy.Apply(new JsonObject
        {
            [ModelFallbackPolicy.SettingField] = new JsonArray(new JsonObject { ["backend"] = "OpenAI", ["model"] = "gpt-x" }),
        }, raw);
        Assert.Null(Assert.Single(ModelFallbackPolicy.Read(new SettingsSnapshot(raw, "OpenAI", "m", "m", "", "m", "m"))).ReasoningEffort);

        ModelFallbackPolicy.Apply(new JsonObject { [ModelFallbackPolicy.SettingField] = new JsonArray() }, raw);
        Assert.False(raw.ContainsKey(ModelFallbackPolicy.SettingField));

        // Four fallbacks save and read back in order; a fifth is refused.
        ModelFallbackPolicy.Apply(new JsonObject
        {
            [ModelFallbackPolicy.SettingField] = new JsonArray(Entry("OpenAI", "a"), Entry("OpenAI", "b"),
                Entry("OpenAI", "c"), Entry("OpenAI", "d")),
        }, raw);
        Assert.Equal(["a", "b", "c", "d"],
            ModelFallbackPolicy.Read(new SettingsSnapshot(raw, "OpenAI", "m", "m", "", "m", "m"))
                .Select(candidate => candidate.Intent.Model));

        foreach (var invalid in new JsonNode?[]
                 {
                     new JsonArray(Entry("OpenAI", "a"), Entry("OpenAI", "b"), Entry("OpenAI", "c"),
                         Entry("OpenAI", "d"), Entry("OpenAI", "e")),
                     new JsonArray(Entry("OpenAI", "a"), Entry("OpenAI", "a")),
                     // The same pair with another effort is still the same model twice.
                     new JsonArray(Entry("OpenAI", "a", "low"), Entry("OpenAI", "a", "high")),
                     new JsonArray(Entry("OpenAI", "a", new string('x', 33))),
                     new JsonArray(new JsonObject { ["backend"] = "OpenAI", ["model"] = "a", ["reasoning_effort"] = 3 }),
                     new JsonArray(new JsonObject { ["backend"] = "OpenAI", ["model"] = "a", ["effort"] = "high" }),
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
    public void A_marker_beyond_the_four_fallback_cap_does_not_parse()
    {
        // A fallback run's hop is 1..4 and its remaining list at most four minus the hop used.
        Assert.Null(ModelFallbackPolicy.ParseMarker(new JsonObject
        {
            ["hop"] = 1,
            ["remaining"] = new JsonArray(Entry("OpenAI", "a"), Entry("OpenAI", "b"),
                Entry("OpenAI", "c"), Entry("OpenAI", "d")),
        }));
        Assert.Null(ModelFallbackPolicy.ParseMarker(new JsonObject { ["hop"] = 2, ["remaining"] = new JsonArray(Entry("OpenAI", "a"), Entry("OpenAI", "b"), Entry("OpenAI", "c")) }));
        Assert.Null(ModelFallbackPolicy.ParseMarker(new JsonObject { ["hop"] = 5, ["remaining"] = new JsonArray() }));
        Assert.NotNull(ModelFallbackPolicy.ParseMarker(new JsonObject { ["hop"] = 4, ["remaining"] = new JsonArray() }));
        Assert.NotNull(ModelFallbackPolicy.ParseMarker(new JsonObject { ["hop"] = 3, ["remaining"] = new JsonArray(Entry("OpenAI", "a")) }));
        Assert.NotNull(ModelFallbackPolicy.ParseMarker(new JsonObject { ["hop"] = 1, ["remaining"] = new JsonArray(Entry("OpenAI", "a"), Entry("OpenAI", "b"), Entry("OpenAI", "c")) }));
        Assert.NotNull(ModelFallbackPolicy.ParseMarker(new JsonObject
        {
            ["hop"] = 0,
            ["remaining"] = new JsonArray(Entry("OpenAI", "a"), Entry("OpenAI", "b"), Entry("OpenAI", "c"), Entry("OpenAI", "d")),
        }));
    }

    [Fact]
    public void A_fallback_run_record_allows_four_hops_and_rejects_more()
    {
        var runId = new RunId("run_" + new string('a', 32));
        Assert.Equal(4, new RunModelFallback(runId, 4, "provider_quota_exhausted", []).Hop);
        Assert.Equal(3, new RunModelFallback(runId, 1, "provider_quota_exhausted",
            [new ModelFallbackCandidate(new RunProviderIntent("OpenAI", "b")),
             new ModelFallbackCandidate(new RunProviderIntent("OpenAI", "c")),
             new ModelFallbackCandidate(new RunProviderIntent("OpenAI", "d"))]).Remaining.Count);
        Assert.Throws<ArgumentOutOfRangeException>(() => new RunModelFallback(runId, 5, "provider_quota_exhausted", []));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RunModelFallback(runId, 0, "provider_quota_exhausted", []));
        Assert.Throws<ArgumentException>(() => new RunModelFallback(runId, 2, "provider_quota_exhausted",
            [new ModelFallbackCandidate(new RunProviderIntent("OpenAI", "b")),
             new ModelFallbackCandidate(new RunProviderIntent("OpenAI", "c")),
             new ModelFallbackCandidate(new RunProviderIntent("OpenAI", "d"))]));
    }

    [Fact]
    public void A_stored_chain_keeps_each_models_effort_across_the_database_round_trip()
    {
        var stored = new RunModelFallback(new RunId("run_" + new string('a', 32)), 1, "provider_quota_exhausted",
            [new ModelFallbackCandidate(new RunProviderIntent("OpenAI", "c"), "high")]);

        var read = RunModelFallback.DeserializeRemaining(stored.SerializeRemaining());

        Assert.Equal("high", Assert.Single(read).ReasoningEffort);
        // A chain stored before efforts were kept reads as the provider default.
        Assert.Null(Assert.Single(RunModelFallback.DeserializeRemaining("""[{"backend":"OpenAI","model":"c"}]""")).ReasoningEffort);
    }

    [Fact]
    public void A_fallback_run_takes_the_effort_its_source_chain_chose_for_it()
    {
        var source = new ModelFallbackPin(0, [
            new ModelFallbackCandidate(new RunProviderIntent("OpenAI", "b"), "high"),
            new ModelFallbackCandidate(new RunProviderIntent("OpenAI", "c")),
        ]);

        Assert.Equal("high", ModelFallbackPolicy.EffortFor(source, new RunProviderIntent("OpenAI", "b")));
        Assert.Equal("default", ModelFallbackPolicy.EffortFor(source, new RunProviderIntent("OpenAI", "c")));
        Assert.Null(ModelFallbackPolicy.EffortFor(source, new RunProviderIntent("OpenAI", "d")));
    }

    [Theory]
    // The chat saved "low" for model a; the fallback row's own choice wins, and no choice is the default.
    [InlineData("high", true, "high")]
    [InlineData(null, true, null)]
    // A level the model does not offer skips the candidate instead of pinning another level.
    [InlineData("max", false, null)]
    public async Task A_fallback_candidate_pins_its_own_effort_not_the_chats(
        string? effort, bool pinnable, string? wireEffort)
    {
        var store = new SettingsStore(DataPaths.Resolve(_root, _root, _root, _root));
        var current = await store.ReadAsync(default);
        current = current with { Backend = "Custom OpenAI", CustomModel = "a", CustomUrl = "https://provider.invalid/v1" };
        await store.SaveAsync(ProviderReasoningPreferences.Save(current, "low", ProviderSelection.From(current)), default);
        current = await store.ReadAsync(default);
        await using var harness = await BackendHarnessTestFixture.CreateAsync();
        var credentials = new Credentials();
        var catalog = new ProviderCatalogService(new HttpClient(new Handler()), credentials, TimeProvider.System);
        await using var factory = new AgentProviderSnapshotFactory(
            store, credentials, catalog, new SqliteAgentRunProviderSelectionStore(harness.Options), (_, _) => Task.FromResult(false));
        var candidate = new ModelFallbackCandidate(new RunProviderIntent("Custom OpenAI", "a"), effort);

        Assert.Equal(pinnable, await new SnapshotModelFallbackCandidates(factory)
            .IsPinnableAsync(current, candidate, needsImageInput: false, default));
        if (!pinnable) return;
        var described = await factory.DescribeSelectionAsync(
            AdvisorPolicy.CandidateFor(current, "Custom OpenAI", "a"), default, requireCatalogModel: true,
            reasoningEffort: candidate.ReasoningEffort ?? "default");
        var options = JsonNode.Parse(described.RequestOptionsJson)!.AsObject();
        Assert.Equal(wireEffort, options["reasoning_effort"]?.GetValue<string>());
    }

    [Fact]
    public async Task A_fallback_run_pins_the_effort_its_source_chain_named_and_carries_the_rest()
    {
        var store = new SettingsStore(DataPaths.Resolve(_root, _root, _root, _root));
        var current = await store.ReadAsync(default);
        current = current with { Backend = "Custom OpenAI", CustomModel = "a", CustomUrl = "https://provider.invalid/v1" };
        // The chat saved "low" for model a; the fallback row chose "high".
        await store.SaveAsync(ProviderReasoningPreferences.Save(current, "low", ProviderSelection.From(current)), default);
        await using var harness = await BackendHarnessTestFixture.CreateAsync();
        var source = await harness.SeedRunAsync();
        var selections = new SqliteAgentRunProviderSelectionStore(harness.Options);
        var options = new JsonObject
        {
            [ModelFallbackPolicy.PinField] = ModelFallbackPolicy.Marker(0, [
                new ModelFallbackCandidate(new RunProviderIntent("Custom OpenAI", "a"), "high"),
                new ModelFallbackCandidate(new RunProviderIntent("Custom OpenAI", "b"), "low"),
            ]),
        };
        await selections.PinAsync(source.Run.RunId, new AgentRunProviderSelection("Custom OpenAI", "custom",
            "openai_chat_completions", "https://provider.invalid/v1", "z", null, options.ToJsonString(), null, "z",
            "native", 32_000, "provider_catalog", "catalog-test-v1", 4096), default);
        var seeded = source.Run;
        // A fallback follows its session's newest run once that run has failed.
        await new AgentRunFailureTransition(harness.EventStore).FailAsync(seeded.RunId, "provider_quota_exhausted", default);
        var fallbackRun = new AgentRun(new RunId("run_" + new string('2', 32)), seeded.SessionId, seeded.WorkspaceId,
            new HarnessRunStatus(HarnessRunState.Created), 0, 1, 1, 0, 0, seeded.Preset, 1, seeded.PolicySnapshotSha256,
            seeded.CreatedAt.AddSeconds(1), seeded.UpdatedAt.AddSeconds(1));
        var created = await harness.EventStore.TryCreateRunAsync(new NewAgentRun(fallbackRun,
            [new HarnessEventIntent(new EventId("evt_" + new string('2', 32)), HarnessEventKind.RunStateChanged)],
            [], [], new RunCreationIdentity(new string('e', 64), new string('f', 64), 1),
            new RunProviderIntent("Custom OpenAI", "a"),
            new RunModelFallback(seeded.RunId, 1, "provider_quota_exhausted",
                [new ModelFallbackCandidate(new RunProviderIntent("Custom OpenAI", "b"), "low")])), default);
        Assert.Equal(CreateRunOutcome.Created, created.Outcome);
        var credentials = new Credentials();
        var catalog = new ProviderCatalogService(new HttpClient(new Handler()), credentials, TimeProvider.System);
        await using var factory = new AgentProviderSnapshotFactory(
            store, credentials, catalog, selections, (_, _) => Task.FromResult(false));

        var bootstrap = await factory.GetAsync(fallbackRun.RunId, default);

        Assert.Equal("high", bootstrap.RequestOptions?["reasoning_effort"]?.GetValue<string>());
        var pin = ModelFallbackPolicy.ReadPinned((await selections.GetAsync(fallbackRun.RunId, default))!.Selection);
        Assert.Equal(1, pin!.Hop);
        Assert.Equal("low", Assert.Single(pin.Remaining).ReasoningEffort);
    }

    private static JsonObject Entry(string backend, string model, string? effort = null)
    {
        var entry = new JsonObject { ["backend"] = backend, ["model"] = model };
        if (effort is not null) entry["reasoning_effort"] = effort;
        return entry;
    }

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
