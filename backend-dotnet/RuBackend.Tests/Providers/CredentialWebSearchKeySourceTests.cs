using System.Text.Json.Nodes;
using RuBackend.Business.Settings;
using RuBackend.Providers;
using Xunit;

namespace RuBackend.Tests.Providers;

public sealed class CredentialWebSearchKeySourceTests
{
    [Fact]
    public async Task No_chosen_provider_means_the_free_engines()
    {
        var source = Source(provider: null, ("web_search_brave_api_key", "brave-secret"));
        Assert.Null(await source.GetAsync(CancellationToken.None));
    }

    [Fact]
    public async Task The_chosen_provider_gets_only_its_own_key()
    {
        var source = Source("tavily", ("web_search_brave_api_key", "brave-secret"), ("web_search_tavily_api_key", "tavily-secret"));
        var key = await source.GetAsync(CancellationToken.None);
        Assert.Equal("Tavily", key!.Provider.ToString());
        Assert.Equal("tavily-secret", key.Secret);
    }

    [Fact]
    public async Task A_chosen_provider_without_a_key_is_a_named_failure_the_search_falls_back_from()
    {
        var source = Source("exa", ("web_search_brave_api_key", "brave-secret"));
        var error = await Assert.ThrowsAnyAsync<Exception>(() => source.GetAsync(CancellationToken.None));
        Assert.Equal("web_search_key_missing", error.Message);
    }

    [Fact]
    public async Task An_unreadable_vault_is_a_named_failure()
    {
        var source = new CredentialWebSearchKeySource(Settings("brave"), new BrokenVault());
        var error = await Assert.ThrowsAnyAsync<Exception>(() => source.GetAsync(CancellationToken.None));
        Assert.Equal("web_search_key_unavailable", error.Message);
    }

    private static CredentialWebSearchKeySource Source(string? provider, params (string Account, string Secret)[] keys) =>
        new(Settings(provider), new Vault(keys));

    private static ISettingsStore Settings(string? provider)
    {
        var raw = new JsonObject();
        if (provider is not null) raw[WebSearchProviderSettings.SettingField] = provider;
        return new FixedSettings(new SettingsSnapshot(raw, "openai", "", "", "", "", ""));
    }

    private sealed class FixedSettings(SettingsSnapshot snapshot) : ISettingsStore
    {
        public Task<SettingsSnapshot> ReadAsync(CancellationToken cancellationToken) => Task.FromResult(snapshot);
        public Task SaveAsync(SettingsSnapshot candidate, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class Vault((string Account, string Secret)[] keys) : ICredentialStore
    {
        public Task<string?> GetAsync(string serviceName, string accountName, CancellationToken cancellationToken) =>
            Task.FromResult(keys.Where(key => key.Account == accountName).Select(key => (string?)key.Secret).FirstOrDefault());
        public Task SetAsync(string serviceName, string accountName, string secret, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task DeleteAsync(string serviceName, string accountName, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class BrokenVault : ICredentialStore
    {
        public Task<string?> GetAsync(string serviceName, string accountName, CancellationToken cancellationToken) =>
            throw new CredentialStoreException("vault unavailable");
        public Task SetAsync(string serviceName, string accountName, string secret, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task DeleteAsync(string serviceName, string accountName, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
