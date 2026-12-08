using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using RuBackend.Business.Settings;
using RuBackend.Providers;
using Xunit;

namespace RuBackend.Tests.Providers;

public sealed class OpenRouterSignInTests
{
    [Fact]
    public async Task Approval_exchanges_the_code_and_saves_the_key_like_a_pasted_one()
    {
        using var test = new Harness(HttpStatusCode.OK, """{"key":"sk-or-test"}""");
        var start = test.SignIn.Start();
        var authorize = Query(start.AuthorizeUri);
        var callback = new Uri(authorize["callback_url"]);

        Assert.Equal("openrouter.ai", start.AuthorizeUri.Host);
        Assert.Equal("localhost", callback.Host);
        Assert.Equal("S256", authorize["code_challenge_method"]);

        await VisitAsync(callback, "?code=abc");
        var status = await test.SettledAsync(start.FlowId);

        Assert.Equal("signed_in", status.State);
        var exchange = JsonNode.Parse(test.Exchange!)!;
        Assert.Equal("abc", exchange["code"]!.GetValue<string>());
        var challenge = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(
            exchange["code_verifier"]!.GetValue<string>()))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        Assert.Equal(authorize["code_challenge"], challenge);
        Assert.Equal("sk-or-test", test.Vault.Value("openrouter_api_key"));
    }

    [Theory]
    [InlineData("", HttpStatusCode.OK, """{"key":"k"}""", OpenRouterSignIn.DeniedCode)]
    [InlineData("?code=abc", HttpStatusCode.Forbidden, "{}", OpenRouterSignIn.RejectedCode)]
    [InlineData("?code=abc", HttpStatusCode.OK, "{}", OpenRouterSignIn.UnavailableCode)]
    public async Task A_sign_in_without_a_key_fails_by_name_and_saves_nothing(
        string query, HttpStatusCode status, string body, string code)
    {
        using var test = new Harness(status, body);
        var start = test.SignIn.Start();

        await VisitAsync(new Uri(Query(start.AuthorizeUri)["callback_url"]), query);
        var outcome = await test.SettledAsync(start.FlowId);

        Assert.Equal(("failed", code), (outcome.State, outcome.Code));
        Assert.Null(test.Vault.Value("openrouter_api_key"));
    }

    [Fact]
    public async Task Cancel_ends_a_waiting_sign_in()
    {
        using var test = new Harness(HttpStatusCode.OK, "{}");
        var start = test.SignIn.Start();

        Assert.True(test.SignIn.Cancel(start.FlowId));

        Assert.Equal("canceled", (await test.SettledAsync(start.FlowId)).State);
    }

    [Fact]
    public void An_openrouter_model_that_takes_no_tools_is_unsupported()
    {
        const string json = """
            {"data":[{"id":"a:free","supported_parameters":["tools"]},
                     {"id":"b:free","supported_parameters":["temperature"]},
                     {"id":"c:free"}]}
            """;

        var openRouter = ProviderCatalogParser.Parse(OpenRouterSignIn.Backend, json);
        var other = ProviderCatalogParser.Parse("Custom OpenAI", json);

        Assert.Equal([true, false, true], openRouter.Select(model => model.Supported));
        Assert.All(other, model => Assert.True(model.Supported));
    }

    private static Dictionary<string, string> Query(Uri uri) => uri.Query.TrimStart('?').Split('&')
        .Select(pair => pair.Split('=', 2))
        .ToDictionary(pair => pair[0], pair => Uri.UnescapeDataString(pair[1]));

    private static async Task VisitAsync(Uri callback, string query)
    {
        using var browser = new HttpClient();
        var address = new UriBuilder(callback) { Host = "127.0.0.1" }.Uri;
        using var response = await browser.GetAsync(new Uri(address.AbsoluteUri + query));
    }

    private sealed class Harness : IDisposable
    {
        private readonly HttpClient _http;

        public Harness(HttpStatusCode status, string body)
        {
            _http = new HttpClient(new Handler(async request =>
            {
                Exchange = await request.Content!.ReadAsStringAsync();
                return new HttpResponseMessage(status) { Content = new StringContent(body) };
            }));
            var settings = new SettingsTransitionService(new MemorySettingsStore(), Vault);
            SignIn = new OpenRouterSignIn(settings, _http);
        }

        public MemoryCredentials Vault { get; } = new();
        public OpenRouterSignIn SignIn { get; }
        public string? Exchange { get; private set; }

        public async Task<OpenRouterSignInStatus> SettledAsync(string flowId)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (SignIn.GetStatus(flowId) is { State: "pending" })
                await Task.Delay(20, timeout.Token);
            return SignIn.GetStatus(flowId)!;
        }

        public void Dispose()
        {
            SignIn.Dispose();
            _http.Dispose();
        }
    }

    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            respond(request);
    }

    private sealed class MemorySettingsStore : ISettingsStore
    {
        private SettingsSnapshot _snapshot = new(new JsonObject(), "OpenAI", "", "", "", "", "", 0.8, 0.5);

        public Task<SettingsSnapshot> ReadAsync(CancellationToken cancellationToken) => Task.FromResult(_snapshot);

        public Task SaveAsync(SettingsSnapshot candidate, CancellationToken cancellationToken)
        {
            _snapshot = candidate;
            return Task.CompletedTask;
        }
    }

    private sealed class MemoryCredentials : ICredentialStore
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

        public string? Value(string account) => _values.GetValueOrDefault(account);

        public Task<string?> GetAsync(string serviceName, string accountName, CancellationToken cancellationToken) =>
            Task.FromResult(_values.GetValueOrDefault(accountName));

        public Task SetAsync(string serviceName, string accountName, string secret, CancellationToken cancellationToken)
        {
            _values[accountName] = secret;
            return Task.CompletedTask;
        }

        public Task DeleteAsync(string serviceName, string accountName, CancellationToken cancellationToken)
        {
            _values.Remove(accountName);
            return Task.CompletedTask;
        }
    }
}
