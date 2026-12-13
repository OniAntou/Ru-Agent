using System.Text.Json.Nodes;
using RuAgent.Client;

namespace RuAgent.Cli.Rpc;

/// <summary>
/// Provider setup for interactive clients, the same steps as the CLI's /provider: list the
/// providers with their key state, verify and store a key, sign in through the browser,
/// select one, or remove its key. A key never leaves these methods: every failure after a
/// key arrives answers with a fixed code and text, never a Host or transport message,
/// because those can quote the request that held it.
/// </summary>
public sealed partial class RpcDispatcher
{
    /// <summary>Longest key accepted; the Host and Credential Manager bound it further.</summary>
    private const int ProviderKeyMaxLength = 4096;

    /// <summary>Shows a sign-in page; tests replace it so no real browser opens.</summary>
    internal Action<Uri> BrowserOpener { get; set; } = AgentSlashCommands.OpenInBrowser;

    private ProviderSignIn? _signIn;

    /// <summary>
    /// Providers this bridge saw sign in. Settings can trail the sign-in by a moment; the
    /// CLI selects right after it too, without reading the key state again.
    /// </summary>
    private readonly HashSet<string> _signedIn = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The panel's sections, in order: set up, browser sign-in, everything else.</summary>
    private static readonly string[] ProviderSections = ["signed_in", "oauth", "providers"];

    private static bool CanSignInWithBrowser(ProviderCredentialTarget target) =>
        target.SignInOnly || target.Choice == SettingsApiClient.OpenRouterChoice;

    private static string ProviderSection(bool hasKey, bool canBrowse) =>
        hasKey ? "signed_in" : canBrowse ? "oauth" : "providers";

    private sealed record ProviderSignIn(string Choice, CancellationTokenSource Cancel, Task<BrowserSignInResult> Flow);

    private async Task<JsonNode> ProviderListAsync(CancellationToken ct)
    {
        var settings = await _settingsClient.GetAsync(ct).ConfigureAwait(false);
        var commands = new AgentSlashCommands(_settingsClient, TextWriter.Null, TextWriter.Null);
        var states = await commands.ReadAllKeyStatesAsync(settings, ct).ConfigureAwait(false);
        var (catalog, error) = await commands.ReadModelsDevProvidersAsync(ct).ConfigureAwait(false);
        var current = AgentSlashCommands.ReadBackend(settings);

        var rows = new List<JsonObject>();
        foreach (var row in Tui.TuiSurfaces.ProviderChoices(current, states, catalog))
        {
            // Blank rows only space the CLI's list; sections say the same here.
            if (row.Value.Length == 0 || ProviderCredential.Resolve(row.Value) is not { } target) continue;
            var hasKey = states.TryGetValue(row.Value, out var present) && present;
            var isCurrent = string.Equals(row.Value, current, StringComparison.OrdinalIgnoreCase);
            var canBrowse = CanSignInWithBrowser(target);
            rows.Add(new JsonObject
            {
                ["choice"] = row.Value,
                ["label"] = row.Label,
                ["section"] = ProviderSection(hasKey, canBrowse),
                ["current"] = isCurrent,
                ["has_key"] = hasKey,
                ["sign_in_only"] = target.SignInOnly,
                ["key_optional"] = target.KeyIsOptional,
                ["can_sign_in"] = target.SignInOnly || !hasKey && canBrowse,
            });
        }

        // Set-up providers lead, then the browser sign-ins, then the rest, each in the CLI's order.
        var items = new JsonArray(rows
            .OrderBy(r => Array.IndexOf(ProviderSections, r["section"]!.GetValue<string>()))
            .ToArray<JsonNode?>());

        return new JsonObject { ["current"] = current, ["items"] = items, ["catalog_unavailable"] = error is not null };
    }

    /// <summary>
    /// Stores a key when one is given (checked by the Host first), then selects the provider
    /// in one settings update. A refused key leaves the saved key and the provider as they were.
    /// </summary>
    private async Task<JsonNode> ProviderSelectAsync(RpcRequest request, CancellationToken ct)
    {
        var choice = RequireString(request, "choice", 128);
        var key = OptionalString(request, "key", ProviderKeyMaxLength)?.Trim() ?? string.Empty;
        var provider = ProviderCredential.Resolve(choice)
            ?? throw Refuse("invalid_provider", "invalid_provider: use a provider from provider.list.");
        try
        {
            var settings = await _settingsClient.GetAsync(ct).ConfigureAwait(false);
            var states = await new AgentSlashCommands(_settingsClient, TextWriter.Null, TextWriter.Null)
                .ReadAllKeyStatesAsync(settings, ct).ConfigureAwait(false);
            var hasKey = states.TryGetValue(provider.Choice, out var present) && present
                || _signedIn.Contains(provider.Choice);
            if (provider.SignInOnly ? !hasKey : key.Length == 0 && !hasKey && !provider.KeyIsOptional)
            {
                throw provider.SignInOnly
                    ? Refuse("sign_in_required", $"sign_in_required: sign in to {provider.DisplayName} first.")
                    : Refuse("provider_key_required", "provider_key_required: enter an API key; provider unchanged.");
            }

            var unchecked_ = false;
            if (key.Length > 0 && !provider.SignInOnly)
            {
                var saved = await _settingsClient.SaveVerifiedKeyAsync(ProviderCredential.KeyPayload(provider, key), ct)
                    .ConfigureAwait(false);
                if (!saved.Saved)
                    throw Refuse(saved.Code ?? "key_save_failed", AgentSlashCommands.ProviderKeyRefusal(provider, saved.Code));
                unchecked_ = saved.Code == "provider_key_unchecked";
            }

            await _settingsClient.UpdateAsync(new JsonObject { ["backend"] = provider.Choice }, ct).ConfigureAwait(false);
            return new JsonObject
            {
                ["choice"] = provider.Choice,
                ["display_name"] = provider.DisplayName,
                ["key_unchecked"] = unchecked_,
            };
        }
        catch (RpcDispatchException)
        {
            throw;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // Never the exception's text: it can quote the request that held the key.
            throw Refuse("provider_setup_failed", "provider_setup_failed: could not confirm settings; check the logs before trying again.");
        }
    }

    private async Task<JsonNode> ProviderRemoveAsync(RpcRequest request, CancellationToken ct)
    {
        var provider = ProviderCredential.Resolve(RequireString(request, "choice", 128))
            ?? throw Refuse("invalid_provider", "invalid_provider: use a provider from provider.list.");
        await _settingsClient.RemoveProviderAsync(provider.Choice, ct).ConfigureAwait(false);
        _signedIn.Remove(provider.Choice);
        // The row stays in the list without its key; these are its flags now.
        return new JsonObject
        {
            ["choice"] = provider.Choice,
            ["display_name"] = provider.DisplayName,
            ["has_key"] = false,
            ["can_sign_in"] = CanSignInWithBrowser(provider),
            ["section"] = ProviderSection(false, CanSignInWithBrowser(provider)),
        };
    }

    /// <summary>
    /// Starts a browser sign-in and answers once the provider's page is open, with its
    /// address for a browser that did not open. The flow runs on in the background so the
    /// bridge keeps serving; provider.signIn.status reads it and .cancel ends it.
    /// </summary>
    private async Task<JsonNode> ProviderSignInStartAsync(RpcRequest request, CancellationToken ct)
    {
        var choice = RequireString(request, "choice", 128);
        if (choice != "chatgpt" && choice != SettingsApiClient.OpenRouterChoice)
            throw Refuse("sign_in_unsupported", "sign_in_unsupported: this provider signs in with an API key.");
        await CancelProviderSignInAsync().ConfigureAwait(false);

        var opened = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancel = new CancellationTokenSource();
        Task OpenBrowser(Uri uri)
        {
            opened.TrySetResult(uri);
            try
            {
                BrowserOpener(uri);
            }
            catch (Exception)
            {
                // No browser opened: the client shows the address to visit instead.
            }

            return Task.CompletedTask;
        }

        var flow = choice == "chatgpt"
            ? _settingsClient.SignInWithChatGptAsync(OpenBrowser, cancel.Token)
            : _settingsClient.SignInWithOpenRouterAsync(OpenBrowser, cancel.Token);
        // A flow nobody reads again still has its failure observed.
        _ = flow.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
        _signIn = new ProviderSignIn(choice, cancel, flow);

        var first = await Task.WhenAny(opened.Task, flow).WaitAsync(ct).ConfigureAwait(false);
        if (first == opened.Task) return new JsonObject { ["choice"] = choice, ["url"] = opened.Task.Result.AbsoluteUri };
        _signIn = null;
        cancel.Dispose();
        var code = (flow.Exception?.InnerException as AgentApiException)?.ErrorCode ?? "sign_in_failed";
        throw Refuse(code, $"{code}: the sign-in could not start. Try again.");
    }

    private Task<JsonNode> ProviderSignInStatusAsync()
    {
        if (_signIn is not { } signIn) throw Refuse("no_sign_in", "no_sign_in: no sign-in is in progress.");
        if (!signIn.Flow.IsCompleted) return Task.FromResult<JsonNode>(new JsonObject { ["state"] = "pending" });

        _signIn = null;
        signIn.Cancel.Dispose();
        var result = signIn.Flow.IsCompletedSuccessfully ? signIn.Flow.Result : null;
        var state = result?.State ?? (signIn.Flow.IsCanceled ? "canceled" : "failed");
        if (result?.SignedIn == true) _signedIn.Add(signIn.Choice);
        var message = result is null
            ? "The sign-in did not complete. Try again."
            : signIn.Choice == "chatgpt"
                ? SettingsApiClient.DescribeChatGptSignIn(result)
                : SettingsApiClient.DescribeOpenRouterSignIn(result);
        return Task.FromResult<JsonNode>(new JsonObject { ["state"] = state, ["code"] = result?.Code, ["message"] = message });
    }

    private async Task<JsonNode> ProviderSignInCancelAsync()
    {
        await CancelProviderSignInAsync().ConfigureAwait(false);
        return new JsonObject { ["state"] = "canceled" };
    }

    /// <summary>Ends a sign-in in progress; the client cancels the Host's flow as it stops.</summary>
    internal async Task CancelProviderSignInAsync()
    {
        if (_signIn is not { } signIn) return;
        _signIn = null;
        await signIn.Cancel.CancelAsync().ConfigureAwait(false);
        try
        {
            await signIn.Flow.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Canceled, failed or slow: the Host abandons the flow by itself after ten minutes.
        }

        signIn.Cancel.Dispose();
    }

    private static RpcDispatchException Refuse(string code, string message) =>
        new(RpcProtocol.ApplicationError, message, code);
}
