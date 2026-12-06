using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace RuAgent.Client;

/// <summary>
/// Where a ChatGPT plan sign-in ended: <c>signed_in</c>, <c>failed</c> or <c>canceled</c>.
/// <see cref="Detail"/> is OpenAI's own bounded word for a failure, such as its OAuth error.
/// </summary>
public sealed record ChatGptSignInResult(string State, string? Code, string? Email, string? Detail = null)
{
    public bool SignedIn => State == "signed_in";
}

/// <summary>
/// The ChatGPT plan's browser sign-in (ADR 0060), shared by the desktop app and the
/// terminal so both start, open and follow it the same way.
/// </summary>
public sealed partial class SettingsApiClient
{
    /// <summary>The page where the user manages plan usage and per-app limits.</summary>
    public const string ChatGptManageUsageUrl = "https://chatgpt.com/settings/usage";

    private static readonly TimeSpan ChatGptPollInterval = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Starts a sign-in, hands its URL to <paramref name="openBrowser"/>, and waits until
    /// the browser comes back, the Host gives up, or <paramref name="cancellationToken"/>
    /// fires (which cancels the sign-in on the Host too).
    /// </summary>
    public async Task<ChatGptSignInResult> SignInWithChatGptAsync(
        Func<Uri, Task> openBrowser, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(openBrowser);
        using var started = await SendAsync(HttpMethod.Post, "settings/provider/sign-in", cancellationToken,
            new System.Text.Json.Nodes.JsonObject { ["backend_choice"] = "chatgpt" }).ConfigureAwait(false);
        var root = started.RootElement;
        var flowId = ReadString(root, "flow_id");
        // Only OpenAI's own authorize page is opened, whatever the response says.
        if (string.IsNullOrEmpty(flowId) || flowId.Length > 64
            || !Uri.TryCreate(ReadString(root, "authorize_url"), UriKind.Absolute, out var authorize)
            || authorize.Scheme != Uri.UriSchemeHttps
            || !string.Equals(authorize.Host, "auth.openai.com", StringComparison.OrdinalIgnoreCase))
            throw new AgentApiException("invalid_response", "ChatGPT sign-in did not return an OpenAI sign-in page.");

        try
        {
            await openBrowser(authorize).ConfigureAwait(false);
            while (true)
            {
                await Task.Delay(ChatGptPollInterval, cancellationToken).ConfigureAwait(false);
                using var status = await SendAsync(HttpMethod.Get,
                    "settings/provider/sign-in/" + Uri.EscapeDataString(flowId), cancellationToken).ConfigureAwait(false);
                var state = ReadString(status.RootElement, "state");
                if (state is "pending") continue;
                if (state is not ("signed_in" or "failed" or "canceled"))
                    throw new AgentApiException("invalid_response", "Unknown ChatGPT sign-in state.");
                var detail = ReadString(status.RootElement, "detail");
                return new ChatGptSignInResult(state, ReadString(status.RootElement, "code"),
                    ReadString(status.RootElement, "email"), detail is { Length: > 0 and <= 64 } ? detail : null);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            try
            {
                using var _ = await SendAsync(HttpMethod.Post,
                    "settings/provider/sign-in/" + Uri.EscapeDataString(flowId) + "/cancel", CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (Exception error) when (error is AgentApiException or HttpRequestException)
            {
                // The Host abandons the sign-in by itself after ten minutes.
            }

            throw;
        }
    }

    /// <summary>What a failed or canceled sign-in means, in words for the user.</summary>
    public static string DescribeChatGptSignIn(ChatGptSignInResult result) => result.State switch
    {
        "signed_in" => result.Email is { Length: > 0 } email
            ? $"Signed in to ChatGPT as {email}. Runs on this provider use your ChatGPT plan."
            : "Signed in to ChatGPT. Runs on this provider use your ChatGPT plan.",
        "canceled" => "ChatGPT sign-in was canceled or timed out.",
        _ => result.Code switch
        {
            "chatgpt_sign_in_denied" => "ChatGPT sign-in was declined in the browser.",
            "chatgpt_plan_not_granted" =>
                "You signed in, but OpenAI did not let Ru use this account's ChatGPT plan. "
                + "A Free plan, for example, cannot be used by apps; use a Plus or Pro account or an API key.",
            // OpenAI answers a Free plan's sign-in this way too: say so rather than leave a guess.
            "chatgpt_sign_in_rejected" when result.Detail == "invalid_grant" =>
                "OpenAI refused the sign-in (invalid_grant). If this account is on the Free plan, OpenAI does not "
                + "let apps use it; sign in with a Plus or Pro account, or use an API key. Otherwise, try again.",
            "chatgpt_sign_in_rejected" => "OpenAI refused the sign-in" + DetailSuffix(result) + ". Try signing in again.",
            "chatgpt_tokens_incomplete" => "OpenAI's answer to the sign-in was missing a token" + DetailSuffix(result) + ". Try again.",
            "chatgpt_registration_incomplete" => "OpenAI did not finish registering Ru. Try signing in again.",
            "chatgpt_session_too_large" => "The ChatGPT sign-in is too large for Windows Credential Manager.",
            "chatgpt_client_invalid" => "OpenAI refused Ru's registration. Try signing in again.",
            "chatgpt_token_unavailable" => "OpenAI's sign-in service could not be reached. Try again in a moment.",
            _ => "ChatGPT sign-in did not complete" + DetailSuffix(result) + ". Try again.",
        },
    };

    private static string DetailSuffix(ChatGptSignInResult result) =>
        result.Detail is { Length: > 0 } detail ? $" ({detail})" : string.Empty;

    private async Task<JsonDocument> SendAsync(
        HttpMethod method, string path, CancellationToken cancellationToken, System.Text.Json.Nodes.JsonObject? body = null)
    {
        using var request = new HttpRequestMessage(method, new Uri(_session.BaseUri, path));
        if (body is not null)
            request.Content = new StringContent(body.ToJsonString(), System.Text.Encoding.UTF8, "application/json");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _session.BearerToken);
        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Unauthorized || response.StatusCode == HttpStatusCode.Forbidden)
            throw new AgentApiException("unauthorized", "Bearer rejected.", (int)response.StatusCode);
        var content = await BoundedHttpResponseReader.ReadAsync(response.Content, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new AgentApiException("chatgpt_sign_in_unavailable", $"HTTP {(int)response.StatusCode}", (int)response.StatusCode);
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(content);
        }
        catch (JsonException ex)
        {
            throw new AgentApiException("invalid_response", ex.Message);
        }

        try
        {
            EnsureOkEnvelope(document.RootElement, "chatgpt_sign_in_unavailable");
            return document;
        }
        catch
        {
            document.Dispose();
            throw;
        }
    }
}
