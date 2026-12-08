using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using RuBackend.Business.Settings;
using RuBackend.Providers.ChatGptPlan;

namespace RuBackend.Providers;

/// <summary>A started browser sign-in: the client opens <see cref="AuthorizeUri"/> in the system browser.</summary>
public sealed record OpenRouterSignInStart(string FlowId, Uri AuthorizeUri);

/// <summary><c>pending</c>, <c>signed_in</c>, <c>failed</c> or <c>canceled</c>, with a bounded failure code.</summary>
public sealed record OpenRouterSignInStatus(string State, string? Code = null);

/// <summary>
/// The OpenRouter browser sign-in (ADR 0062): OAuth PKCE that ends in an API key owned by
/// the user. The key is saved exactly like a pasted OpenRouter key, so runs, key status
/// and sign-out have no second path.
/// </summary>
public sealed class OpenRouterSignIn : IDisposable
{
    public const string Backend = "models.dev:" + ProviderOverrides.OpenRouterId;
    public const string DeniedCode = "openrouter_sign_in_denied";
    public const string RejectedCode = "openrouter_sign_in_rejected";
    public const string UnavailableCode = "openrouter_sign_in_unavailable";
    public const string NotSavedCode = "openrouter_key_not_saved";

    internal static readonly Uri AuthorizePage = new("https://openrouter.ai/auth");
    internal static readonly Uri KeyExchange = new("https://openrouter.ai/api/v1/auth/keys");

    private const int MaximumResponseBytes = 16 * 1024;
    private static readonly TimeSpan SignInTimeout = TimeSpan.FromMinutes(10);

    private readonly ISettingsTransitionService _settings;
    private readonly HttpClient _http;
    private readonly ILogger? _logger;
    private readonly object _sync = new();
    private readonly Dictionary<string, OpenRouterSignInStatus> _flows = new(StringComparer.Ordinal);
    private (string Id, CancellationTokenSource Cancel)? _active;

    public OpenRouterSignIn(
        ISettingsTransitionService settings, HttpClient http, ILogger<OpenRouterSignIn>? logger = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _logger = logger;
    }

    /// <summary>
    /// Opens the loopback listener and returns the page the client opens. A sign-in that was
    /// still waiting is canceled: only one browser flow is live at a time.
    /// </summary>
    public OpenRouterSignInStart Start()
    {
        // The unguessable part is in the path, so both an approval and a refusal can only
        // arrive from the page this flow opened.
        var callback = LoopbackCallback.Start("localhost", "/openrouter/" + ChatGptOAuth.RandomToken());
        var (verifier, challenge) = ChatGptOAuth.CreatePkce();
        var authorize = new Uri(AuthorizePage.AbsoluteUri
            + "?callback_url=" + Uri.EscapeDataString(callback.RedirectUri.AbsoluteUri)
            + "&code_challenge=" + Uri.EscapeDataString(challenge)
            + "&code_challenge_method=S256");
        var flowId = Guid.NewGuid().ToString("N");
        var cancel = new CancellationTokenSource(SignInTimeout);
        lock (_sync)
        {
            _active?.Cancel.Cancel();
            _active = (flowId, cancel);
            if (_flows.Count >= 16) _flows.Remove(_flows.Keys.First());
            _flows[flowId] = new("pending");
        }

        _ = CompleteAsync(flowId, callback, verifier, cancel);
        return new(flowId, authorize);
    }

    public OpenRouterSignInStatus? GetStatus(string flowId)
    {
        lock (_sync) return _flows.TryGetValue(flowId, out var status) ? status : null;
    }

    public bool Cancel(string flowId)
    {
        lock (_sync)
        {
            if (_active is not { } active || active.Id != flowId) return false;
            active.Cancel.Cancel();
            return true;
        }
    }

    public void Dispose()
    {
        lock (_sync) _active?.Cancel.Cancel();
    }

    private async Task CompleteAsync(
        string flowId, LoopbackCallback callback, string verifier, CancellationTokenSource cancel)
    {
        OpenRouterSignInStatus outcome;
        try
        {
            using (callback)
            {
                outcome = await callback.WaitAsync(
                    _ => true,
                    async answer =>
                    {
                        var status = await DecideAsync(answer, verifier, cancel.Token).ConfigureAwait(false);
                        return (status, status.State == "signed_in", status.State == "signed_in"
                            ? "Signed in to Ru with OpenRouter. You can close this tab."
                            : $"Ru could not finish signing in ({status.Code}). Return to Ru and try again.");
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
            outcome = Failed(UnavailableCode, error);
        }

        lock (_sync)
        {
            if (_flows.ContainsKey(flowId)) _flows[flowId] = outcome;
            if (_active?.Id == flowId) _active = null;
        }

        cancel.Dispose();
    }

    private async Task<OpenRouterSignInStatus> DecideAsync(
        LoopbackRedirect answer, string verifier, CancellationToken ct)
    {
        if (!answer.Query.TryGetValue("code", out var code) || code.Length is 0 or > 4096)
            return Failed(DeniedCode);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, KeyExchange)
            {
                Content = new StringContent(new JsonObject
                {
                    ["code"] = code,
                    ["code_verifier"] = verifier,
                    ["code_challenge_method"] = "S256",
                }.ToJsonString(), System.Text.Encoding.UTF8, "application/json"),
            };
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return Failed((int)response.StatusCode is >= 400 and < 500 ? RejectedCode : UnavailableCode);
            if (await ReadKeyAsync(response.Content, ct).ConfigureAwait(false) is not { } key)
                return Failed(UnavailableCode);
            var saved = await _settings.ApplyAsync(new JsonObject
            {
                // The settings payload takes the prefixed backend, never the bare id.
                ["models_dev_provider_id"] = Backend,
                ["models_dev_api_key"] = key,
            }, ct).ConfigureAwait(false);
            return saved.Success ? new("signed_in") : Failed(NotSavedCode);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error) when (error is HttpRequestException or IOException or JsonException
            or OperationCanceledException)
        {
            return Failed(UnavailableCode, error);
        }
    }

    private static async Task<string?> ReadKeyAsync(HttpContent content, CancellationToken ct)
    {
        var buffer = new byte[MaximumResponseBytes + 1];
        await using var stream = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var used = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, ct)
            .ConfigureAwait(false);
        if (used > MaximumResponseBytes) return null;
        return JsonNode.Parse(buffer.AsSpan(0, used)) is JsonObject body
            && body["key"] is JsonValue value && value.TryGetValue<string>(out var key)
            && !string.IsNullOrWhiteSpace(key)
            ? key
            : null;
    }

    private OpenRouterSignInStatus Failed(string code, Exception? error = null)
    {
        // Only the code and the exception type: a message could quote the code or the key.
        _logger?.LogWarning("OpenRouter sign-in failed: {Code} ({Detail})", code, error?.GetType().Name ?? "none");
        return new("failed", code);
    }
}
