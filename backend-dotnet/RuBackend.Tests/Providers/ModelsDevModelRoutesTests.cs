using System.Text;
using System.Text.Json.Nodes;
using RuAgent.Harness.Persistence;
using RuAgent.Runtime.Adapters.Bootstrap;
using RuBackend.Business;
using RuBackend.Business.Settings;
using RuBackend.Providers;
using RuBackend.Tests.Harness;
using Xunit;

namespace RuBackend.Tests.Providers;

/// <summary>
/// A Models.dev model whose own <c>provider</c> declaration names another protocol or root
/// than its entry's is pinned and called over that route (ADR 0052).
/// </summary>
public sealed class ModelsDevModelRoutesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ru-model-routes-test-" + Guid.NewGuid().ToString("N"));

    private const string Go = "https://opencode.ai/inference/go/openai/v1";

    private const string Catalog = """
        {
          "opencode-go": {"npm": "@ai-sdk/openai-compatible", "api": "https://opencode.ai/inference/go/openai/v1",
            "models": {
              "muse": {"id": "muse", "reasoning_options": [{"type": "effort", "values": ["low", "high"]}],
                "limit": {"context": 1048576, "output": 270000},
                "provider": {"npm": "@ai-sdk/openai", "api": "https://opencode.ai/inference/go/openai/v1"}},
              "claude": {"id": "claude", "reasoning_options": [{"type": "effort", "values": ["low", "high"]}],
                "limit": {"context": 200000, "output": 64000},
                "provider": {"npm": "@ai-sdk/anthropic", "api": "https://opencode.ai/inference/go/anthropic/v1"}},
              "gem": {"id": "gem", "provider": {"npm": "@ai-sdk/google", "api": "https://opencode.ai/inference/go/google/v1beta"}},
              "plain": {"id": "plain", "reasoning_options": [{"type": "effort", "values": ["high"]}]},
              "same": {"id": "same", "provider": {"api": "https://opencode.ai/inference/go/openai/v1"}},
              "elsewhere": {"id": "elsewhere", "provider": {"npm": "@ai-sdk/anthropic", "api": "https://other.example/anthropic/v1"}},
              "plaintext": {"id": "plaintext", "provider": {"npm": "@ai-sdk/anthropic", "api": "http://opencode.ai/inference/go/anthropic/v1"}},
              "shaped": {"id": "shaped", "provider": {"shape": "responses"}}
            }},
          "gw": {"npm": "@ai-sdk/openai-compatible", "api": "https://gw.example/v1",
            "models": {
              "gpt": {"id": "gpt", "reasoning_options": [{"type": "effort", "values": ["low", "max"]}],
                "provider": {"npm": "@ai-sdk/openai", "api": "https://gw.example/openai/v1"}}
            }}
        }
        """;

    [Fact]
    public void Only_declarations_ru_can_speak_on_the_entrys_own_host_become_routes()
    {
        var provider = Assert.Single(ModelsDevCatalogParser.Parse(Catalog), entry => entry.Id == "opencode-go");
        var routes = provider.ModelRoutes!;

        Assert.Equal(new ModelsDevModelRoute(ProviderProtocols.OpenAiResponses, Go), routes["muse"]);
        Assert.Equal(new ModelsDevModelRoute(ProviderProtocols.AnthropicMessages, "https://opencode.ai/inference/go/anthropic/v1"),
            routes["claude"]);
        Assert.Equal(new ModelsDevModelRoute(ProviderProtocols.OpenAiResponses, Go), routes["shaped"]);
        // A package Ru cannot speak, the entry's own route, another host and plain http all
        // leave the model on its entry's route.
        Assert.Equal(["claude", "muse", "shaped"], routes.Keys.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("muse", ProviderProtocols.OpenAiResponses, Go + "/responses")]
    [InlineData("claude", ProviderProtocols.AnthropicMessages, "https://opencode.ai/inference/go/anthropic/v1/messages")]
    [InlineData("gem", ProviderProtocols.ChatCompletions, Go + "/chat/completions")]
    [InlineData("elsewhere", ProviderProtocols.ChatCompletions, Go + "/chat/completions")]
    public void A_selection_is_routed_by_its_models_declaration(string model, string protocol, string endpoint)
    {
        var providers = ModelsDevCatalogParser.Parse(Catalog);
        var selection = ProviderSelection.From(Settings(model), providers);

        var routed = selection.RoutedBy(Assert.Single(providers, entry => entry.Id == "opencode-go"));

        Assert.Equal(protocol, routed.Protocol);
        Assert.Equal(new Uri(endpoint), routed.CompletionUri);
        // The entry's own selection, which lists models and keys saved efforts, is unchanged.
        Assert.Equal(ProviderProtocols.ChatCompletions, selection.Protocol);
        Assert.Equal(selection.Account, routed.Account);
    }

    [Fact]
    public async Task Effort_levels_take_the_shape_of_the_models_route()
    {
        var catalog = new ProviderCatalogService(new HttpClient(new Listing()), new Keyed(), TimeProvider.System, await CacheAsync());

        var snapshot = await catalog.GetAsync("models.dev:opencode-go", Settings("muse"), true, default);

        Assert.Equal("ok", snapshot.Status);
        var muse = Assert.Single(snapshot.Catalog, entry => entry.Id == "muse");
        Assert.Equal(ProviderProtocols.OpenAiResponses, muse.Protocol);
        var high = ProviderReasoningPreferences.Resolve(snapshot, "muse", "high");
        Assert.Equal("""{"reasoning":{"effort":"high"}}""", high.ToJsonString());
        // A Responses snapshot takes exactly that shape.
        _ = new ProviderBootstrapData("models.dev:opencode-go", ProviderProtocols.OpenAiResponses,
            new Uri(Go + "/responses"), "muse", "synthetic", high, 1024);
        // A Messages gateway gets no levels, like every other one.
        var claude = Assert.Single(snapshot.Catalog, entry => entry.Id == "claude");
        Assert.Equal(CatalogReasoningStates.Unknown, claude.Reasoning.State);
        Assert.Equal(ProviderProtocols.AnthropicMessages, claude.Protocol);
        // An unrouted model keeps chat-completions fields.
        Assert.Equal("""{"reasoning_effort":"high"}""",
            ProviderReasoningPreferences.Resolve(snapshot, "plain", "high").ToJsonString());
    }

    [Theory]
    [InlineData("opencode-go", "muse", "high", ProviderProtocols.OpenAiResponses, Go, Go + "/responses",
        """{"reasoning":{"effort":"high"}}""")]
    [InlineData("opencode-go", "muse", null, ProviderProtocols.OpenAiResponses, Go, Go + "/responses", "{}")]
    [InlineData("opencode-go", "claude", null, ProviderProtocols.AnthropicMessages, "https://opencode.ai/inference/go/anthropic/v1",
        "https://opencode.ai/inference/go/anthropic/v1/messages", "{}")]
    [InlineData("opencode-go", "plain", "high", ProviderProtocols.ChatCompletions, Go, Go + "/chat/completions",
        """{"reasoning_effort":"high"}""")]
    // Another gateway whose model sits at its own root: the list still comes from the entry's.
    [InlineData("gw", "gpt", "max", ProviderProtocols.OpenAiResponses, "https://gw.example/openai/v1",
        "https://gw.example/openai/v1/responses", """{"reasoning":{"effort":"max"}}""")]
    public async Task A_run_pins_and_sends_its_models_own_route(
        string providerId, string model, string? effort, string protocol, string baseUri, string endpoint, string options)
    {
        var cache = await CacheAsync();
        var store = new SettingsStore(DataPaths.Resolve(_root, _root, _root, _root));
        var saved = (await store.ReadAsync(default)) with { Backend = "models.dev:" + providerId, Model = model };
        if (effort is not null)
            saved = ProviderReasoningPreferences.Save(saved, effort, ProviderSelection.From(saved, ModelsDevCatalogParser.Parse(Catalog)));
        await store.SaveAsync(saved, default);
        var credentials = new Keyed();
        var listing = new Listing();
        var catalog = new ProviderCatalogService(new HttpClient(listing), credentials, TimeProvider.System, cache);
        await using var harness = await BackendHarnessTestFixture.CreateAsync();
        var run = await harness.SeedRunAsync();
        var pins = new SqliteAgentRunProviderSelectionStore(harness.Options);
        await using var factory = new AgentProviderSnapshotFactory(store, credentials, catalog, pins, (_, _) => Task.FromResult(false));

        var bootstrap = await factory.GetAsync(run.Run.RunId, default);

        Assert.Equal(protocol, bootstrap.Protocol);
        Assert.Equal(new Uri(endpoint), bootstrap.Endpoint);
        Assert.Equal(options, bootstrap.RequestOptions?.ToJsonString() ?? "{}");
        // OpenCode Go's conversation id travels on every protocol.
        Assert.Equal(providerId == "opencode-go" ? ProviderOverrides.OpencodeSessionHeader : null, bootstrap.SessionHeaderName);
        var pin = (await pins.GetAsync(run.Run.RunId, default))?.Selection;
        Assert.Equal(protocol, pin?.Protocol);
        Assert.Equal(new Uri(baseUri), new Uri(pin!.BaseUri));
        Assert.Equal(providerId + "_api_key", pin.Account);

        // A second load rebuilds the same identity from the pin alone.
        await using var again = new AgentProviderSnapshotFactory(store, credentials, catalog, pins, (_, _) => Task.FromResult(false));
        var rebuilt = await again.GetAsync(run.Run.RunId, default);
        Assert.Equal(protocol, rebuilt.Protocol);
        Assert.Equal(new Uri(endpoint), rebuilt.Endpoint);
        Assert.Equal(options, rebuilt.RequestOptions?.ToJsonString() ?? "{}");
        // Only the entries' own lists were read, never {model root}/models.
        Assert.Empty(listing.Unexpected);
    }

    private async Task<string> CacheAsync()
    {
        Directory.CreateDirectory(_root);
        var filler = string.Join(",", Enumerable.Range(0, 60)
            .Select(i => $"\"prov{i:000}\":{{\"api\":\"https://prov{i:000}.example/v1\"}}"));
        var payload = Catalog.Trim().TrimEnd('}') + "," + filler + "}";
        var cache = Path.Combine(_root, "models-dev.json");
        await File.WriteAllTextAsync(cache, $$"""{"fetched_at":"2099-01-01T00:00:00+00:00","payload":{{payload}}}""");
        return cache;
    }

    private static SettingsSnapshot Settings(string model) =>
        new(new JsonObject(), "models.dev:opencode-go", model, "default", "http://localhost:8000/v1", "", "");

    public void Dispose()
    {
        SqliteTestPools.ClearHarnessDatabase(DataPaths.Resolve(_root, _root, _root, _root).AgentHarnessDatabase);
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    private sealed class Keyed : ICredentialStore
    {
        public Task<string?> GetAsync(string serviceName, string accountName, CancellationToken cancellationToken) =>
            Task.FromResult<string?>("synthetic-stored-key");
        public Task SetAsync(string serviceName, string accountName, string secret, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task DeleteAsync(string serviceName, string accountName, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    /// <summary>
    /// The entries' live model lists: OpenCode Go's beside its protocol root, and the
    /// other gateway's under its entry root. Any other request is recorded and refused.
    /// </summary>
    private sealed class Listing : HttpMessageHandler
    {
        public List<Uri> Unexpected { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.RequestUri?.AbsoluteUri switch
            {
                "https://opencode.ai/inference/go/v1/models" =>
                    """{"data":[{"id":"muse"},{"id":"claude"},{"id":"plain"},{"id":"gem"}]}""",
                "https://gw.example/v1/models" => """{"data":[{"id":"gpt"}]}""",
                _ => null,
            };
            if (body is null)
            {
                lock (Unexpected) Unexpected.Add(request.RequestUri!);
                return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
            }

            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            });
        }
    }
}
