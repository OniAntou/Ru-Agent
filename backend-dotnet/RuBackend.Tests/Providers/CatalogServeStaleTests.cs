using System.Net;
using RuBackend.Business;
using RuBackend.Business.Settings;
using RuBackend.Providers;
using Xunit;

namespace RuBackend.Tests.Providers;

/// <summary>
/// The model listing answers with a list that worked before while one background fetch
/// replaces it; a list that never loaded or last failed is still awaited, and callers that
/// do not ask for this (run pinning, checks) keep awaiting a stale list.
/// </summary>
public sealed class CatalogServeStaleTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ru-catalog-stale-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task A_stale_list_answers_at_once_and_one_background_fetch_replaces_it()
    {
        var (catalog, settings, handler, clock) = await CreateAsync();
        var first = await catalog.GetAsync(settings, false, default, serveStale: true);
        Assert.Equal(["model-1"], first.Models);

        clock.Advance(TimeSpan.FromMinutes(6));
        handler.Hold();
        var reads = await Task.WhenAll(Enumerable.Range(0, 5)
            .Select(_ => catalog.GetAsync(settings, false, default, serveStale: true)));

        Assert.All(reads, r => Assert.Equal(["model-1"], r.Models));
        Assert.All(reads, r => Assert.True(r.Stale));
        handler.Release("model-2");
        await handler.WaitForRequestsAsync(2);
        await WaitUntilAsync(async () =>
            (await catalog.GetAsync(settings, false, default, serveStale: true)).Models.SequenceEqual(["model-2"]));
        Assert.Equal(2, handler.Requests);
    }

    [Fact]
    public async Task Callers_that_did_not_ask_still_await_a_stale_list()
    {
        var (catalog, settings, handler, clock) = await CreateAsync();
        await catalog.GetAsync(settings, false, default);
        clock.Advance(TimeSpan.FromMinutes(6));
        handler.Next = "model-2";

        var awaited = await catalog.GetAsync(settings, false, default);

        Assert.Equal(["model-2"], awaited.Models);
    }

    [Fact]
    public async Task A_refresh_and_a_list_that_never_loaded_are_awaited()
    {
        var (catalog, settings, handler, clock) = await CreateAsync();
        var cold = await catalog.GetAsync(settings, false, default, serveStale: true);
        Assert.Equal(["model-1"], cold.Models);

        clock.Advance(TimeSpan.FromMinutes(6));
        handler.Next = "model-2";
        var refreshed = await catalog.GetAsync(settings, true, default, serveStale: true);

        Assert.Equal(["model-2"], refreshed.Models);
    }

    [Fact]
    public async Task A_list_whose_last_fetch_failed_is_awaited_not_served()
    {
        var (catalog, settings, handler, clock) = await CreateAsync();
        await catalog.GetAsync(settings, false, default, serveStale: true);
        clock.Advance(TimeSpan.FromMinutes(6));
        handler.FailNext = true;
        var failed = await catalog.GetAsync(settings, true, default);
        Assert.Equal("error", failed.Status);

        clock.Advance(TimeSpan.FromSeconds(31));
        handler.Next = "model-3";
        var retried = await catalog.GetAsync(settings, false, default, serveStale: true);

        Assert.Equal("ok", retried.Status);
        Assert.Equal(["model-3"], retried.Models);
    }

    [Fact]
    public async Task A_cancelled_read_does_not_cancel_the_background_fetch()
    {
        var (catalog, settings, handler, clock) = await CreateAsync();
        await catalog.GetAsync(settings, false, default, serveStale: true);
        clock.Advance(TimeSpan.FromMinutes(6));
        handler.Hold();
        using (var cancel = new CancellationTokenSource())
        {
            await catalog.GetAsync(settings, false, cancel.Token, serveStale: true);
            cancel.Cancel();
        }

        handler.Release("model-2");
        await WaitUntilAsync(async () =>
            (await catalog.GetAsync(settings, false, default, serveStale: true)).Models.SequenceEqual(["model-2"]));
    }

    private async Task<(ProviderCatalogService, SettingsSnapshot, GatedHandler, Clock)> CreateAsync()
    {
        Directory.CreateDirectory(_root);
        var cacheFile = Path.Combine(_root, "models-dev.json");
        // A cache is trusted only when it looks like the real list, so it needs the long tail.
        var entries = Enumerable.Range(0, 60).Select(i => $"\"prov{i:000}\":{{\"api\":\"https://prov{i:000}.example/v1\"}}");
        var providers = "{\"openrouter\":{\"api\":\"https://openrouter.ai/api/v1\"}," + string.Join(",", entries) + "}";
        await File.WriteAllTextAsync(cacheFile,
            $$"""{"fetched_at":"2099-01-01T00:00:00+00:00","payload":{{providers}}}""");
        var store = new SettingsStore(DataPaths.Resolve(_root, _root, _root, _root));
        await store.SaveAsync((await store.ReadAsync(default)) with { Backend = "models.dev:openrouter", Model = "model-1" }, default);
        var handler = new GatedHandler();
        var clock = new Clock();
        var catalog = new ProviderCatalogService(new HttpClient(handler), new AlwaysKey(), clock, cacheFile);
        _disposables.Add(catalog);
        return (catalog, await store.ReadAsync(default), handler, clock);
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < until, "condition never held");
            await Task.Delay(20);
        }
    }

    private readonly List<IDisposable> _disposables = [];

    public void Dispose()
    {
        foreach (var d in _disposables) d.Dispose();
        SqliteTestPools.ClearHarnessDatabase(DataPaths.Resolve(_root, _root, _root, _root).AgentHarnessDatabase);
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    private sealed class AlwaysKey : ICredentialStore
    {
        public Task<string?> GetAsync(string s, string a, CancellationToken c) => Task.FromResult<string?>("key");
        public Task SetAsync(string s, string a, string v, CancellationToken c) => throw new NotSupportedException();
        public Task DeleteAsync(string s, string a, CancellationToken c) => throw new NotSupportedException();
    }

    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 9, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan amount) => _now += amount;
    }

    private sealed class GatedHandler : HttpMessageHandler
    {
        private TaskCompletionSource<string>? _gate;
        private int _requests;
        public string Next = "model-1";
        public bool FailNext;
        public int Requests => Volatile.Read(ref _requests);

        public void Hold() => _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Release(string model) => _gate!.TrySetResult(model);

        public async Task WaitForRequestsAsync(int count)
        {
            var until = DateTime.UtcNow.AddSeconds(10);
            while (Requests < count && DateTime.UtcNow < until) await Task.Delay(10);
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken c)
        {
            Interlocked.Increment(ref _requests);
            if (FailNext)
            {
                FailNext = false;
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            }

            var model = _gate is { } gate ? await gate.Task.WaitAsync(c) : Next;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($$"""{"data":[{"id":"{{model}}"}]}"""),
            };
        }
    }
}
