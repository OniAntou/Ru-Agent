using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RuAgent.Client;
using RuApp.Services;

namespace RuApp.ViewModels;

/// <summary>
/// The OpenRouter card (ADR 0062): sign in through the browser instead of copying a key.
/// A signed-in OpenRouter is an ordinary saved key, listed under Your providers and signed
/// out from its editor, so the card shows only while no key is saved.
/// </summary>
public sealed partial class SettingsViewModel
{
    private CancellationTokenSource? _openRouterSignIn;

    [ObservableProperty]
    public partial bool IsOpenRouterCardVisible { get; private set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpenRouterSignInVisible))]
    public partial bool IsOpenRouterSigningIn { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOpenRouterMessage))]
    public partial string OpenRouterMessage { get; private set; } = string.Empty;

    public bool IsOpenRouterSignInVisible => !IsOpenRouterSigningIn;

    public bool HasOpenRouterMessage => OpenRouterMessage.Length > 0;

    public string OpenRouterIntro { get; } =
        "No API key? Sign in to OpenRouter in your browser. " + SettingsApiClient.OpenRouterFreeTierNote;

    private void RefreshOpenRouter()
    {
        IsOpenRouterCardVisible = !_modelsDevKeyIds.Contains("openrouter", StringComparer.OrdinalIgnoreCase);
        // The card returns when the key is removed; an old outcome must not return with it.
        if (!IsOpenRouterCardVisible) OpenRouterMessage = string.Empty;
    }

    [RelayCommand]
    private async Task SignInWithOpenRouterAsync()
    {
        if (_backend is null || OpenBrowser is null || IsOpenRouterSigningIn) return;
        using var cancel = new CancellationTokenSource();
        _openRouterSignIn = cancel;
        IsOpenRouterSigningIn = true;
        OpenRouterMessage = "Continue in your browser. Ru waits until you finish signing in.";
        try
        {
            var result = await _backend.SignInWithOpenRouterAsync(OpenBrowser, cancel.Token);
            OpenRouterMessage = SettingsApiClient.DescribeOpenRouterSignIn(result);
            if (result.SignedIn) await LoadAsync();
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            OpenRouterMessage = "OpenRouter sign-in was canceled.";
        }
        catch (Exception ex) when (ex is AgentApiException or HttpRequestException)
        {
            OpenRouterMessage = "OpenRouter sign-in could not start. Check that Ru's backend is running, then try again.";
        }
        finally
        {
            _openRouterSignIn = null;
            IsOpenRouterSigningIn = false;
        }
    }

    [RelayCommand]
    private void CancelOpenRouterSignIn() => _openRouterSignIn?.Cancel();
}
