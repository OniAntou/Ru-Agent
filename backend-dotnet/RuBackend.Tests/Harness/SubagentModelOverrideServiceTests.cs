using System.Net;
using RuAgent.Harness.Core;
using RuAgent.Harness.Persistence;
using RuAgent.Harness.Persistence.Subagents;
using RuAgent.Protocol.Subagents;
using RuBackend.Business;
using RuBackend.Business.Settings;
using RuBackend.Harness.Subagents;
using RuBackend.Providers;
using Xunit;

namespace RuBackend.Tests.Harness;

/// <summary>
/// The user's model choice for a child's next attempt resolves like a spawn-time model
/// override (ADR 0022 amendment, 2026-12-16): a stored sign-in and a catalog-listed model
/// with an effort it offers (or no levels at all), before the store is touched.
/// </summary>
public sealed class SubagentModelOverrideServiceTests
{
    [Theory]
    // A resolved choice reaches the store, which then refuses the unknown child by name.
    [InlineData(true, "listed-model", null, "subagent_not_found")]
    [InlineData(true, "unlisted-model", null, "model_unavailable")]
    // A model that publishes no reasoning levels runs at its default, as a saved effort does.
    [InlineData(true, "listed-model", "max", "subagent_not_found")]
    // A custom endpoint may run keyless, but a choice, like a spawn override, needs a stored sign-in.
    [InlineData(false, "listed-model", null, "subagent_model_unavailable_signed_in")]
    public async Task Choice_needs_a_stored_sign_in_and_a_listed_model_with_its_effort(bool signedIn, string model,
        string? effort, string code)
    {
        await using var fixture = await BackendHarnessTestFixture.CreateAsync();
        var root = await fixture.SeedRunAsync();
        var settings = new SettingsStore(DataPaths.Resolve(fixture.RootPath, fixture.RootPath, fixture.RootPath, fixture.RootPath));
        await settings.SaveAsync((await settings.ReadAsync(default)) with
        {
            Backend = "Custom OpenAI", CustomModel = "listed-model", CustomUrl = "https://fixture.invalid/v1",
        }, default);
        var credentials = new Credentials(signedIn);
        using var handler = new Handler();
        using var http = new HttpClient(handler);
        var catalog = new ProviderCatalogService(http, credentials, TimeProvider.System, Path.Combine(fixture.RootPath, "models-dev.json"));
        var pins = new SqliteAgentRunProviderSelectionStore(fixture.Options);
        await using var snapshots = new AgentProviderSnapshotFactory(settings, credentials, catalog, pins, (_, _) => Task.FromResult(false));
        var service = new SubagentModelOverrideService(new SqliteSubagentStore(fixture.Options, fixture.PayloadStore), settings, snapshots,
            credentials, new SystemTimeProvider());

        var error = await Assert.ThrowsAsync<HarnessStoreException>(() => service.SetAsync(root.Run.RunId, "agent_one",
            new SubagentModelRequest("custom", model, effort), default));

        Assert.Equal(code, error.Code);
        if (!signedIn) Assert.Equal(0, handler.ModelRequests);
    }

    private sealed class Credentials(bool signedIn) : ICredentialStore
    {
        public Task<string?> GetAsync(string serviceName, string accountName, CancellationToken ct) =>
            Task.FromResult<string?>(signedIn && accountName == "custom_api_key" ? "synthetic-fixture-key" : null);
        public Task SetAsync(string serviceName, string accountName, string secret, CancellationToken ct) => throw new NotSupportedException();
        public Task DeleteAsync(string serviceName, string accountName, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class Handler : HttpMessageHandler
    {
        public int ModelRequests;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var modelsDev = request.RequestUri!.Host == "models.dev";
            if (!modelsDev) ModelRequests++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(modelsDev ? "{}" : "{\"data\":[{\"id\":\"listed-model\"}]}"),
            });
        }
    }
}
