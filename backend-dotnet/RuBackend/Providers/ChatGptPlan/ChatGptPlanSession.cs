using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using RuBackend.Business.Settings;

namespace RuBackend.Providers.ChatGptPlan;

/// <summary>A started browser sign-in: the client opens <see cref="AuthorizeUri"/> in the system browser.</summary>
public sealed record ChatGptSignInStart(string FlowId, Uri AuthorizeUri);

/// <summary>
/// Where one sign-in stands. <see cref="State"/> is <c>pending</c>, <c>signed_in</c>,
/// <c>failed</c> or <c>canceled</c>; a failure names a bounded <see cref="Code"/> and, when
/// OpenAI gave one, a bounded secret-free <see cref="Detail"/> such as its OAuth error.
/// </summary>
public sealed record ChatGptSignInStatus(string State, string? Code = null, string? Email = null, string? Detail = null);

/// <summary>What the settings surfaces show: whether a plan is signed in, and as whom.</summary>
public sealed record ChatGptPlanAccount(bool SignedIn, string? Email);

/// <summary>
/// Owns the ChatGPT plan sign-in for this Host (ADR 0060): the browser flow, the stored
/// registration, and the short-lived access token every request uses.
/// </summary>
/// <remarks>
/// The refresh token rotates on every refresh, so refreshes are serialized here for the
/// whole Host: runs, subagents, the advisor and the catalog all read the token through
/// <see cref="GetAccessTokenAsync"/>, and a second refresh with an already-rotated token
/// would revoke the sign-in. A failed refresh ends with a bounded code and never falls
/// back to another credential.
/// </remarks>
public sealed class ChatGptPlanSession : IDisposable
{
    private const string ServiceName = "Ru";
    private static readonly TimeSpan RefreshLead = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan SignInTimeout = TimeSpan.FromMinutes(10);

    private readonly ICredentialStore _credentials;
    private readonly HttpClient _http;
    private readonly TimeProvider _clock;
    private readonly RuAgent.Harness.Persistence.Privacy.KnownSecretRedactor? _secrets;
    private readonly ILogger? _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _flowSync = new();
    private readonly Dictionary<string, ChatGptSignInStatus> _flows = new(StringComparer.Ordinal);
    private CachedToken? _token;
    private ActiveFlow? _activeFlow;

    public ChatGptPlanSession(
        ICredentialStore credentials,
        HttpClient http,
        TimeProvider clock,
        RuAgent.Harness.Persistence.Privacy.KnownSecretRedactor? secrets = null,
        ILogger<ChatGptPlanSession>? logger = null)
    {
        _logger = logger;
        _credentials = credentials ?? throw new ArgumentNullException(nameof(credentials));
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _secrets = secrets;
    }

    /// <summary>
    /// Opens the loopback listener and returns the URL the client opens. A sign-in that
    /// was still waiting is canceled: only one browser flow is live at a time.
    /// </summary>
    public async Task<ChatGptSignInStart> StartSignInAsync(CancellationToken ct)
    {
        var registration = await EnsureHostIdAsync(ct).ConfigureAwait(false);
        var callback = LoopbackCallback.Start("127.0.0.1", ChatGptPlan.CallbackPath, ChatGptPlan.PreferredCallbackPort);
        try
        {
            var (verifier, challenge) = ChatGptOAuth.CreatePkce();
            var state = ChatGptOAuth.RandomToken();
            var nonce = ChatGptOAuth.RandomToken();
            var authorize = ChatGptOAuth.BuildAuthorizeUri(
                registration.ClientId, registration.HostId, callback.RedirectUri, state, nonce, challenge);
            var flowId = Guid.NewGuid().ToString("N");
            var cancel = new CancellationTokenSource(SignInTimeout);
            lock (_flowSync)
            {
                _activeFlow?.Cancel.Cancel();
                _activeFlow = new ActiveFlow(flowId, cancel);
                if (_flows.Count >= 16) _flows.Remove(_flows.Keys.First());
                _flows[flowId] = new ChatGptSignInStatus("pending");
            }

            _ = CompleteSignInAsync(flowId, callback, registration, verifier, state, nonce, cancel);
            return new ChatGptSignInStart(flowId, authorize);
        }
        catch
        {
            callback.Dispose();
            throw;
        }
    }

    public ChatGptSignInStatus? GetSignInStatus(string flowId)
    {
        lock (_flowSync) return _flows.TryGetValue(flowId, out var status) ? status : null;
    }

    public bool CancelSignIn(string flowId)
    {
        lock (_flowSync)
        {
            if (_activeFlow?.Id != flowId) return false;
            _activeFlow.Cancel.Cancel();
            return true;
        }
    }

    public async Task<ChatGptPlanAccount> ReadAccountAsync(CancellationToken ct)
    {
        var registration = await ReadRegistrationAsync(ct).ConfigureAwait(false);
        var refresh = await _credentials.GetAsync(ServiceName, ChatGptPlan.RefreshAccount, ct).ConfigureAwait(false);
        var signedIn = registration?.SignInId is not null && !string.IsNullOrEmpty(refresh);
        return new ChatGptPlanAccount(signedIn, signedIn ? registration!.Email : null);
    }

    /// <summary>
    /// What identifies the current sign-in for catalog caching and run pins: stable across
    /// token refreshes, new on every sign-in, empty when signed out.
    /// </summary>
    public async Task<string> ReadRevisionAsync(CancellationToken ct)
    {
        var account = await ReadAccountAsync(ct).ConfigureAwait(false);
        if (!account.SignedIn) return string.Empty;
        var registration = await ReadRegistrationAsync(ct).ConfigureAwait(false);
        return "chatgpt:" + registration!.SignInId;
    }

    /// <summary>
    /// A current access token, refreshed when it is within five minutes of expiry.
    /// Throws <see cref="ProviderCatalogException"/> with a bounded code when signed out
    /// or when the refresh fails.
    /// </summary>
    public async Task<string> GetAccessTokenAsync(CancellationToken ct)
    {
        var cached = Volatile.Read(ref _token);
        if (cached is not null && cached.ExpiresAt - _clock.GetUtcNow() > RefreshLead) return cached.AccessToken;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            cached = _token;
            var now = _clock.GetUtcNow();
            if (cached is not null && cached.ExpiresAt - now > RefreshLead) return cached.AccessToken;
            var registration = await ReadRegistrationAsync(ct).ConfigureAwait(false);
            var refresh = await _credentials.GetAsync(ServiceName, ChatGptPlan.RefreshAccount, ct).ConfigureAwait(false);
            if (registration?.ClientId is not { } clientId || registration.SignInId is null || string.IsNullOrEmpty(refresh))
                throw new ProviderCatalogException(ChatGptPlan.SignInRequiredCode);
            ChatGptTokenSet tokens;
            try
            {
                tokens = await ChatGptOAuth.RefreshAsync(_http, clientId, refresh, ct).ConfigureAwait(false);
            }
            catch (ChatGptTokenException error)
            {
                if (error.Code == ChatGptPlan.SignInRequiredCode)
                    await ForgetSignInAsync(registration, CancellationToken.None).ConfigureAwait(false);
                // A refused client id cannot be refreshed or reused: the next sign-in registers anew.
                if (error.Code == ChatGptPlan.ClientInvalidCode)
                    await ForgetSignInAsync(registration with { ClientId = null }, CancellationToken.None).ConfigureAwait(false);
                // A token that has not expired yet still works while the endpoint is down.
                if (error.Code == ChatGptPlan.TokenUnavailableCode && cached is not null && cached.ExpiresAt > now)
                    return cached.AccessToken;
                throw new ProviderCatalogException(error.Code);
            }

            if (tokens.RefreshToken is { } rotated && rotated != refresh)
            {
                RequireFits(rotated);
                await _credentials.SetAsync(ServiceName, ChatGptPlan.RefreshAccount, rotated, CancellationToken.None)
                    .ConfigureAwait(false);
            }

            _secrets?.AddStoredSecrets([tokens.AccessToken, tokens.RefreshToken]);
            Volatile.Write(ref _token, new CachedToken(tokens.AccessToken, now + tokens.ExpiresIn));
            return tokens.AccessToken;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Signs out: stops using the tokens, tries to revoke the refresh token, then forgets it.
    /// The host id and issued client id stay for the next sign-in. Returns whether the
    /// provider confirmed the revocation.
    /// </summary>
    public async Task<bool> SignOutAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            Volatile.Write(ref _token, null);
            var registration = await ReadRegistrationAsync(ct).ConfigureAwait(false);
            var refresh = await _credentials.GetAsync(ServiceName, ChatGptPlan.RefreshAccount, ct).ConfigureAwait(false);
            var revoked = false;
            if (registration?.ClientId is { } clientId && !string.IsNullOrEmpty(refresh))
            {
                try
                {
                    revoked = await ChatGptOAuth.RevokeAsync(_http, clientId, refresh, ct).ConfigureAwait(false);
                }
                catch (Exception error) when (error is HttpRequestException or IOException or JsonException
                    || (error is OperationCanceledException && !ct.IsCancellationRequested))
                {
                    revoked = false;
                }
            }

            await ForgetSignInAsync(registration, CancellationToken.None).ConfigureAwait(false);
            return revoked;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        lock (_flowSync) _activeFlow?.Cancel.Cancel();
        _gate.Dispose();
    }

    private async Task CompleteSignInAsync(
        string flowId,
        LoopbackCallback callback,
        Registration registration,
        string verifier,
        string state,
        string nonce,
        CancellationTokenSource cancel)
    {
        ChatGptSignInStatus outcome;
        try
        {
            using (callback)
            {
                outcome = await callback.WaitAsync(
                    received => received.Query.TryGetValue("state", out var returned)
                        && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(returned), Encoding.UTF8.GetBytes(state)),
                    async answer =>
                    {
                        var status = await DecideAsync(answer, registration, verifier, nonce, callback.RedirectUri, cancel.Token)
                            .ConfigureAwait(false);
                        return (status, status.State == "signed_in", PageFor(status));
                    },
                    cancel.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            outcome = new("canceled");
        }
        catch (Exception error)
        {
            // Whatever ends the flow, its status settles so polling clients stop.
            outcome = Failed("chatgpt_sign_in_failed", "exception_" + error.GetType().Name.ToLowerInvariant());
        }

        lock (_flowSync)
        {
            if (_flows.ContainsKey(flowId)) _flows[flowId] = outcome;
            if (_activeFlow?.Id == flowId) _activeFlow = null;
        }

        cancel.Dispose();
    }

    /// <summary>Turns the browser's answer into the sign-in's outcome; only cancellation escapes.</summary>
    private async Task<ChatGptSignInStatus> DecideAsync(
        LoopbackRedirect answer, Registration registration, string verifier, string nonce, Uri redirectUri,
        CancellationToken ct)
    {
        try
        {
            if (answer.Query.TryGetValue("error", out var error))
                return Failed(error == "access_denied" ? "chatgpt_sign_in_denied" : "chatgpt_sign_in_failed",
                    ChatGptOAuth.SafeDetail(error));
            if (!answer.Query.TryGetValue("code", out var code) || code.Length is 0 or > 4096)
                return Failed("chatgpt_sign_in_failed", "no_code");

            // A first registration returns the issued client id with the code; a
            // reauthorization keeps the one already issued.
            var clientId = registration.ClientId
                ?? (answer.Query.TryGetValue("client_id", out var issued) && IsIssuedClientId(issued) ? issued : null);
            if (clientId is null) return Failed("chatgpt_registration_incomplete");
            // Keep the issued id even if the rest fails, so a retry reauthorizes it instead
            // of registering Ru a second time.
            if (registration.ClientId is null)
                await RememberClientAsync(clientId, ct).ConfigureAwait(false);

            if (answer.Query.TryGetValue("scope", out var granted) && !ChatGptOAuth.GrantsPlanUsage(granted))
                return Failed(ChatGptPlan.PlanNotGrantedCode);
            return await FinishAsync(registration with { ClientId = clientId }, code, verifier, nonce, redirectUri, ct)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (ProviderCatalogException error)
        {
            return Failed(error.Code);
        }
        catch (Exception error)
        {
            return Failed("chatgpt_sign_in_failed", "exception_" + error.GetType().Name.ToLowerInvariant());
        }
    }

    private async Task<ChatGptSignInStatus> FinishAsync(
        Registration registration, string code, string verifier, string nonce, Uri redirectUri, CancellationToken ct)
    {
        var clientId = registration.ClientId!;
        ChatGptTokenSet tokens;
        try
        {
            tokens = await ChatGptOAuth.ExchangeCodeAsync(_http, clientId, code, verifier, redirectUri, ct)
                .ConfigureAwait(false);
        }
        catch (ChatGptTokenException error)
        {
            if (error.Code == ChatGptPlan.ClientInvalidCode)
                await ForgetClientAsync(ct).ConfigureAwait(false);
            // A refused code is not a lost sign-in: nothing was signed in yet.
            return Failed(error.Code == ChatGptPlan.SignInRequiredCode ? ChatGptPlan.SignInRejectedCode : error.Code,
                error.Detail);
        }

        if (tokens.RefreshToken is null || tokens.IdToken is null)
            return Failed(ChatGptPlan.TokensIncompleteCode, tokens.RefreshToken is null ? "no_refresh_token" : "no_id_token");
        if (tokens.Scope is { } scope && !ChatGptOAuth.GrantsPlanUsage(scope))
            return Failed(ChatGptPlan.PlanNotGrantedCode);
        string? email;
        try
        {
            (_, email) = ChatGptOAuth.ValidateIdToken(tokens.IdToken, clientId, nonce, _clock.GetUtcNow());
        }
        catch (ChatGptTokenException)
        {
            return Failed("chatgpt_sign_in_failed", "id_token_invalid");
        }

        RequireFits(tokens.RefreshToken);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var signedIn = registration with { SignInId = Guid.NewGuid().ToString("N"), Email = email };
            await _credentials.SetAsync(ServiceName, ChatGptPlan.RefreshAccount, tokens.RefreshToken, CancellationToken.None)
                .ConfigureAwait(false);
            await WriteRegistrationAsync(signedIn, CancellationToken.None).ConfigureAwait(false);
            _secrets?.AddStoredSecrets([tokens.AccessToken, tokens.RefreshToken]);
            Volatile.Write(ref _token, new CachedToken(tokens.AccessToken, _clock.GetUtcNow() + tokens.ExpiresIn));
        }
        finally
        {
            _gate.Release();
        }

        return new("signed_in", Email: email);
    }

    private ChatGptSignInStatus Failed(string code, string? detail = null)
    {
        detail = ChatGptOAuth.SafeDetail(detail);
        _logger?.LogWarning("ChatGPT sign-in failed: {Code} ({Detail})", code, detail ?? "none");
        return new("failed", code, Detail: detail);
    }

    private static string PageFor(ChatGptSignInStatus status) => status switch
    {
        { State: "signed_in" } => "Signed in to Ru with ChatGPT. You can close this tab.",
        { Code: "chatgpt_sign_in_denied" } => "Sign-in was declined. You can close this tab.",
        { Code: ChatGptPlan.SignInRejectedCode, Detail: "invalid_grant" } =>
            "OpenAI refused the sign-in (invalid_grant). If this account is on the Free plan, OpenAI does not let apps "
            + "use it; sign in with a Plus or Pro account, or use an API key in Ru.",
        { Code: ChatGptPlan.PlanNotGrantedCode } =>
            "You signed in, but OpenAI did not let Ru use this account's ChatGPT plan (a Free plan, for example). "
            + "You can close this tab.",
        _ => $"Ru could not finish signing in ({status.Code}{(status.Detail is null ? "" : ": " + status.Detail)}). "
            + "Return to Ru for details.",
    };

    private async Task ForgetSignInAsync(Registration? registration, CancellationToken ct)
    {
        Volatile.Write(ref _token, null);
        await _credentials.DeleteAsync(ServiceName, ChatGptPlan.RefreshAccount, ct).ConfigureAwait(false);
        if (registration is not null)
            await WriteRegistrationAsync(registration with { SignInId = null, Email = null }, ct).ConfigureAwait(false);
    }

    private async Task RememberClientAsync(string clientId, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (await ReadRegistrationAsync(ct).ConfigureAwait(false) is { ClientId: null } current)
                await WriteRegistrationAsync(current with { ClientId = clientId }, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task ForgetClientAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (await ReadRegistrationAsync(ct).ConfigureAwait(false) is { } current)
                await WriteRegistrationAsync(current with { ClientId = null }, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<Registration> EnsureHostIdAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (await ReadRegistrationAsync(ct).ConfigureAwait(false) is { } existing) return existing;
            // An opaque per-host id, persisted before the first sign-in and reused after.
            var created = new Registration("urn:uuid:" + Guid.NewGuid().ToString("D"), null, null, null);
            await WriteRegistrationAsync(created, ct).ConfigureAwait(false);
            return created;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<Registration?> ReadRegistrationAsync(CancellationToken ct)
    {
        var stored = await _credentials.GetAsync(ServiceName, ChatGptPlan.RegistrationAccount, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(stored)) return null;
        try
        {
            if (JsonNode.Parse(stored) is not JsonObject value
                || Text(value["host_id"]) is not { Length: > 0 } hostId) return null;
            var clientId = Text(value["client_id"]);
            return new Registration(hostId, IsIssuedClientId(clientId) ? clientId : null,
                Text(value["sign_in_id"]), Text(value["email"]));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private Task WriteRegistrationAsync(Registration registration, CancellationToken ct)
    {
        var value = new JsonObject
        {
            ["host_id"] = registration.HostId,
            ["client_id"] = registration.ClientId,
            ["sign_in_id"] = registration.SignInId,
            ["email"] = registration.Email,
        }.ToJsonString();
        return _credentials.SetAsync(ServiceName, ChatGptPlan.RegistrationAccount, value, ct);
    }

    private static bool IsIssuedClientId(string? value) =>
        value is { Length: > 0 and <= 256 } && value != ChatGptPlan.DynamicClientId
        && value.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-' or '.');

    private static void RequireFits(string refreshToken)
    {
        if (refreshToken.Length > WindowsCredentialStore.MaximumSecretCharacters)
            throw new ProviderCatalogException(ChatGptPlan.SessionTooLargeCode);
    }

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private sealed record Registration(string HostId, string? ClientId, string? SignInId, string? Email);

    private sealed record CachedToken(string AccessToken, DateTimeOffset ExpiresAt);

    private sealed record ActiveFlow(string Id, CancellationTokenSource Cancel);
}
