using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using RuBackend.Business.Settings;

namespace RuBackend.Providers;

/// <summary>
/// One limit a provider reports. <c>Percent</c> is always the share already used, and is
/// null for a prepaid balance that still has money in it.
/// </summary>
public sealed record ProviderQuotaMeter(string Label, int? Percent, string Detail, DateTimeOffset? ResetsAt);

/// <summary>What one configured provider says is left on its account.</summary>
public sealed record ProviderQuota(string Backend, IReadOnlyList<ProviderQuotaMeter> Meters);

/// <summary>
/// Reads how much of a provider's quota or balance is used (ADR 0064). Display only: nothing
/// here picks, blocks or changes a model. Only endpoints a provider documents for an ordinary
/// API key are listed; a client names which provider, never an address, and the key never
/// leaves the Host.
/// </summary>
/// <remarks>
/// A provider that cannot be read (bad key, no subscription, changed response) is left out
/// without an error: the figures are a convenience and must never look like a failed run.
/// </remarks>
public sealed class ProviderQuotas(HttpClient http, ICredentialStore credentials)
{
    private sealed record Source(
        string Backend, string Url, Func<JsonObject, IEnumerable<ProviderQuotaMeter?>> Parse,
        bool Post = false, bool KeyHeader = false);

    private static readonly Source[] Sources =
    [
        new("models.dev:opencode-go", "https://opencode.ai/inference/go/v1/usage", OpenCodeGoMeters),
        new(OpenRouterSignIn.Backend, "https://openrouter.ai/api/v1/key", OpenRouterMeters),
        new("models.dev:deepseek", "https://api.deepseek.com/user/balance", DeepSeekMeters),
        new("models.dev:moonshotai", "https://api.moonshot.ai/v1/users/me/balance", body => MoonshotMeters(body, "$")),
        new("models.dev:moonshotai-cn", "https://api.moonshot.cn/v1/users/me/balance", body => MoonshotMeters(body, "¥")),
        new("models.dev:siliconflow", "https://api.siliconflow.com/v1/user/info", SiliconFlowMeters),
        new("models.dev:nano-gpt", "https://api.nano-gpt.com/api/subscription/v1/usage", NanoGptUsageMeters, KeyHeader: true),
        new("models.dev:nano-gpt", "https://api.nano-gpt.com/api/check-balance", NanoGptBalanceMeters,
            Post: true, KeyHeader: true),
        new("models.dev:novita-ai", "https://api.novita.ai/openapi/v1/billing/balance/detail", NovitaMeters),
        new("models.dev:venice", "https://api.venice.ai/api/v1/api_keys/rate_limits", VeniceMeters),
    ];

    private const int MaximumResponseBytes = 64 * 1024;
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(6);

    /// <summary>The meters of one provider, or null when it reports none or has no stored key.</summary>
    public async Task<ProviderQuota?> ReadAsync(string backend, CancellationToken ct)
    {
        var sources = Sources.Where(source => string.Equals(source.Backend, backend, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (sources.Length == 0) return null;
        var read = await Task.WhenAll(sources.Select(source => ReadAsync(source, ct))).ConfigureAwait(false);
        var meters = read.SelectMany(found => found).ToArray();
        return meters.Length == 0 ? null : new(sources[0].Backend, meters);
    }

    private async Task<IReadOnlyList<ProviderQuotaMeter>> ReadAsync(Source source, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(ReadTimeout);
        try
        {
            var account = ProviderSelection.CredentialAccountForAlias(source.Backend)!;
            if (await credentials.GetAsync("Ru", account, timeout.Token).ConfigureAwait(false) is not { Length: > 0 } key)
                return [];
            if (await SendAsync(source, key, timeout.Token).ConfigureAwait(false) is not { } body) return [];
            return source.Parse(body).OfType<ProviderQuotaMeter>().ToArray();
        }
        catch (Exception error) when (!ct.IsCancellationRequested
            && error is HttpRequestException or IOException or JsonException or InvalidOperationException
                or ArgumentException or FormatException or CredentialStoreException or OperationCanceledException)
        {
            return [];
        }
    }

    private async Task<JsonObject?> SendAsync(Source source, string key, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(source.Post ? HttpMethod.Post : HttpMethod.Get, source.Url);
        if (source.KeyHeader) request.Headers.Add("x-api-key", key);
        else request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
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
                $"{Money(remaining, "$")} of {Money(limit, "$")} left{period}", null);
        }
        else if (Number(data["usage_monthly"]) is { } spent)
        {
            yield return new("This month", null, $"{Money(spent, "$")} used", null);
        }
    }

    private static IEnumerable<ProviderQuotaMeter?> DeepSeekMeters(JsonObject body)
    {
        var refused = body["is_available"] is JsonValue available && available.TryGetValue<bool>(out var ok) && !ok;
        foreach (var entry in (body["balance_infos"] as JsonArray)?.OfType<JsonObject>().Take(4) ?? [])
        {
            var symbol = Text(entry["currency"]) switch { "USD" => "$", "CNY" => "¥", _ => null };
            if (symbol is not null) yield return Balance("Balance", Number(entry["total_balance"]), symbol, refused);
        }
    }

    private static IEnumerable<ProviderQuotaMeter?> MoonshotMeters(JsonObject body, string symbol)
    {
        yield return Balance("Balance", Number((body["data"] as JsonObject)?["available_balance"]), symbol);
    }

    // The documentation does not state a currency, so none is claimed.
    private static IEnumerable<ProviderQuotaMeter?> SiliconFlowMeters(JsonObject body)
    {
        yield return Balance("Balance", Number((body["data"] as JsonObject)?["totalBalance"]), string.Empty);
    }

    private static IEnumerable<ProviderQuotaMeter?> NanoGptUsageMeters(JsonObject body)
    {
        if (body["active"] is not JsonValue active || !active.TryGetValue<bool>(out var subscribed) || !subscribed)
            yield break;
        yield return NanoGptWindow("Daily input tokens", body["dailyInputTokens"] as JsonObject);
        yield return NanoGptWindow("Weekly input tokens", body["weeklyInputTokens"] as JsonObject);
        yield return NanoGptWindow("Daily images", body["dailyImages"] as JsonObject);
    }

    // The share is worked out from the counts: the documentation does not give percentUsed's scale.
    private static ProviderQuotaMeter? NanoGptWindow(string label, JsonObject? window)
    {
        if (Number(window?["used"]) is not { } used || Number(window?["remaining"]) is not { } left || used + left <= 0)
            return null;
        var percent = Percent(used * 100 / (used + left));
        DateTimeOffset? resets = Number(window!["resetAt"]) is { } at and > 0 and < 10_000_000_000_000m
            ? DateTimeOffset.FromUnixTimeMilliseconds((long)at)
            : null;
        return new(label, percent, $"{percent}% used", resets);
    }

    // The response also carries a deposit address, which is not read.
    private static IEnumerable<ProviderQuotaMeter?> NanoGptBalanceMeters(JsonObject body)
    {
        // A subscriber with no prepaid money is not out of quota, so zero is not "limit reached".
        yield return Number(body["usd_balance"]) is { } usd
            ? new("Balance", null, $"{Money(usd, "$")} left", null)
            : null;
    }

    // Novita counts in ten-thousandths of a US dollar.
    private static IEnumerable<ProviderQuotaMeter?> NovitaMeters(JsonObject body)
    {
        yield return Balance("Balance", Number(body["availableBalance"]) / 10_000, "$");
    }

    private static IEnumerable<ProviderQuotaMeter?> VeniceMeters(JsonObject body)
    {
        if ((body["data"] as JsonObject)?["balances"] is not JsonObject balances) yield break;
        // Any one of these pays for a call, so an empty one alone is not a reached limit.
        foreach (var (field, label, symbol) in new[]
                 {
                     ("USD", "USD balance", "$"),
                     ("DIEM", "DIEM balance", ""),
                     ("BUNDLED_CREDITS", "Bundled credits", "$"),
                 })
        {
            if (Number(balances[field]) is { } amount)
                yield return new(label, null, $"{Money(amount, symbol)} left", null);
        }
    }

    /// <summary>A prepaid balance: a bar only once it is spent, because it has no size.</summary>
    private static ProviderQuotaMeter? Balance(string label, decimal? amount, string symbol, bool refused = false) =>
        amount is { } value
            ? new(label, refused || value <= 0 ? 100 : null, $"{Money(value, symbol)} left", null)
            : null;

    private static string Money(decimal amount, string symbol) =>
        (amount < 0 ? "-" : string.Empty) + symbol + Math.Abs(amount).ToString("0.00", CultureInfo.InvariantCulture);

    private static string Invariant(FormattableString text) => FormattableString.Invariant(text);

    private static int Percent(decimal used) => (int)Math.Round(Math.Clamp(used, 0, 100));

    // Some providers send amounts as strings. Bounded so the arithmetic above cannot overflow.
    private static decimal? Number(JsonNode? node)
    {
        if (node is not JsonValue value) return null;
        if (!value.TryGetValue<decimal>(out var number)
            && !(value.TryGetValue<string>(out var text)
                && decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number)))
        {
            return null;
        }

        return Math.Abs(number) <= 1_000_000_000_000_000m ? number : null;
    }

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
