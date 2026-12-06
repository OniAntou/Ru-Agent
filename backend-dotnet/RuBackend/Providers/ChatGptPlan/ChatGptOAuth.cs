using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RuBackend.Providers.ChatGptPlan;

/// <summary>Tokens one exchange or refresh returned. Never logged.</summary>
internal sealed record ChatGptTokenSet(
    string AccessToken, string? RefreshToken, string? IdToken, TimeSpan ExpiresIn, string? Scope = null);

/// <summary>
/// A token endpoint refusal, named by the OAuth error it carried. <see cref="Detail"/> is
/// that error token, or <c>http_&lt;status&gt;</c> when the answer named none: a bounded,
/// secret-free word for the user and the log.
/// </summary>
internal sealed class ChatGptTokenException(string code, string? oauthError = null, string? detail = null) : Exception(code)
{
    public string Code { get; } = code;
    public string? OAuthError { get; } = oauthError;
    public string? Detail { get; } = ChatGptOAuth.SafeDetail(detail ?? oauthError);
}

/// <summary>
/// The OAuth wire of "Sign in with ChatGPT": the authorize URL, the code exchange, refresh
/// and revocation. Every request is form-encoded, carries no client secret, and its body
/// is read within a fixed bound; provider error text is never echoed.
/// </summary>
internal static class ChatGptOAuth
{
    private const int MaximumBodyBytes = 64 * 1024;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// A provider word safe to show and log: lowercase letters, digits, <c>_</c>, <c>.</c> and
    /// <c>-</c>, at most 64 characters. Anything else becomes <c>other</c>; null stays null.
    /// </summary>
    internal static string? SafeDetail(string? value) => value is null ? null
        : value.Length is > 0 and <= 64 && value.All(character =>
            character is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_' or '.' or '-')
            ? value
            : "other";

    /// <summary>Whether a space-separated scope list grants the plan's own scope.</summary>
    internal static bool GrantsPlanUsage(string scope) =>
        scope.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(ChatGptPlan.PlanScope, StringComparer.Ordinal);

    /// <summary>Refusals that mean the saved sign-in is gone and the user must sign in again.</summary>
    internal static bool IsSignInLost(string? oauthError) => oauthError is "invalid_grant" or "invalid_refresh_token"
        or "token_expired" or "refresh_token_expired" or "refresh_token_invalidated" or "refresh_token_reused";

    internal static Uri BuildAuthorizeUri(
        string? issuedClientId,
        string hostId,
        Uri redirectUri,
        string state,
        string nonce,
        string codeChallenge)
    {
        var parameters = new List<KeyValuePair<string, string>>
        {
            new("client_id", issuedClientId ?? ChatGptPlan.DynamicClientId),
        };
        // The app name is registration metadata: sent once, omitted on reauthorization.
        if (issuedClientId is null) parameters.Add(new("agent_name_hint", ChatGptPlan.AgentName));
        parameters.AddRange(
        [
            new("ext_agent_host_id", hostId),
            new("response_type", "code"),
            new("redirect_uri", redirectUri.AbsoluteUri),
            new("scope", ChatGptPlan.Scope),
            new("resource", ChatGptPlan.Resource),
            new("state", state),
            new("nonce", nonce),
            new("code_challenge_method", "S256"),
            new("code_challenge", codeChallenge),
        ]);
        var query = string.Join('&', parameters.Select(pair =>
            Uri.EscapeDataString(pair.Key) + "=" + Uri.EscapeDataString(pair.Value)));
        return new Uri(ChatGptPlan.AuthorizeUri.AbsoluteUri + "?" + query);
    }

    internal static (string Verifier, string Challenge) CreatePkce()
    {
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(64));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        return (verifier, challenge);
    }

    internal static string RandomToken() => Base64Url(RandomNumberGenerator.GetBytes(32));

    internal static Task<ChatGptTokenSet> ExchangeCodeAsync(
        HttpClient http, string clientId, string code, string verifier, Uri redirectUri, CancellationToken ct) =>
        PostTokenAsync(http,
        [
            new("grant_type", "authorization_code"),
            new("client_id", clientId),
            new("code", code),
            new("code_verifier", verifier),
            new("redirect_uri", redirectUri.AbsoluteUri),
            new("resource", ChatGptPlan.Resource),
        ], ct);

    internal static Task<ChatGptTokenSet> RefreshAsync(
        HttpClient http, string clientId, string refreshToken, CancellationToken ct) =>
        // Scope is omitted on purpose: a refresh keeps the scopes the user granted.
        PostTokenAsync(http,
        [
            new("grant_type", "refresh_token"),
            new("client_id", clientId),
            new("refresh_token", refreshToken),
            new("resource", ChatGptPlan.Resource),
        ], ct);

    /// <summary>
    /// Revokes a refresh token at the endpoint the issuer publishes. True only for the
    /// documented empty HTTP 200; any other answer leaves the user to disconnect Ru in
    /// ChatGPT settings.
    /// </summary>
    internal static async Task<bool> RevokeAsync(HttpClient http, string clientId, string refreshToken, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(RequestTimeout);
        using var discovery = await http.GetAsync(ChatGptPlan.DiscoveryUri, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
            .ConfigureAwait(false);
        if (!discovery.IsSuccessStatusCode) return false;
        var document = JsonNode.Parse(await ReadBoundedAsync(discovery, timeout.Token).ConfigureAwait(false)) as JsonObject;
        if (Text(document?["revocation_endpoint"]) is not { } endpoint
            || !Uri.TryCreate(endpoint, UriKind.Absolute, out var revocation)
            || revocation.Scheme != Uri.UriSchemeHttps
            || !string.Equals(revocation.Host, "auth.openai.com", StringComparison.OrdinalIgnoreCase))
            return false;
        using var request = new HttpRequestMessage(HttpMethod.Post, revocation)
        {
            Content = new FormUrlEncodedContent(
            [
                new("token", refreshToken),
                new("token_type_hint", "refresh_token"),
                new("client_id", clientId),
            ]),
        };
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
            .ConfigureAwait(false);
        return response.StatusCode == HttpStatusCode.OK;
    }

    /// <summary>
    /// The claims of an ID token received directly from the token endpoint over TLS.
    /// OpenID Connect Core 3.1.3.7 lets a client rely on that TLS channel instead of the
    /// signature; issuer, audience, expiry and nonce are still checked here.
    /// </summary>
    internal static (string Subject, string? Email) ValidateIdToken(
        string idToken, string clientId, string nonce, DateTimeOffset now)
    {
        var parts = idToken.Split('.');
        if (parts.Length != 3) throw new ChatGptTokenException(ChatGptPlan.TokenUnavailableCode);
        JsonObject claims;
        try
        {
            claims = JsonNode.Parse(FromBase64Url(parts[1])) as JsonObject
                ?? throw new ChatGptTokenException(ChatGptPlan.TokenUnavailableCode);
        }
        catch (Exception error) when (error is JsonException or FormatException)
        {
            throw new ChatGptTokenException(ChatGptPlan.TokenUnavailableCode);
        }

        var issuer = Text(claims["iss"])?.TrimEnd('/');
        var audience = claims["aud"] switch
        {
            JsonArray many => many.Select(Text).Any(value => value == clientId),
            var one => Text(one) == clientId,
        };
        var expires = claims["exp"] is JsonValue exp && exp.TryGetValue<long>(out var seconds)
            ? DateTimeOffset.FromUnixTimeSeconds(seconds)
            : DateTimeOffset.MinValue;
        if (issuer != ChatGptPlan.Issuer || !audience || expires <= now
            || !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(Text(claims["nonce"]) ?? string.Empty), Encoding.UTF8.GetBytes(nonce))
            || Text(claims["sub"]) is not { Length: > 0 } subject)
            throw new ChatGptTokenException(ChatGptPlan.TokenUnavailableCode);
        var email = Text(claims["email"]);
        return (subject, email is { Length: > 0 and <= 320 } ? email : null);
    }

    private static async Task<ChatGptTokenSet> PostTokenAsync(
        HttpClient http, IEnumerable<KeyValuePair<string, string>> form, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(RequestTimeout);
        using var request = new HttpRequestMessage(HttpMethod.Post, ChatGptPlan.TokenUri)
        {
            Content = new FormUrlEncodedContent(form),
        };
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);
        }
        catch (Exception error) when (error is HttpRequestException
            || (error is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new ChatGptTokenException(ChatGptPlan.TokenUnavailableCode);
        }

        using (response)
        {
            var status = "http_" + (int)response.StatusCode;
            JsonObject? body;
            try
            {
                body = JsonNode.Parse(await ReadBoundedAsync(response, timeout.Token).ConfigureAwait(false)) as JsonObject;
            }
            catch (Exception error) when (error is JsonException or HttpRequestException or IOException
                || (error is OperationCanceledException && !ct.IsCancellationRequested))
            {
                throw new ChatGptTokenException(ChatGptPlan.TokenUnavailableCode, detail: status);
            }

            if (!response.IsSuccessStatusCode)
            {
                var oauthError = Text(body?["error"]);
                throw new ChatGptTokenException(
                    IsSignInLost(oauthError) ? ChatGptPlan.SignInRequiredCode
                    : oauthError == "invalid_client" ? ChatGptPlan.ClientInvalidCode
                    // A named refusal is OpenAI's answer, not an outage.
                    : oauthError is not null ? ChatGptPlan.SignInRejectedCode
                    : ChatGptPlan.TokenUnavailableCode,
                    oauthError, oauthError ?? status);
            }

            if (Text(body?["access_token"]) is not { Length: > 0 and <= 4096 } access || access.Any(char.IsControl))
                throw new ChatGptTokenException(ChatGptPlan.TokenUnavailableCode);
            var refresh = Text(body?["refresh_token"]);
            if (refresh is not null && (refresh.Length == 0 || refresh.Any(char.IsControl)))
                throw new ChatGptTokenException(ChatGptPlan.TokenUnavailableCode);
            var expiresIn = body?["expires_in"] is JsonValue value && value.TryGetValue<int>(out var lifetime) && lifetime > 0
                ? TimeSpan.FromSeconds(Math.Min(lifetime, 24 * 3600))
                : TimeSpan.FromHours(1);
            return new ChatGptTokenSet(access, refresh, Text(body?["id_token"]), expiresIn, Text(body?["scope"]));
        }
    }

    private static async Task<string> ReadBoundedAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.Content.Headers.ContentLength > MaximumBodyBytes) throw new IOException("Response too large.");
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var memory = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            if (memory.Length + read > MaximumBodyBytes) throw new IOException("Response too large.");
            memory.Write(buffer, 0, read);
        }

        return memory.Length == 0 ? "{}" : new UTF8Encoding(false, true).GetString(memory.ToArray());
    }

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string FromBase64Url(string value)
    {
        var padded = value.Replace('-', '+').Replace('_', '/');
        padded += (padded.Length % 4) switch { 2 => "==", 3 => "=", 0 => string.Empty, _ => throw new FormatException() };
        return Encoding.UTF8.GetString(Convert.FromBase64String(padded));
    }
}
