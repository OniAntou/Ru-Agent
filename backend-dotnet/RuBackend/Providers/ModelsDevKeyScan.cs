using RuBackend.Business.Settings;

namespace RuBackend.Providers;

/// <summary>The models.dev providers with a stored key, for the settings route and the catalog warmup.</summary>
internal static class ModelsDevKeyScan
{
    public static async Task<IReadOnlyList<string>> ListAsync(
        IReadOnlyList<ModelsDevProvider> providers,
        ICredentialStore credentials,
        CancellationToken cancellationToken)
    {
        var withKeys = new List<string>();
        foreach (var provider in providers.Take(5000))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var id = provider.Id.Trim().ToLowerInvariant();
            if (id.Length == 0 || id.Length > 64
                || id.Any(c => !(char.IsLetterOrDigit(c) || c is '-' or '_')))
            {
                continue;
            }

            if (await HasCredentialAsync(credentials, id + "_api_key", cancellationToken).ConfigureAwait(false))
            {
                withKeys.Add(id);
            }
        }

        return withKeys;
    }

    /// <summary>Whether the vault holds a value for the account; a vault failure reads as no key.</summary>
    public static async Task<bool> HasCredentialAsync(ICredentialStore credentials, string account, CancellationToken cancellationToken)
    {
        try
        {
            return !string.IsNullOrWhiteSpace(await credentials.GetAsync("Ru", account, cancellationToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }
}
