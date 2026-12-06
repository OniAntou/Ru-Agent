namespace RuBackend.Providers.ChatGptPlan;

/// <summary>
/// Fixed facts of the ChatGPT plan provider (ADR 0060): OpenAI's "Sign in with ChatGPT"
/// token sharing for open-source and locally run apps. A signed-in user's plan pays for
/// Responses API calls made with a short-lived access token; no API key is involved.
/// </summary>
public static class ChatGptPlan
{
    /// <summary>Canonical backend value stored in settings and pinned on runs.</summary>
    public const string Backend = "ChatGPT";

    /// <summary>Alias the clients send and the run pin carries.</summary>
    public const string Alias = "chatgpt";

    /// <summary>Vault account holding the rotating refresh token; empty when signed out.</summary>
    public const string RefreshAccount = "chatgpt_plan_refresh";

    /// <summary>
    /// Vault account holding the non-secret registration: host id, issued client id, and
    /// the current sign-in's id and email. Host id and client id survive sign-out, as the
    /// provider asks: reauthorization reuses them instead of registering a new client.
    /// </summary>
    public const string RegistrationAccount = "chatgpt_plan_client";

    public const string Issuer = "https://auth.openai.com";
    public static readonly Uri AuthorizeUri = new("https://auth.openai.com/api/accounts/authorize");
    public static readonly Uri TokenUri = new("https://auth.openai.com/api/accounts/oauth/token");
    public static readonly Uri DiscoveryUri = new("https://auth.openai.com/.well-known/openid-configuration");
    public const string Resource = "https://api.openai.com/v1";
    public const string Scope = "openid profile email offline_access resource.invoke " + PlanScope;

    /// <summary>The scope that lets an app spend the user's plan; without it the sign-in cannot run models.</summary>
    public const string PlanScope = "chatgpt.tokens.use.direct";

    /// <summary>The client id every first registration starts from; never stored as the issued id.</summary>
    public const string DynamicClientId = "dynamic_agent_client";

    /// <summary>The app name OpenAI shows the user on first registration.</summary>
    public const string AgentName = "Ru";

    public const string CallbackPath = "/auth/callback";
    public const int PreferredCallbackPort = 1455;

    /// <summary>Where the user manages plan usage and per-app limits.</summary>
    public const string ManageUsageUrl = "https://chatgpt.com/settings/usage";

    /// <summary>Signed out, or the provider no longer accepts the saved sign-in.</summary>
    public const string SignInRequiredCode = "chatgpt_sign_in_required";

    /// <summary>The token endpoint could not be reached or answered unexpectedly; retry later.</summary>
    public const string TokenUnavailableCode = "chatgpt_token_unavailable";

    /// <summary>The issued client id was refused; signing in again registers anew.</summary>
    public const string ClientInvalidCode = "chatgpt_client_invalid";

    /// <summary>The refresh token does not fit in Windows Credential Manager.</summary>
    public const string SessionTooLargeCode = "chatgpt_session_too_large";

    /// <summary>OpenAI refused the authorization code or refresh with a named OAuth error.</summary>
    public const string SignInRejectedCode = "chatgpt_sign_in_rejected";

    /// <summary>The code exchange succeeded but left out the refresh token or the ID token.</summary>
    public const string TokensIncompleteCode = "chatgpt_tokens_incomplete";

    /// <summary>
    /// The user signed in but OpenAI did not grant <see cref="PlanScope"/>: this account's
    /// plan cannot be used by apps (for example a Free plan).
    /// </summary>
    public const string PlanNotGrantedCode = "chatgpt_plan_not_granted";

    public static bool IsBackend(string? backend) =>
        string.Equals(backend, Backend, StringComparison.Ordinal);
}
