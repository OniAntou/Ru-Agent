namespace RuAgent.Client;

/// <summary>
/// The OpenRouter browser sign-in (ADR 0062), shared by the desktop app and the terminal.
/// It ends with an OpenRouter key stored by the Host, so no key is copied by hand.
/// </summary>
public sealed partial class SettingsApiClient
{
    /// <summary>The provider choice the sign-in saves a key for.</summary>
    public const string OpenRouterChoice = "models.dev:openrouter";

    /// <summary>What the free tier allows, said once so both surfaces agree.</summary>
    public const string OpenRouterFreeTierNote =
        "Models ending in :free cost nothing, with a daily request limit set by OpenRouter.";

    public Task<BrowserSignInResult> SignInWithOpenRouterAsync(
        Func<Uri, Task> openBrowser, CancellationToken cancellationToken = default) =>
        SignInAsync(OpenRouterChoice, "openrouter.ai", openBrowser, cancellationToken);

    /// <summary>What the sign-in's outcome means, in words for the user.</summary>
    public static string DescribeOpenRouterSignIn(BrowserSignInResult result) => result.State switch
    {
        "signed_in" => "Signed in to OpenRouter. " + OpenRouterFreeTierNote,
        "canceled" => "OpenRouter sign-in was canceled or timed out.",
        _ => result.Code switch
        {
            "openrouter_sign_in_denied" => "OpenRouter sign-in was declined in the browser.",
            "openrouter_sign_in_rejected" => "OpenRouter refused the sign-in. Try again.",
            "openrouter_key_not_saved" => "Signed in, but the key could not be saved. Try again.",
            _ => "OpenRouter's sign-in service could not be reached. Try again in a moment.",
        },
    };
}
