using RuAgent.Broker.Tools.Web;
using RuAgent.Harness.Persistence.Privacy;
using RuBackend.Business.Settings;

namespace RuBackend.Providers;

/// <summary>
/// Reads the chosen search provider from settings and its key from Windows Credential
/// Manager on every search. The key is handed to the redactor before use, so it is masked
/// should any output ever echo it.
/// </summary>
internal sealed class CredentialWebSearchKeySource(
    ISettingsStore settings,
    ICredentialStore credentials,
    KnownSecretRedactor? secrets = null) : IWebSearchKeySource
{
    public async Task<WebSearchKey?> GetAsync(CancellationToken cancellationToken)
    {
        var current = await settings.ReadAsync(cancellationToken).ConfigureAwait(false);
        if (WebSearchProviderSettings.Read(current) is not { } id) return null;
        var provider = WebSearchProviderSettings.ToProvider(id);
        string? secret;
        try
        {
            secret = await credentials.GetAsync("Ru", WebSearchProviderSettings.Account(id), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (CredentialStoreException)
        {
            throw new WebSearchKeyException(provider, "web_search_key_unavailable");
        }

        if (string.IsNullOrWhiteSpace(secret)) throw new WebSearchKeyException(provider, "web_search_key_missing");
        secrets?.AddStoredSecrets([secret]);
        return new WebSearchKey(provider, secret);
    }
}
