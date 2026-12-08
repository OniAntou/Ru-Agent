using System.Net;
using System.Text;
using System.Text.Json;
using RuBackend.Business.Settings;
using RuBackend.Providers;
using Xunit;

namespace RuBackend.Tests.Providers;

public sealed class ProviderQuotasTests
{
    private const string GoKey = "test-go-key";
    private const string RouterKey = "test-router-key";

    private sealed class Server(Func<Uri, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<(Uri Uri, string? Authorization, HttpMethod Method, string? KeyHeader)> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            lock (Requests)
                Requests.Add((request.RequestUri!, request.Headers.Authorization?.ToString(), request.Method,
                    request.Headers.TryGetValues("x-api-key", out var keys) ? keys.Single() : null));
            return Task.FromResult(answer(request.RequestUri!));
        }
    }

    private sealed class Credentials(params (string Account, string Secret)[] stored) : ICredentialStore
    {
        public Task<string?> GetAsync(string serviceName, string accountName, CancellationToken cancellationToken) =>
            Task.FromResult(serviceName == "Ru"
                ? stored.FirstOrDefault(entry => entry.Account == accountName).Secret
                : null);

        public Task SetAsync(string serviceName, string accountName, string secret, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("quota reads must not write credentials");

        public Task DeleteAsync(string serviceName, string accountName, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("quota reads must not delete credentials");
    }

    private static Credentials Both() => new(("opencode-go_api_key", GoKey), ("openrouter_api_key", RouterKey));

    private static ProviderQuotas Reader(Server server, ICredentialStore credentials) =>
        new(new HttpClient(server), credentials);

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private const string GoUsage = """
        {"usage":{"rolling":{"status":"ok","percent":42,"resetsAt":"2027-01-02T03:04:05Z"},
          "weekly":{"status":"rate-limited","percent":100,"resetsAt":"2027-01-05T00:00:00Z"},
          "monthly":{"status":"ok","percent":"unknown"}}}
        """;

    private const string RouterUsage = """
        {"data":{"label":"sk-or-v1-abc...xyz","limit":20,"limit_remaining":12.4,"limit_reset":"monthly",
          "usage_monthly":7.6,"free_model_daily_requests":{"used":8,"limit":50,"remaining":42}}}
        """;

    private const string Go = "models.dev:opencode-go";
    private const string Router = "models.dev:openrouter";

    [Theory]
    [InlineData(Go)]
    [InlineData("models.dev:anthropic")]
    [InlineData("")]
    public async Task Nothing_is_asked_without_a_stored_key_or_a_documented_endpoint(string backend)
    {
        var server = new Server(_ => Json(GoUsage));
        var credentials = backend == Go ? new Credentials() : new Credentials(("anthropic_api_key", GoKey));

        Assert.Null(await Reader(server, credentials).ReadAsync(backend, CancellationToken.None));
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task Only_the_named_provider_is_asked_at_its_fixed_address_with_its_own_key()
    {
        var server = new Server(uri => Json(uri.Host == "opencode.ai" ? GoUsage : RouterUsage));

        var go = (await Reader(server, Both()).ReadAsync(Go, CancellationToken.None))!;

        var asked = Assert.Single(server.Requests);
        Assert.Equal(("https://opencode.ai/inference/go/v1/usage", "Bearer " + GoKey),
            (asked.Uri.AbsoluteUri, asked.Authorization));
        Assert.Equal(["5-hour", "Weekly"], go.Meters.Select(meter => meter.Label));
        Assert.Equal("42% used", go.Meters[0].Detail);
        Assert.Equal(new DateTimeOffset(2027, 1, 2, 3, 4, 5, TimeSpan.Zero), go.Meters[0].ResetsAt);
        Assert.Equal("limit reached", go.Meters[1].Detail);

        var router = (await Reader(server, Both()).ReadAsync(Router, CancellationToken.None))!;

        Assert.Equal(("https://openrouter.ai/api/v1/key", "Bearer " + RouterKey),
            (server.Requests[1].Uri.AbsoluteUri, server.Requests[1].Authorization));
        Assert.Equal(["Free requests today", "Key limit"], router.Meters.Select(meter => meter.Label));
        Assert.Equal(("42 of 50 left", 16), (router.Meters[0].Detail, router.Meters[0].Percent));
        Assert.Equal(("$12.40 of $20.00 left, resets monthly", 38), (router.Meters[1].Detail, router.Meters[1].Percent));

        // Only Ru's own meter fields leave the Host: no key and no provider label.
        var json = JsonSerializer.Serialize(new[] { go, router });
        Assert.DoesNotContain(GoKey, json);
        Assert.DoesNotContain(RouterKey, json);
        Assert.DoesNotContain("sk-or", json);
    }

    // Response shapes are the ones each provider documents.
    [Theory]
    [InlineData("deepseek", "https://api.deepseek.com/user/balance",
        """{"is_available":true,"balance_infos":[{"currency":"CNY","total_balance":"110.00"}]}""",
        "Balance: ¥110.00 left")]
    [InlineData("moonshotai", "https://api.moonshot.ai/v1/users/me/balance",
        """{"code":0,"data":{"available_balance":49.58894},"status":true}""", "Balance: $49.59 left")]
    [InlineData("moonshotai-cn", "https://api.moonshot.cn/v1/users/me/balance",
        """{"code":0,"data":{"available_balance":3},"status":true}""", "Balance: ¥3.00 left")]
    [InlineData("siliconflow", "https://api.siliconflow.com/v1/user/info",
        """{"code":20000,"data":{"email":"a@b.c","balance":"0.88","totalBalance":"88.88"}}""", "Balance: 88.88 left")]
    [InlineData("novita-ai", "https://api.novita.ai/openapi/v1/billing/balance/detail",
        """{"availableBalance":"1000000","cashBalance":"800000"}""", "Balance: $100.00 left")]
    [InlineData("venice", "https://api.venice.ai/api/v1/api_keys/rate_limits",
        """{"data":{"balances":{"USD":50.23,"DIEM":100.023}}}""",
        "USD balance: $50.23 left|DIEM balance: 100.02 left")]
    public async Task A_documented_balance_reads_as_what_is_left(string id, string url, string body, string expected)
    {
        var server = new Server(_ => Json(body));

        var quota = (await Reader(server, new Credentials((id + "_api_key", GoKey)))
            .ReadAsync("models.dev:" + id, CancellationToken.None))!;

        var asked = Assert.Single(server.Requests);
        Assert.Equal((url, "Bearer " + GoKey, HttpMethod.Get, null),
            (asked.Uri.AbsoluteUri, asked.Authorization, asked.Method, asked.KeyHeader));
        Assert.Equal(expected, string.Join("|", quota.Meters.Select(meter => $"{meter.Label}: {meter.Detail}")));
        Assert.All(quota.Meters, meter => Assert.Null(meter.Percent));
    }

    [Theory]
    [InlineData("""{"is_available":false,"balance_infos":[{"currency":"USD","total_balance":"0.10"}]}""")]
    [InlineData("""{"is_available":true,"balance_infos":[{"currency":"USD","total_balance":"0.00"}]}""")]
    public async Task A_spent_balance_reads_as_a_reached_limit(string body)
    {
        var quota = (await Reader(new Server(_ => Json(body)), new Credentials(("deepseek_api_key", GoKey)))
            .ReadAsync("models.dev:deepseek", CancellationToken.None))!;

        Assert.Equal(100, Assert.Single(quota.Meters).Percent);
    }

    [Fact]
    public async Task NanoGpt_shows_its_subscription_windows_and_its_balance()
    {
        var server = new Server(uri => Json(uri.AbsolutePath.EndsWith("usage", StringComparison.Ordinal)
            ? """{"active":true,"dailyInputTokens":{"used":250,"remaining":750,"percentUsed":0.25,"resetAt":1798862645000},"weeklyInputTokens":null}"""
            : """{"usd_balance":"0.00","nanoDepositAddress":"nano_abc"}"""));

        var quota = (await Reader(server, new Credentials(("nano-gpt_api_key", GoKey)))
            .ReadAsync("models.dev:nano-gpt", CancellationToken.None))!;

        Assert.Equal(["Daily input tokens", "Balance"], quota.Meters.Select(meter => meter.Label));
        Assert.Equal(("25% used", 25), (quota.Meters[0].Detail, quota.Meters[0].Percent));
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1798862645000), quota.Meters[0].ResetsAt);
        Assert.Equal(("$0.00 left", null), (quota.Meters[1].Detail, quota.Meters[1].Percent));
        Assert.Equal(
            [
                ("https://api.nano-gpt.com/api/check-balance", HttpMethod.Post, GoKey),
                ("https://api.nano-gpt.com/api/subscription/v1/usage", HttpMethod.Get, GoKey),
            ],
            server.Requests.Select(request => (request.Uri.AbsoluteUri, request.Method, request.KeyHeader!))
                .OrderBy(request => request.AbsoluteUri, StringComparer.Ordinal));
        Assert.All(server.Requests, request => Assert.Null(request.Authorization));
        Assert.DoesNotContain("nano_abc", JsonSerializer.Serialize(quota));
    }

    [Fact]
    public async Task A_key_without_a_limit_shows_what_was_spent()
    {
        var server = new Server(_ => Json("""{"data":{"limit":null,"limit_remaining":null,"usage_monthly":3.204}}"""));

        var quota = (await Reader(server, new Credentials(("openrouter_api_key", RouterKey)))
            .ReadAsync(Router, CancellationToken.None))!;

        var meter = Assert.Single(quota.Meters);
        Assert.Equal(("This month", "$3.20 used", null), (meter.Label, meter.Detail, meter.Percent));
    }

    [Theory]
    [InlineData("unauthorized")]
    [InlineData("no-subscription")]
    [InlineData("redirect")]
    [InlineData("not-json")]
    [InlineData("duplicate-keys")]
    [InlineData("other-shape")]
    [InlineData("oversized")]
    [InlineData("offline")]
    [InlineData("timeout")]
    public async Task An_unreadable_provider_shows_nothing(string failure)
    {
        var server = new Server(_ => failure switch
        {
            "unauthorized" => new(HttpStatusCode.Unauthorized),
            "no-subscription" => new(HttpStatusCode.Forbidden),
            "redirect" => new(HttpStatusCode.Redirect) { Headers = { Location = new("https://example.com/") } },
            "not-json" => Json("<html>"),
            "duplicate-keys" => Json("""{"usage":{},"usage":{}}"""),
            "other-shape" => Json("""{"usage":[1,2]}"""),
            "oversized" => Json(GoUsage + new string(' ', 70 * 1024)),
            "offline" => throw new HttpRequestException("offline"),
            _ => throw new TaskCanceledException(),
        });

        Assert.Null(await Reader(server, Both()).ReadAsync(Go, CancellationToken.None));
        Assert.DoesNotContain(server.Requests, request => request.Uri.Host == "example.com");
    }
}
