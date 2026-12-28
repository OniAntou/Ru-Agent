using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Persistence;
using RuAgent.Protocol.Subagents;
using RuBackend.Business;
using RuBackend.Business.Settings;
using RuBackend.Harness.Subagents;
using RuBackend.Providers;
using Xunit;

namespace RuBackend.Tests.Harness;

/// <summary>
/// Host-configured child model allowlist: an allowlisted route resolves without user-prompt
/// evidence, still validates against the signed-in catalog, prefers the parent backend,
/// reports ambiguity and catalog failures, and never falls back to another route.
/// </summary>
public sealed class SubagentModelAllowlistSelectionTests
{
    private static JsonObject Route(string backend, string model, string? effort = null)
    {
        var entry = new JsonObject { ["backend"] = backend, ["model"] = model };
        if (effort is not null) entry["reasoning_effort"] = effort;
        return entry;
    }

    private static JsonArray Allowed(params JsonObject[] routes) =>
        new(routes.Select(route => (JsonNode)route).ToArray());

    private const string Claude = "{\"data\":[{\"id\":\"claude-opus-4.5\"}]}";
    private const string Other = "{\"data\":[{\"id\":\"other-model\"}]}";
    private const string Gpt = "{\"data\":[{\"id\":\"gpt-5.6-luna\"}]}";

    [Fact]
    public async Task Allowlisted_route_resolves_without_prompt_mention_with_exact_pin_and_parent_unchanged()
    {
        await using var harness = await Harness.CreateAsync("Custom OpenAI", "main-model", "Inspect the parser",
            Allowed(Route("Custom OpenAI", "Claude Opus 4.5")), ["custom_api_key"]);
        harness.Handler.SetAll(Claude);

        var selected = await harness.Models.ResolveAsync(harness.RootRunId, SubagentRole.Coding, default, "Claude Opus 4.5");

        Assert.Equal("claude-opus-4.5", selected.Model);
        Assert.Equal("Custom OpenAI", selected.Backend);
        Assert.Equal("claude-opus-4.5", selected.ModelLabel);
        Assert.True(harness.Handler.ModelRequests > 0);
        Assert.Equal(harness.Parent, (await harness.Pins.GetAsync(harness.RootRunId, default))!.Selection);

        // Passing the allowlisted backend as provider_id (canonical or alias) selects the same route.
        var byBackend = await harness.Models.ResolveAsync(harness.RootRunId, SubagentRole.Coding, default,
            "Claude Opus 4.5", "Custom OpenAI");
        Assert.Equal("Custom OpenAI", byBackend.Backend);
        var byAlias = await harness.Models.ResolveAsync(harness.RootRunId, SubagentRole.Coding, default,
            "claude-opus-4.5", "custom");
        Assert.Equal("Custom OpenAI", byAlias.Backend);
        Assert.Equal(harness.Parent, (await harness.Pins.GetAsync(harness.RootRunId, default))!.Selection);
    }

    [Fact]
    public async Task Empty_or_absent_allowlist_keeps_the_user_prompt_evidence_rule()
    {
        await using var harness = await Harness.CreateAsync("Custom OpenAI", "main-model", "Inspect the parser",
            null, ["custom_api_key"]);
        harness.Handler.SetAll(Claude);

        var failure = await Assert.ThrowsAsync<SubagentConfigurationException>(() =>
            harness.Models.ResolveAsync(harness.RootRunId, SubagentRole.Coding, default, "Claude Opus 4.5"));
        Assert.Equal("subagent_model_user_request_required", failure.Code);
        Assert.Equal(0, harness.Handler.ModelRequests);

        // The existing prompt-evidence path still works with no allowlist.
        await using var evidenced = await Harness.CreateAsync("Custom OpenAI", "main-model",
            "Use Claude Opus 4.5 for the review", null, ["custom_api_key"]);
        evidenced.Handler.SetAll(Claude);
        var selected = await evidenced.Models.ResolveAsync(evidenced.RootRunId, SubagentRole.Review, default, "Claude Opus 4.5");
        Assert.Equal("claude-opus-4.5", selected.Model);
        Assert.Equal("Custom OpenAI", selected.Backend);
    }

    [Fact]
    public async Task Non_allowlisted_route_and_allowlisted_route_outside_signed_in_catalog_are_refused()
    {
        await using var harness = await Harness.CreateAsync("Custom OpenAI", "main-model", "Inspect the parser",
            Allowed(Route("Custom OpenAI", "other-model")), ["custom_api_key"]);
        harness.Handler.SetAll(Claude);
        var failure = await Assert.ThrowsAsync<SubagentConfigurationException>(() =>
            harness.Models.ResolveAsync(harness.RootRunId, SubagentRole.Coding, default, "Claude Opus 4.5"));
        Assert.Equal("subagent_model_user_request_required", failure.Code);
        Assert.Equal(0, harness.Handler.ModelRequests);

        // Allowlist names OpenAI only; the parent is Custom OpenAI and its catalog has the model,
        // but the allowlisted provider is signed out. No fallback to the parent's provider.
        await using var noFallback = await Harness.CreateAsync("Custom OpenAI", "main-model", "Inspect the parser",
            Allowed(Route("OpenAI", "Claude Opus 4.5")), ["custom_api_key"]);
        noFallback.Handler.SetAll(Claude);
        var unavailable = await Assert.ThrowsAsync<SubagentConfigurationException>(() =>
            noFallback.Models.ResolveAsync(noFallback.RootRunId, SubagentRole.Coding, default, "Claude Opus 4.5"));
        Assert.Equal("subagent_model_unavailable_signed_in", unavailable.Code);
        Assert.Equal(0, noFallback.Handler.ModelRequests);
        Assert.Equal(noFallback.Parent, (await noFallback.Pins.GetAsync(noFallback.RootRunId, default))!.Selection);

        // Prompt evidence still authorizes a non-allowlisted route, as before.
        await using var evidenced = await Harness.CreateAsync("Custom OpenAI", "main-model",
            "Use other-model please", Allowed(Route("OpenAI", "Claude Opus 4.5")), ["custom_api_key"]);
        evidenced.Handler.SetAll(Other);
        var selected = await evidenced.Models.ResolveAsync(evidenced.RootRunId, SubagentRole.Coding, default, "other-model");
        Assert.Equal("other-model", selected.Model);
        Assert.Equal("Custom OpenAI", selected.Backend);
    }

    [Fact]
    public async Task Allowlisted_route_catalog_failure_is_reported_as_catalog_unavailable()
    {
        await using var harness = await Harness.CreateAsync("Custom OpenAI", "main-model", "Inspect the parser",
            Allowed(Route("Custom OpenAI", "Claude Opus 4.5")), ["custom_api_key"]);
        harness.Handler.FailProvider = true;

        var failure = await Assert.ThrowsAsync<SubagentConfigurationException>(() =>
            harness.Models.ResolveAsync(harness.RootRunId, SubagentRole.Coding, default, "Claude Opus 4.5"));
        Assert.Equal("subagent_model_catalog_unavailable", failure.Code);
        Assert.Equal(harness.Parent, (await harness.Pins.GetAsync(harness.RootRunId, default))!.Selection);
    }

    [Fact]
    public async Task Allowlisted_route_prefers_parent_backend_and_fails_ambiguity_without_fallback()
    {
        // Both signed-in providers carry the model and both are allowlisted.
        var routes = Allowed(Route("OpenAI", "gpt-5.6-luna"), Route("Custom OpenAI", "gpt-5.6-luna"));
        await using var preferred = await Harness.CreateAsync("Custom OpenAI", "main-model", "Inspect the parser",
            routes, ["openai_api_key", "custom_api_key"]);
        preferred.Handler.SetAll(Gpt);
        var selected = await preferred.Models.ResolveAsync(preferred.RootRunId, SubagentRole.Coding, default, "gpt-5.6-luna");
        Assert.Equal("Custom OpenAI", selected.Backend);

        // The parent's backend is neither allowlisted provider: two choices remain ambiguous.
        await using var ambiguous = await Harness.CreateAsync("Anthropic", "parent-model", "Inspect the parser",
            routes, ["openai_api_key", "custom_api_key"]);
        ambiguous.Handler.SetAll(Gpt);
        var failure = await Assert.ThrowsAsync<SubagentConfigurationException>(() =>
            ambiguous.Models.ResolveAsync(ambiguous.RootRunId, SubagentRole.Coding, default, "gpt-5.6-luna"));
        Assert.Equal("subagent_model_provider_ambiguous", failure.Code);

        // Naming the allowlisted provider disambiguates without needing prompt evidence.
        var explicitProvider = await ambiguous.Models.ResolveAsync(ambiguous.RootRunId, SubagentRole.Coding, default,
            "gpt-5.6-luna", "openai");
        Assert.Equal("OpenAI", explicitProvider.Backend);
    }

    [Fact]
    public async Task Allowlisted_route_effort_is_pinned_and_unsupported_effort_fails_by_name()
    {
        const string withEfforts = "{\"data\":[{\"id\":\"claude-opus-4.5\",\"supported_parameters\":[\"reasoning_effort\"],\"reasoning_efforts\":[\"low\",\"high\"]}]}";
        await using var harness = await Harness.CreateAsync("Custom OpenAI", "main-model", "Inspect the parser",
            Allowed(Route("Custom OpenAI", "Claude Opus 4.5", "high")), ["custom_api_key"]);
        harness.Handler.SetAll(withEfforts);

        var selected = await harness.Models.ResolveAsync(harness.RootRunId, SubagentRole.Coding, default, "Claude Opus 4.5");
        Assert.Equal("high", selected.ReasoningEffort);
        Assert.Contains("\"reasoning_effort\":\"high\"", selected.RequestOptionsJson, StringComparison.Ordinal);

        await using var unsupported = await Harness.CreateAsync("Custom OpenAI", "main-model", "Inspect the parser",
            Allowed(Route("Custom OpenAI", "Claude Opus 4.5", "max")), ["custom_api_key"]);
        unsupported.Handler.SetAll(withEfforts);
        var failure = await Assert.ThrowsAsync<SubagentConfigurationException>(() =>
            unsupported.Models.ResolveAsync(unsupported.RootRunId, SubagentRole.Coding, default, "Claude Opus 4.5"));
        Assert.Equal("subagent_model_reasoning_unsupported", failure.Code);
    }

    [Fact]
    public async Task Overridden_child_pin_keeps_parent_advisor_marker()
    {
        await using var harness = await Harness.CreateAsync("Custom OpenAI", "main-model", "Inspect the parser",
            Allowed(Route("Custom OpenAI", "Claude Opus 4.5")), ["custom_api_key"],
            parentOptions: "{\"ru_tool_profile\":\"coding_v3\",\"_ru_advisor_v1\":{\"selected\":false}}");
        harness.Handler.SetAll(Claude);

        var selected = await harness.Models.ResolveAsync(harness.RootRunId, SubagentRole.Coding, default, "Claude Opus 4.5");

        var options = JsonNode.Parse(selected.RequestOptionsJson)!.AsObject();
        Assert.True(options.TryGetPropertyValue("_ru_advisor_v1", out var marker));
        Assert.False(marker!["selected"]!.GetValue<bool>());
    }

    private sealed class Harness : IAsyncDisposable
    {
        private Harness(BackendHarnessTestFixture fixture, Credentials credentials, Handler handler,
            SettingsStore settings, SqliteAgentRunProviderSelectionStore pins, AgentRunProviderSelection parent,
            RunId rootRunId, HttpClient http, ProviderCatalogService catalog, AgentProviderSnapshotFactory snapshots,
            SubagentModelSelectionProvider models)
        {
            Fixture = fixture;
            Credentials = credentials;
            Handler = handler;
            Settings = settings;
            Pins = pins;
            Parent = parent;
            RootRunId = rootRunId;
            Http = http;
            Catalog = catalog;
            Snapshots = snapshots;
            Models = models;
        }

        public BackendHarnessTestFixture Fixture { get; }
        public Credentials Credentials { get; }
        public Handler Handler { get; }
        public SettingsStore Settings { get; }
        public SqliteAgentRunProviderSelectionStore Pins { get; }
        public AgentRunProviderSelection Parent { get; }
        public RunId RootRunId { get; }
        public HttpClient Http { get; }
        public ProviderCatalogService Catalog { get; }
        public AgentProviderSnapshotFactory Snapshots { get; }
        public SubagentModelSelectionProvider Models { get; }

        public static async Task<Harness> CreateAsync(string parentBackend, string parentModel, string prompt,
            JsonArray? allowlist, string[] signedIn, string parentOptions = "{}")
        {
            var fixture = await BackendHarnessTestFixture.CreateAsync();
            var bytes = Encoding.UTF8.GetBytes(prompt);
            var run = await fixture.SeedRunAsync(payloads: [new(new("payload_" + new string('e', 32)),
                HarnessPayloadKind.UserPrompt, HarnessPayloadAudience.AuthenticatedClient | HarnessPayloadAudience.ModelContext,
                HarnessPayloadEncoding.Utf8Text, bytes.Length, bytes)]);
            var pins = new SqliteAgentRunProviderSelectionStore(fixture.Options);
            var parent = new AgentRunProviderSelection(parentBackend, AliasFor(parentBackend), ProtocolFor(parentBackend),
                BaseUriFor(parentBackend), parentModel, AccountFor(parentBackend), parentOptions, 1024,
                ModelLabel: parentModel, CallingMode: "native");
            await pins.PinAsync(run.Run.RunId, parent, default);
            var settings = new SettingsStore(DataPaths.Resolve(fixture.RootPath, fixture.RootPath, fixture.RootPath, fixture.RootPath));
            var current = (await settings.ReadAsync(default)) with
            {
                Backend = "Custom OpenAI",
                CustomModel = "main-model",
                CustomUrl = "https://fixture.invalid/v1",
            };
            var raw = current.Raw.DeepClone().AsObject();
            if (allowlist is not null) raw[SubagentModelAllowlist.Field] = allowlist.DeepClone();
            await settings.SaveAsync(current with { Raw = raw }, default);
            var credentials = new Credentials(signedIn);
            var handler = new Handler();
            var http = new HttpClient(handler);
            var catalog = new ProviderCatalogService(http, credentials, TimeProvider.System,
                Path.Combine(fixture.RootPath, "models-dev.json"));
            var snapshots = new AgentProviderSnapshotFactory(settings, credentials, catalog, pins, (_, _) => Task.FromResult(false));
            var models = new SubagentModelSelectionProvider(pins, settings, snapshots, fixture.PayloadStore, catalog, credentials);
            return new Harness(fixture, credentials, handler, settings, pins, parent, run.Run.RunId, http, catalog, snapshots, models);
        }

        private static string AliasFor(string backend) => backend switch
        {
            "Custom OpenAI" => "custom",
            "OpenAI" => "openai",
            "Anthropic" => "anthropic",
            _ => backend,
        };

        private static string ProtocolFor(string backend) => backend switch
        {
            "OpenAI" => "openai_responses",
            "Anthropic" => "anthropic_messages",
            _ => "chat_completions",
        };

        private static string BaseUriFor(string backend) => backend switch
        {
            "OpenAI" => "https://api.openai.com/v1/",
            "Anthropic" => "https://api.anthropic.com/v1/",
            _ => "https://fixture.invalid/v1/",
        };

        private static string? AccountFor(string backend) => backend switch
        {
            "Custom OpenAI" => "custom_api_key",
            "OpenAI" => "openai_api_key",
            "Anthropic" => "anthropic_api_key",
            _ => null,
        };

        public async ValueTask DisposeAsync()
        {
            await Snapshots.DisposeAsync();
            Http.Dispose();
            Catalog.Dispose();
            await Fixture.DisposeAsync();
        }
    }

    private sealed class Credentials(string[] accounts) : ICredentialStore
    {
        private readonly HashSet<string> _accounts = new(accounts, StringComparer.Ordinal);
        public Task<string?> GetAsync(string serviceName, string accountName, CancellationToken ct) =>
            Task.FromResult<string?>(_accounts.Contains(accountName) ? "synthetic-fixture-key" : null);
        public Task SetAsync(string serviceName, string accountName, string secret, CancellationToken ct) => throw new NotSupportedException();
        public Task DeleteAsync(string serviceName, string accountName, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class Handler : HttpMessageHandler
    {
        private const string ModelsDev = "{\"invalid:provider\":{\"api\":\"https://untrusted.invalid/v1\"}}";
        private readonly Dictionary<string, string> _modelsByHost = new(StringComparer.OrdinalIgnoreCase);
        public int ModelRequests;
        public bool FailProvider;

        public void SetAll(string modelsJson)
        {
            _modelsByHost["api.openai.com"] = modelsJson;
            _modelsByHost["api.anthropic.com"] = modelsJson;
            _modelsByHost["fixture.invalid"] = modelsJson;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!;
            if (uri.Host == "models.dev") return Ok(ModelsDev);
            ModelRequests++;
            if (FailProvider) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)
                { Content = new StringContent("{\"error\":\"fixture\"}") });
            return Ok(_modelsByHost.TryGetValue(uri.Host, out var body) ? body : "{\"data\":[]}");
        }

        private static Task<HttpResponseMessage> Ok(string body) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent(body) });
    }
}
