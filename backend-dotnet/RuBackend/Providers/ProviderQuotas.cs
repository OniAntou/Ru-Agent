using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using RuBackend.Business.Settings;

namespace RuBackend.Providers;

/// <summary>One limit a provider reports. <c>Percent</c> is always the share already used.</summary>
public sealed record ProviderQuotaMeter(string Label, int? Percent, string Detail, DateTimeOffset? ResetsAt);

/// <summary>What one configured provider says is left on its account.</summary>
public sealed record ProviderQuota(string Backend, IReadOnlyList<ProviderQuotaMeter> Meters);

/// <summary>
/// Reads how much of a provider's quota is used (ADR 0064). Display only: nothing here picks,
/// blocks or changes a model. Each provider has one fixed endpoint, asked only when its key is
/// stored; no address comes from a client or a catalog, and the key never leaves the Host.
/// </summary>
/// <remarks>
/// A provider that cannot be read (bad key, no subscription, changed response) is left out
/// without an error: the figures are a convenience and must never look like a failed run.
/// </remarks>
public sealed class ProviderQuotas(HttpClient http, ICredentialStore credentials)
{
    internal const string OpenCodeGo = "models.dev:opencode-go";
    internal static readonly Uri OpenCodeGoUsage = new("https://opencode.ai/inference/go/v1/usage");
    internal static readonly Uri OpenRouterKey = new("https://openrouter.ai/api/v1/key");

    private const int MaximumResponseBytes = 64 * 1024;
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(6);

    public async Task<IReadOnlyList<ProviderQuota>> ReadAsync(CancellationToken ct)
    {
        var found = await Task.WhenAll(
            ReadAsync(OpenCodeGo, OpenCodeGoUsage, OpenCodeGoMeters, ct),
            ReadAsync(OpenRouterSignIn.Backend, OpenRouterKey, OpenRouterMeters, ct)).ConfigureAwait(false);
        return found.OfType<ProviderQuota>().ToArray();
    }

    private async Task<ProviderQuota?> ReadAsync(
        string backend, Uri endpoint, Func<JsonObject, IEnumerable<ProviderQuotaMeter?>> parse, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(ReadTimeout);
        try
        {
            var account = ProviderSelection.CredentialAccountForAlias(backend)!;
            if (await credentials.GetAsync("Ru", account, timeout.Token).ConfigureAwait(false) is not { Length: > 0 } key)
                return null;
            if (await GetAsync(endpoint, key, timeout.Token).ConfigureAwait(false) is not { } body) return null;
            var meters = parse(body).OfType<ProviderQuotaMeter>().ToArray();
            return meters.Length == 0 ? null : new(backend, meters);
        }
        catch (Exception error) when (!ct.IsCancellationRequested
            && error is HttpRequestException or IOException or JsonException or InvalidOperationException
                or ArgumentException or FormatException or CredentialStoreException or OperationCanceledException)
        {
            return null;
        }
    }

    private async Task<JsonObject?> GetAsync(Uri endpoint, string key, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaximumResponseBytes) return null;
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[8 * 1024];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > MaximumResponseBytes) return null;
            buffer.Write(chunk, 0, read);
        }

        return JsonNode.Parse(buffer.ToArray(), documentOptions: new JsonDocumentOptions { MaxDepth = 16 }) as JsonObject;
    }

    private static IEnumerable<ProviderQuotaMeter?> OpenCodeGoMeters(JsonObject body)
    {
        var usage = body["usage"] as JsonObject;
        yield return OpenCodeGoWindow("5-hour", usage?["rolling"] as JsonObject);
        yield return OpenCodeGoWindow("Weekly", usage?["weekly"] as JsonObject);
        yield return OpenCodeGoWindow("Monthly", usage?["monthly"] as JsonObject);
    }

    private static ProviderQuotaMeter? OpenCodeGoWindow(string label, JsonObject? window)
    {
        if (window is null) return null;
        var limited = Text(window["status"]) == "rate-limited";
        int? percent = Number(window["percent"]) is { } used ? Percent(used) : null;
        if (percent is null && !limited) return null;
        var detail = limited ? "limit reached" : $"{percent}% used";
        DateTimeOffset? resets = DateTimeOffset.TryParse(Text(window["resetsAt"]), CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out var at) ? at : null;
        return new(label, percent ?? 100, detail, resets);
    }

    // Only numbers are read from this response: it also carries a label for the key.
    private static IEnumerable<ProviderQuotaMeter?> OpenRouterMeters(JsonObject body)
    {
        if (body["data"] is not JsonObject data) yield break;

        if (data["free_model_daily_requests"] is JsonObject free
            && Number(free["limit"]) is { } requests and > 0
            && Number(free["remaining"]) is { } left)
        {
            yield return new("Free requests today", Percent((requests - left) * 100 / requests),
                Invariant($"{left:0} of {requests:0} left"), null);
        }

        if (Number(data["limit"]) is { } limit and > 0 && Number(data["limit_remaining"]) is { } remaining)
        {
            var period = Text(data["limit_reset"]) is "daily" or "weekly" or "monthly"
                ? ", resets " + Text(data["limit_reset"])
                : string.Empty;
            yield return new("Key limit", Percent((limit - remaining) * 100 / limit),
                Invariant($"${remaining:0.00} of ${limit:0.00} left{period}"), null);
        }
        else if (Number(data["usage_monthly"]) is { } spent)
        {
            yield return new("This month", null, Invariant($"${spent:0.00} used"), null);
        }
    }

    private static string Invariant(FormattableString text) => FormattableString.Invariant(text);

    private static int Percent(decimal used) => (int)Math.Round(Math.Clamp(used, 0, 100));

    // Bounded so the percentage arithmetic above cannot overflow.
    private static decimal? Number(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<decimal>(out var number) && Math.Abs(number) <= 1_000_000_000_000m
            ? number
            : null;

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
