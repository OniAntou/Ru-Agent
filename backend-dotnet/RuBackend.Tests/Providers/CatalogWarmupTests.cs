using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using RuBackend.Business;
using RuBackend.Business.Settings;
using RuBackend.Providers;
using RuBackend.Providers.ChatGptPlan;
using Xunit;

namespace RuBackend.Tests.Providers;

/// <summary>
/// The Host loads the picker's model lists as it starts: the selected provider first, then
/// each provider with a stored key, into the cache the listing reads, and only on the
/// user's own data root.
/// </summary>
public sealed class CatalogWarmupTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ru-catalog-warmup-" + Guid.NewGuid().ToString("N"));
    private readonly List<IDisposable> _disposables = [];

    [Fact]
    public async Task Warms_the_selected_provider_first_then_each_one_with_a_key()
    {
        var (warmup, _, settings, _) = await CreateAsync(keys: ["prov007_api_key", "openrouter_api_key", "anthropic_api_key"]);

        var aliases = await warmup.ProvidersToWarmAsync(settings, default);

        Assert.Equal(["models.dev:openrouter", "anthropic", "models.dev:prov007"], aliases);
    }

    [Fact]
    public async Task After_warmup_the_listing_reads_the_cache_without_a_fetch()
    {
        var (warmup, catalog, settings, handler) = await CreateAsync(keys: ["openrouter_api_key"]);

        await warmup.WarmAsync(default);
        var fetched = handler.Requests;
        var listed = await catalog.GetAsync("models.dev:openrouter", settings, false, default, serveStale: true);

        Assert.Equal(1, fetched);
        Assert.Equal(1, handler.Requests);
        Assert.Equal(["model-1"], listed.Models);
    }

    [Fact]
    public async Task A_failing_provider_does_not_stop_the_warmup()
    {
        var (warmup, _, _, handler) = await CreateAsync(keys: ["openrouter_api_key", "prov007_api_key"]);
        handler.Fail = true;

        await warmup.WarmAsync(default);

        Assert.Equal(2, handler.Requests);
    }

    [Theory]
    [InlineData(null, null, true)]
    [InlineData("D:\\isolated", null, false)]
    [InlineData(null, "0", false)]
    public void Runs_only_on_the_users_own_data_root(string? dataRoot, string? flag, bool enabled)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["RU_DATA_ROOT"] = dataRoot,
            ["RU_CATALOG_WARMUP"] = flag,
        }).Build();

        Assert.Equal(enabled, ProviderCatalogWarmupService.IsEnabled(configuration));
    }

    private async Task<(ProviderCatalogWarmupService, ProviderCatalogService, SettingsSnapshot, Handler)> CreateAsync(string[] keys)
    {
        Directory.CreateDirectory(_root);
        var cacheFile = Path.Combine(_root, "models-dev.json");
        var entries = Enumerable.Range(0, 60).Select(i => $"\"prov{i:000}\":{{\"api\":\"https://prov{i:000}.example/v1\"}}");
        var providers = "{\"openrouter\":{\"api\":\"https://openrouter.ai/api/v1\"}," + string.Join(",", entries) + "}";
        await File.WriteAllTextAsync(cacheFile, $$"""{"fetched_at":"2099-01-01T00:00:00+00:00","payload":{{providers}}}""");
        var store = new SettingsStore(DataPaths.Resolve(_root, _root, _root, _root));
        await store.SaveAsync((await store.ReadAsync(default)) with { Backend = "models.dev:openrouter", Model = "model-1" }, default);

        var credentials = new Keys(keys);
        var handler = new Handler();
        var catalog = new ProviderCatalogService(new HttpClient(handler), credentials, TimeProvider.System, cacheFile);
        var plan = new ChatGptPlanSession(credentials, new HttpClient(new Handler()), TimeProvider.System);
        _disposables.Add(catalog);
        _disposables.Add(plan);
        var warmup = new ProviderCatalogWarmupService(
            catalog, store, credentials, plan, new ConfigurationBuilder().Build(), NullLogger<ProviderCatalogWarmupService>.Instance);
        return (warmup, catalog, await store.ReadAsync(default), handler);
    }

    public void Dispose()
    {
        foreach (var d in _disposables) d.Dispose();
        SqliteTestPools.ClearHarnessDatabase(DataPaths.Resolve(_root, _root, _root, _root).AgentHarnessDatabase);
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    private sealed class Keys(string[] accounts) : ICredentialStore
    {
        public Task<string?> GetAsync(string s, string a, CancellationToken c) =>
            Task.FromResult<string?>(accounts.Contains(a) ? "key" : null);
        public Task SetAsync(string s, string a, string v, CancellationToken c) => throw new NotSupportedException();
        public Task DeleteAsync(string s, string a, CancellationToken c) => throw new NotSupportedException();
    }

    private sealed class Handler : HttpMessageHandler
    {
        private int _requests;
        public bool Fail;
        public int Requests => Volatile.Read(ref _requests);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken c)
        {
            Interlocked.Increment(ref _requests);
            return Task.FromResult(Fail
                ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"data":[{"id":"model-1"}]}""") });
        }
    }
}
