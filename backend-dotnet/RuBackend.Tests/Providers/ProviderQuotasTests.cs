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
        public List<(Uri Uri, string? Authorization)> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            lock (Requests) Requests.Add((request.RequestUri!, request.Headers.Authorization?.ToString()));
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

    [Fact]
    public async Task Nothing_is_asked_without_a_stored_key()
    {
        var server = new Server(_ => Json(GoUsage));

        Assert.Empty(await Reader(server, new Credentials()).ReadAsync(CancellationToken.None));
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task Each_provider_is_asked_at_its_fixed_address_with_its_own_key()
    {
        var server = new Server(uri => Json(uri.Host == "opencode.ai" ? GoUsage : RouterUsage));

        var quotas = await Reader(server, Both()).ReadAsync(CancellationToken.None);

        Assert.Equal(
            [
                ("https://openrouter.ai/api/v1/key", "Bearer " + RouterKey),
                ("https://opencode.ai/inference/go/v1/usage", "Bearer " + GoKey),
            ],
            server.Requests.Select(request => (request.Uri.AbsoluteUri, request.Authorization!))
                .OrderByDescending(request => request.AbsoluteUri.Contains("openrouter")));

        var go = quotas.Single(quota => quota.Backend == "models.dev:opencode-go");
        Assert.Equal(["5-hour", "Weekly"], go.Meters.Select(meter => meter.Label));
        Assert.Equal("42% used", go.Meters[0].Detail);
        Assert.Equal(new DateTimeOffset(2027, 1, 2, 3, 4, 5, TimeSpan.Zero), go.Meters[0].ResetsAt);
        Assert.Equal("limit reached", go.Meters[1].Detail);

        var router = quotas.Single(quota => quota.Backend == "models.dev:openrouter");
        Assert.Equal(["Free requests today", "Key limit"], router.Meters.Select(meter => meter.Label));
        Assert.Equal(("42 of 50 left", 16), (router.Meters[0].Detail, router.Meters[0].Percent));
        Assert.Equal(("$12.40 of $20.00 left, resets monthly", 38), (router.Meters[1].Detail, router.Meters[1].Percent));

        // Only Ru's own meter fields leave the Host: no key and no provider label.
        var json = JsonSerializer.Serialize(quotas);
        Assert.DoesNotContain(GoKey, json);
        Assert.DoesNotContain(RouterKey, json);
        Assert.DoesNotContain("sk-or", json);
    }

    [Fact]
    public async Task A_key_without_a_limit_shows_what_was_spent()
    {
        var server = new Server(_ => Json("""{"data":{"limit":null,"limit_remaining":null,"usage_monthly":3.204}}"""));

        var quota = Assert.Single(await Reader(server, new Credentials(("openrouter_api_key", RouterKey)))
            .ReadAsync(CancellationToken.None));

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
    public async Task An_unreadable_provider_is_left_out_and_the_other_still_shows(string failure)
    {
        var server = new Server(uri => uri.Host != "opencode.ai" ? Json(RouterUsage) : failure switch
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

        var quota = Assert.Single(await Reader(server, Both()).ReadAsync(CancellationToken.None));

        Assert.Equal("models.dev:openrouter", quota.Backend);
        Assert.DoesNotContain(server.Requests, request => request.Uri.Host == "example.com");
    }
}
