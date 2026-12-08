using RuApp.Models;
using RuApp.Services;

namespace RuApp.ViewModels;

/// <summary>
/// The Host calls the settings editor makes. A seam rather than <see cref="ApiService"/>
/// itself so the editor's decisions can be exercised without a running Host.
/// </summary>
internal interface ISettingsBackend
{
    Task<AppSettingsDto?> GetSettingsAsync();

    Task<IReadOnlyList<ModelsDevEntryDto>> GetModelsDevAsync();

    Task<IReadOnlyList<string>> GetModelsDevKeysAsync();

    Task<bool> SaveProviderSettingsAsync(ProviderSettingsUpdateDto settings);

    Task<ProviderKeyProbeResult> ValidateAndSaveModelsDevKeyAsync(string providerId, string key, CancellationToken cancellationToken);

    /// <summary>The legacy Custom OpenAI key, checked against the saved URL before it is stored.</summary>
    Task<ProviderKeyProbeResult> ValidateAndSaveCustomKeyAsync(string key, CancellationToken cancellationToken);

    Task<bool> RemoveProviderAsync(string backendChoice);

    /// <summary>The ChatGPT plan's browser sign-in (ADR 0060); <paramref name="openBrowser"/> shows OpenAI's page.</summary>
    Task<RuAgent.Client.BrowserSignInResult> SignInWithChatGptAsync(Func<Uri, Task> openBrowser, CancellationToken cancellationToken);

    /// <summary>OpenRouter's browser sign-in (ADR 0062).</summary>
    Task<RuAgent.Client.BrowserSignInResult> SignInWithOpenRouterAsync(Func<Uri, Task> openBrowser, CancellationToken cancellationToken);

    /// <summary>Ollama and LM Studio found on this PC (ADR 0063).</summary>
    Task<IReadOnlyList<LocalModelServerDto>> GetLocalModelServersAsync();

    /// <summary>Replaces the named custom provider list (ADR 0034); no key is sent.</summary>
    Task<CustomProviderSaveResult> SaveCustomProvidersAsync(IReadOnlyList<CustomProviderDto> providers);
}

/// <summary>The provider catalog state the settings editor reads and refreshes.</summary>
internal interface IProviderCatalogSession
{
    event EventHandler<ProviderCatalogState>? StateChanged;

    ProviderCatalogState State { get; }

    void SetBackend(string backend);

    Task<bool> RefreshAsync(bool force = false, bool bypassManualThrottle = false);
}

internal sealed class ApiSettingsBackend(ApiService api) : ISettingsBackend
{
    public Task<AppSettingsDto?> GetSettingsAsync() => api.GetSettingsAsync();

    public Task<IReadOnlyList<ModelsDevEntryDto>> GetModelsDevAsync() => api.GetModelsDevAsync();

    public Task<IReadOnlyList<string>> GetModelsDevKeysAsync() => api.GetModelsDevKeysAsync();

    public Task<bool> SaveProviderSettingsAsync(ProviderSettingsUpdateDto settings) =>
        api.SaveProviderSettingsAsync(settings);

    public Task<ProviderKeyProbeResult> ValidateAndSaveModelsDevKeyAsync(
        string providerId, string key, CancellationToken cancellationToken) =>
        api.ValidateAndSaveModelsDevKeyAsync(providerId, key, cancellationToken);

    public Task<ProviderKeyProbeResult> ValidateAndSaveCustomKeyAsync(string key, CancellationToken cancellationToken) =>
        api.ValidateAndSaveCustomKeyAsync(key, cancellationToken);

    public Task<bool> RemoveProviderAsync(string backendChoice) => api.RemoveProviderAsync(backendChoice);

    public Task<RuAgent.Client.BrowserSignInResult> SignInWithChatGptAsync(Func<Uri, Task> openBrowser, CancellationToken cancellationToken) =>
        api.SignInWithChatGptAsync(openBrowser, cancellationToken);

    public Task<RuAgent.Client.BrowserSignInResult> SignInWithOpenRouterAsync(Func<Uri, Task> openBrowser, CancellationToken cancellationToken) =>
        api.SignInWithOpenRouterAsync(openBrowser, cancellationToken);

    public Task<IReadOnlyList<LocalModelServerDto>> GetLocalModelServersAsync() => api.GetLocalModelServersAsync();

    public Task<CustomProviderSaveResult> SaveCustomProvidersAsync(IReadOnlyList<CustomProviderDto> providers) =>
        api.SaveCustomProvidersAsync(providers, null, null);
}

internal sealed class ProviderCatalogSession(ProviderCatalogController controller) : IProviderCatalogSession
{
    public event EventHandler<ProviderCatalogState>? StateChanged
    {
        add => controller.StateChanged += value;
        remove => controller.StateChanged -= value;
    }

    public ProviderCatalogState State => controller.State;

    public void SetBackend(string backend) => controller.SetBackend(backend);

    public Task<bool> RefreshAsync(bool force = false, bool bypassManualThrottle = false) =>
        controller.RefreshAsync(force, bypassManualThrottle);
}

/// <summary>What the custom provider editor needs from the Host (ADR 0034).</summary>
internal interface ICustomProviderBackend
{
    Task<AppSettingsDto?> GetSettingsAsync();

    Task<CustomProviderSaveResult> SaveAsync(IReadOnlyList<CustomProviderDto> providers, string? keyProviderId, string? apiKey);

    Task<ProviderCatalogSnapshot?> DiscoverAsync(string backend, CancellationToken cancellationToken);

    Task<bool> RemoveKeyAsync(string backend);
}

internal sealed class ApiCustomProviderBackend(ApiService api) : ICustomProviderBackend
{
    public Task<AppSettingsDto?> GetSettingsAsync() => api.GetSettingsAsync();

    public Task<CustomProviderSaveResult> SaveAsync(IReadOnlyList<CustomProviderDto> providers, string? keyProviderId, string? apiKey) =>
        api.SaveCustomProvidersAsync(providers, keyProviderId, apiKey);

    public Task<ProviderCatalogSnapshot?> DiscoverAsync(string backend, CancellationToken cancellationToken) =>
        api.DiscoverCustomModelsAsync(backend, cancellationToken);

    public Task<bool> RemoveKeyAsync(string backend) => api.RemoveProviderAsync(backend);
}
