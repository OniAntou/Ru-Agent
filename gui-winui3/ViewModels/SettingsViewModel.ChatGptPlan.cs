using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RuAgent.Client;
using RuApp.Services;

namespace RuApp.ViewModels;

/// <summary>
/// The ChatGPT plan card (ADR 0060): sign in through the browser, see which account is
/// in use, manage plan usage, and sign out. The plan's models then appear in the chat
/// composer's model picker like any other provider's.
/// </summary>
public sealed partial class SettingsViewModel
{
    internal const string ChatGptChoice = "chatgpt";

    private CancellationTokenSource? _chatGptSignIn;

    /// <summary>Opens a URL in the system browser; the view supplies it.</summary>
    internal Func<Uri, Task>? OpenBrowser { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChatGptSignedOut))]
    public partial bool IsChatGptSignedIn { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChatGptSignedOut))]
    public partial bool IsChatGptSigningIn { get; private set; }

    [ObservableProperty]
    public partial string ChatGptPlanStatus { get; private set; } = SignedOutChatGptStatus;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChatGptPlanMessage))]
    public partial string ChatGptPlanMessage { get; private set; } = string.Empty;

    public bool IsChatGptSignedOut => !IsChatGptSignedIn && !IsChatGptSigningIn;

    public bool HasChatGptPlanMessage => ChatGptPlanMessage.Length > 0;

    public string ChatGptManageUsageUrl => SettingsApiClient.ChatGptManageUsageUrl;

    private const string SignedOutChatGptStatus =
        "Use your ChatGPT Plus or Pro plan instead of an API key. Ru opens your browser to sign in.";

    private void RefreshChatGptPlan()
    {
        IsChatGptSignedIn = _lastSettings?.HasChatGptPlan == true;
        ChatGptPlanStatus = IsChatGptSignedIn
            ? _lastSettings?.ChatGptPlanEmail is { Length: > 0 } email
                ? $"Using ChatGPT plan · {email}"
                : "Using ChatGPT plan"
            : SignedOutChatGptStatus;
    }

    [RelayCommand]
    private async Task SignInWithChatGptAsync()
    {
        if (_backend is null || OpenBrowser is null || IsChatGptSigningIn) return;
        using var cancel = new CancellationTokenSource();
        _chatGptSignIn = cancel;
        IsChatGptSigningIn = true;
        ChatGptPlanMessage = "Continue in your browser. Ru waits until you finish signing in.";
        try
        {
            var result = await _backend.SignInWithChatGptAsync(OpenBrowser, cancel.Token);
            ChatGptPlanMessage = SettingsApiClient.DescribeChatGptSignIn(result);
            if (result.SignedIn) await LoadAsync();
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            ChatGptPlanMessage = "ChatGPT sign-in was canceled.";
        }
        catch (Exception ex) when (ex is AgentApiException or HttpRequestException)
        {
            ChatGptPlanMessage = "ChatGPT sign-in could not start. Check that Ru's backend is running, then try again.";
        }
        finally
        {
            _chatGptSignIn = null;
            IsChatGptSigningIn = false;
        }
    }

    [RelayCommand]
    private void CancelChatGptSignIn() => _chatGptSignIn?.Cancel();

    [RelayCommand]
    private async Task SignOutOfChatGptAsync()
    {
        if (_backend is null || !IsChatGptSignedIn) return;
        bool removed = await _backend.RemoveProviderAsync(ChatGptChoice);
        ChatGptPlanMessage = removed
            ? "Signed out of ChatGPT. If Ru still appears in ChatGPT settings, you can disconnect it there."
            : "Could not sign out; the backend did not answer.";
        if (removed) await LoadAsync();
    }
}
