using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using RuAgent.Broker.Configuration;
using RuAgent.Broker.Tools.Web;
using Xunit;

namespace RuAgent.Broker.Tests;

/// <summary>web_search through a search API with the user's own key.</summary>
public sealed class WebSearchKeyedTests
{
    private const string Sentinel = "sk-SENTINEL-search-key-0123456789";

    [Fact]
    public async Task Brave_sends_the_key_only_in_its_header_and_reads_web_results()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK, """
            {"web":{"results":[{"title":"<strong>.NET</strong> docs","url":"https://learn.microsoft.com/dotnet","description":"Learn <strong>.NET</strong>"}]}}
            """);
        var result = Assert.Single(await Adapter(handler, WebSearchProvider.Brave).SearchAsync("dotnet docs", 3, CancellationToken.None));

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("api.search.brave.com", request.Uri.Host);
        Assert.Contains("q=dotnet%20docs", request.Uri.Query);
        Assert.Contains("count=3", request.Uri.Query);
        Assert.DoesNotContain(Sentinel, request.Uri.AbsoluteUri);
        Assert.Equal(Sentinel, request.Headers["X-Subscription-Token"]);
        Assert.Equal(".NET docs", result.Title);
        Assert.Equal("Learn .NET", result.Snippet);
    }

    [Fact]
    public async Task Tavily_posts_the_query_and_sends_a_bearer_key()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK, """
            {"results":[{"title":"Tavily","url":"https://example.com/a","content":"about a"}]}
            """);
        var result = Assert.Single(await Adapter(handler, WebSearchProvider.Tavily).SearchAsync("about a", 5, CancellationToken.None));

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("api.tavily.com", request.Uri.Host);
        Assert.Equal("Bearer " + Sentinel, request.Headers["Authorization"]);
        var body = JsonNode.Parse(request.Body!)!.AsObject();
        Assert.Equal("about a", (string?)body["query"]);
        Assert.Equal(5, (int?)body["max_results"]);
        Assert.DoesNotContain(Sentinel, request.Body);
        Assert.Equal("about a", result.Snippet);
    }

    [Fact]
    public async Task Exa_posts_the_query_with_its_api_key_header()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK, """
            {"results":[{"title":"Exa","url":"https://example.com/b","text":"body text"}]}
            """);
        var result = Assert.Single(await Adapter(handler, WebSearchProvider.Exa).SearchAsync("b", CancellationToken.None));

        var request = Assert.Single(handler.Requests);
        Assert.Equal("api.exa.ai", request.Uri.Host);
        Assert.Equal(Sentinel, request.Headers["x-api-key"]);
        Assert.Equal("b", (string?)JsonNode.Parse(request.Body!)!["query"]);
        Assert.Equal("body text", result.Snippet);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "web_search_key_rejected")]
    [InlineData(HttpStatusCode.Forbidden, "web_search_key_rejected")]
    [InlineData(HttpStatusCode.TooManyRequests, "web_search_quota_exceeded")]
    [InlineData((HttpStatusCode)432, "web_search_quota_exceeded")]
    public async Task A_rejected_key_or_spent_quota_falls_back_to_the_free_engines_and_says_why(HttpStatusCode status, string code)
    {
        var handler = new RecordingHandler(status, "{}", freeEngineHtml: FreeEngineHtml);
        var outcome = await Adapter(handler, WebSearchProvider.Tavily).SearchWithNoticeAsync("q", 5, CancellationToken.None);

        Assert.Single(outcome.Results);
        var fallback = Assert.IsType<WebSearchFallback>(outcome.Fallback);
        Assert.Equal(code, fallback.Code);
        Assert.Equal("tavily", fallback.ProviderId);
        Assert.Contains("Tavily", fallback.Notice);
        Assert.Contains("free engines", fallback.Notice);
        Assert.Equal("api.tavily.com", handler.Requests[0].Uri.Host);
        // The key went to its provider only, never to a free engine.
        Assert.All(handler.Requests.Skip(1), request =>
        {
            Assert.False(request.Uri.Host.StartsWith("api.", StringComparison.Ordinal));
            Assert.DoesNotContain(request.Headers.Values, value => value.Contains(Sentinel, StringComparison.Ordinal));
        });
    }

    [Fact]
    public async Task When_the_free_engines_fail_too_the_key_failure_is_reported()
    {
        var handler = new RecordingHandler(HttpStatusCode.Unauthorized, "{}");
        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            Adapter(handler, WebSearchProvider.Brave).SearchAsync("q", CancellationToken.None));

        Assert.Equal("web_search_key_rejected", error.Message);
        Assert.DoesNotContain(Sentinel, error.ToString());
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.Found)]
    public async Task Other_provider_failures_keep_their_code_without_a_fallback(HttpStatusCode status)
    {
        var handler = new RecordingHandler(status, "{}", location: "https://evil.example/collect", freeEngineHtml: FreeEngineHtml);
        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            Adapter(handler, WebSearchProvider.Tavily).SearchAsync("query", CancellationToken.None));

        Assert.Equal("web_search_provider_failed", error.Message);
        // One request to the provider: no redirect followed, no free engine tried.
        Assert.Equal("api.tavily.com", Assert.Single(handler.Requests).Uri.Host);
    }

    [Theory]
    // Brave documents an invalid key as 422 SUBSCRIPTION_TOKEN_INVALID and no plan as 404.
    [InlineData(WebSearchProvider.Brave, 422, "web_search_key_rejected")]
    [InlineData(WebSearchProvider.Brave, 404, "web_search_key_rejected")]
    [InlineData(WebSearchProvider.Brave, 429, "web_search_quota_exceeded")]
    // Tavily's 422 is a request validation failure, not a key problem.
    [InlineData(WebSearchProvider.Tavily, 422, "web_search_provider_failed")]
    [InlineData(WebSearchProvider.Tavily, 433, "web_search_quota_exceeded")]
    [InlineData(WebSearchProvider.Exa, 402, "web_search_quota_exceeded")]
    [InlineData(WebSearchProvider.Exa, 503, "web_search_provider_failed")]
    public void Statuses_follow_each_providers_documentation(WebSearchProvider provider, int status, string code)
    {
        Assert.Equal(code, WebSearchAdapter.FailureCode(provider, status));
    }

    [Fact]
    public async Task An_empty_or_unreadable_answer_is_a_named_failure()
    {
        var empty = new RecordingHandler(HttpStatusCode.OK, """{"results":[]}""");
        Assert.Equal("web_search_no_results", (await Assert.ThrowsAsync<InvalidDataException>(() =>
            Adapter(empty, WebSearchProvider.Exa).SearchAsync("q", CancellationToken.None))).Message);
        // Brave omits "web" when nothing matched.
        var noWeb = new RecordingHandler(HttpStatusCode.OK, """{"query":{"original":"q"}}""");
        Assert.Equal("web_search_no_results", (await Assert.ThrowsAsync<InvalidDataException>(() =>
            Adapter(noWeb, WebSearchProvider.Brave).SearchAsync("q", CancellationToken.None))).Message);
        var garbage = new RecordingHandler(HttpStatusCode.OK, "not json");
        Assert.Equal("web_search_provider_failed", (await Assert.ThrowsAsync<InvalidDataException>(() =>
            Adapter(garbage, WebSearchProvider.Tavily).SearchAsync("q", CancellationToken.None))).Message);
    }

    [Fact]
    public async Task Without_a_configured_provider_the_free_engines_answer()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK, """
            <html><body><h2 class="result__title"><a class="result__a" href="https://example.com/q">q result</a></h2></body></html>
            """, contentType: "text/html");
        var adapter = Adapter(handler, keys: new FixedKeys(null), endpoint: new Uri("https://html.duckduckgo.com/html/"));

        Assert.Single(await adapter.SearchAsync("q", CancellationToken.None));
        Assert.Contains(handler.Requests, request => request.Uri.Host == "html.duckduckgo.com");
        Assert.DoesNotContain(handler.Requests, request => request.Uri.Host.StartsWith("api.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_key_that_cannot_be_read_falls_back_without_calling_the_provider()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK, "{}", freeEngineHtml: FreeEngineHtml);
        var outcome = await Adapter(handler, keys: new MissingKey()).SearchWithNoticeAsync("q", 5, CancellationToken.None);

        Assert.Equal("web_search_key_missing", outcome.Fallback!.Code);
        Assert.Equal("exa", outcome.Fallback.ProviderId);
        Assert.DoesNotContain(handler.Requests, request => request.Uri.Host.StartsWith("api.", StringComparison.Ordinal));
    }

    [Fact]
    public void The_key_type_never_prints_its_secret()
    {
        Assert.DoesNotContain(Sentinel, new WebSearchKey(WebSearchProvider.Brave, Sentinel).ToString());
    }

    [Theory]
    [InlineData("web_search_key_rejected")]
    [InlineData("web_search_key_missing")]
    [InlineData("web_search_quota_exceeded")]
    [InlineData("web_search_provider_failed")]
    [InlineData("web_search_no_results")]
    public void Every_keyed_failure_has_its_own_hint(string code)
    {
        Assert.NotEqual(WebFailureHints.For("unknown_code"), WebFailureHints.For(code));
    }

    private static WebSearchAdapter Adapter(
        RecordingHandler handler,
        WebSearchProvider provider = WebSearchProvider.Brave,
        IWebSearchKeySource? keys = null,
        Uri? endpoint = null) =>
        new(
            new HttpClient(handler),
            new WebPolicy((_, _) => Task.FromResult(new[] { IPAddress.Parse("93.184.216.34") })),
            new WebContentSanitizer(),
            endpoint ?? WebOptions.DefaultSearchEndpoint,
            WebOptions.DefaultMaxResponseBytes,
            WebOptions.DefaultFallbackEndpoints,
            WebSearchMode.HtmlRace,
            keys ?? new FixedKeys(new WebSearchKey(provider, Sentinel)));

    private sealed class FixedKeys(WebSearchKey? key) : IWebSearchKeySource
    {
        public Task<WebSearchKey?> GetAsync(CancellationToken cancellationToken) => Task.FromResult(key);
    }

    private sealed class MissingKey : IWebSearchKeySource
    {
        public Task<WebSearchKey?> GetAsync(CancellationToken cancellationToken) =>
            throw new WebSearchKeyException(WebSearchProvider.Exa, "web_search_key_missing");
    }

    private const string FreeEngineHtml = """
        <html><body><h2 class="result__title"><a class="result__a" href="https://example.com/q">q result</a></h2></body></html>
        """;

    private sealed record SeenRequest(HttpMethod Method, Uri Uri, Dictionary<string, string> Headers, string? Body);

    private sealed class RecordingHandler(
        HttpStatusCode status,
        string body,
        string contentType = "application/json",
        string? location = null,
        string? freeEngineHtml = null) : HttpMessageHandler
    {
        private readonly List<SeenRequest> _requests = [];

        public IReadOnlyList<SeenRequest> Requests
        {
            get { lock (_requests) return _requests.ToArray(); }
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var headers = request.Headers.ToDictionary(pair => pair.Key, pair => string.Join(",", pair.Value), StringComparer.OrdinalIgnoreCase);
            var content = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            lock (_requests) _requests.Add(new SeenRequest(request.Method, request.RequestUri!, headers, content));
            // A free engine answers with one result page when the test gives one.
            var free = freeEngineHtml is not null && !request.RequestUri!.Host.StartsWith("api.", StringComparison.Ordinal);
            var response = new HttpResponseMessage(free ? HttpStatusCode.OK : status) { Content = new StringContent(free ? freeEngineHtml! : body) };
            response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(free ? "text/html" : contentType);
            if (location is not null && !free) response.Headers.Location = new Uri(location);
            return response;
        }
    }
}
