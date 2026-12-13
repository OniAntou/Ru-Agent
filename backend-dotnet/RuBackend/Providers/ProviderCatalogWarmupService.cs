using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RuBackend.Business.Settings;
using RuBackend.Providers.ChatGptPlan;

namespace RuBackend.Providers;

/// <summary>
/// Loads the model lists the picker shows as the Host starts, so the first /model does not
/// wait on a cold catalog: the selected provider first, then each provider with a stored key
/// or sign-in, through the same cache the listing reads. It runs in the background and never
/// holds up startup; a provider that fails is logged by id and code and read again on demand.
/// </summary>
/// <remarks>
/// These are the provider calls the picker would make, with the same stored credentials, made
/// earlier. A Host on an isolated data root (<c>RU_DATA_ROOT</c>, as tests use) or with
/// <c>RU_CATALOG_WARMUP=0</c> does not warm up.
/// </remarks>
internal sealed class ProviderCatalogWarmupService(
    ProviderCatalogService catalog,
    ISettingsStore settings,
    ICredentialStore credentials,
    ChatGptPlanSession chatGptPlan,
    IConfiguration configuration,
    ILogger<ProviderCatalogWarmupService> logger) : IHostedService
{
    /// <summary>Within the catalog's 16 cached providers and the picker's own group limit.</summary>
    internal const int MaxProviders = 8;

    private readonly CancellationTokenSource _stopping = new();
    private Task? _warmup;

    internal static bool IsEnabled(IConfiguration configuration) =>
        string.IsNullOrWhiteSpace(configuration["RU_DATA_ROOT"])
        && configuration["RU_CATALOG_WARMUP"] is not ("0" or "false");

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (IsEnabled(configuration))
            _warmup = Task.Run(() => WarmAsync(_stopping.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    /// <remarks>A host may stop its services more than once; the source is left for the GC.</remarks>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _stopping.CancelAsync().ConfigureAwait(false);
        if (_warmup is { } warmup)
        {
            try
            {
                await warmup.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Stopping: whatever the warmup was doing no longer matters.
            }
        }
    }

    internal async Task WarmAsync(CancellationToken ct)
    {
        try
        {
            var current = await settings.ReadAsync(ct).ConfigureAwait(false);
            foreach (var alias in await ProvidersToWarmAsync(current, ct).ConfigureAwait(false))
            {
                try
                {
                    var snapshot = await catalog.GetAsync(alias, current, false, ct).ConfigureAwait(false);
                    logger.LogInformation("Catalog warmup {Provider}: {Outcome}", alias, snapshot.ErrorCode ?? snapshot.Status);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception error)
                {
                    logger.LogInformation("Catalog warmup {Provider}: {Outcome}", alias, error.GetType().Name);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            logger.LogWarning("Catalog warmup stopped: {Outcome}", error.GetType().Name);
        }
    }

    /// <summary>The selected provider, then each set-up provider, as the picker groups them.</summary>
    internal async Task<IReadOnlyList<string>> ProvidersToWarmAsync(SettingsSnapshot current, CancellationToken ct)
    {
        var aliases = new List<string>();
        void Add(string? alias)
        {
            if (alias is not null && aliases.Count < MaxProviders && !aliases.Contains(alias, StringComparer.OrdinalIgnoreCase))
                aliases.Add(alias);
        }

        Add(ProviderSelection.NormalizeModelsDevBackend(current.Backend) ?? BuiltInAlias(current.Backend));
        foreach (var alias in new[] { "openai", "anthropic" })
        {
            if (ProviderSelection.From(current, alias).Account is { } account
                && await ModelsDevKeyScan.HasCredentialAsync(credentials, account, ct).ConfigureAwait(false))
            {
                Add(alias);
            }
        }

        if ((await chatGptPlan.ReadAccountAsync(ct).ConfigureAwait(false)).SignedIn)
            Add("chatgpt");

        var providers = await catalog.GetModelsDevAsync(ct).ConfigureAwait(false);
        foreach (var id in await ModelsDevKeyScan.ListAsync(providers, credentials, ct).ConfigureAwait(false))
            Add(RuAgent.Protocol.Providers.ProviderAliases.ModelsDevPrefix + id);
        return aliases;
    }

    /// <summary>The alias the picker sends for a built-in backend; the custom endpoint is not warmed.</summary>
    private static string? BuiltInAlias(string? backend) => backend switch
    {
        "OpenAI" => "openai",
        "Anthropic" => "anthropic",
        ChatGptPlan.ChatGptPlan.Backend => ChatGptPlan.ChatGptPlan.Alias,
        _ => null,
    };
}
