using System.Net;
using System.Text.Json.Nodes;
using RuAgent.Broker.Configuration;
using RuAgent.Broker.Tools;
using RuAgent.Protocol;
using Xunit;

namespace RuAgent.Broker.Tests;

public sealed partial class WebExecutorTests
{
    [Theory]
    [InlineData(403, "refuses automated clients")]
    [InlineData(404, "does not exist")]
    [InlineData(429, "rate limiting")]
    public async Task Http_failures_report_status_instead_of_generic_adapter_error(int status, string hint)
    {
        using var fixture = SessionFixture.Create();
        fixture.Session.Open("web-session", new HashSet<string>([RuAgent.Broker.Policy.ToolScope.WebFetch]));
        using var http = new HttpClient(new StatusHandler(status));
        using var service = new ToolExecutionService(fixture.Session, fixture.Root,
            webOptions: new WebOptions(true), webHttpClient: http);
        var result = await service.ExecuteAuthenticatedV2Async(Envelope("failed-page", "web_fetch",
            new JsonObject { ["url"] = "https://93.184.216.34/page" }), default);
        Assert.Equal(ToolResultStatuses.Failed, result.Status);
        Assert.Equal("web_http_" + status, result.ErrorCode);
        Assert.Contains(hint, result.SafeSummary);
    }

    [Fact]
    public async Task Unreadable_search_results_tell_the_model_to_rephrase_instead_of_a_generic_rejection()
    {
        using var fixture = SessionFixture.Create();
        fixture.Session.Open("web-session", new HashSet<string>([RuAgent.Broker.Policy.ToolScope.WebSearch]));
        // A configured JSON backend keeps the engine race (and its DNS lookups) out of the test.
        using var http = new HttpClient(new JsonBodyHandler("{\"results\":[]}"));
        using var service = new ToolExecutionService(fixture.Session, fixture.Root,
            webOptions: new WebOptions(true, new Uri("https://93.184.216.34/search"), searchMode: WebSearchMode.ConfiguredJson),
            webHttpClient: http);
        var result = await service.ExecuteAuthenticatedV2Async(Envelope("search", "web_search",
            new JsonObject { ["query"] = "gold price" }), default);
        Assert.Equal("web_search_parse_failed", result.ErrorCode);
        Assert.Contains("shorter keyword query", result.SafeSummary);
    }

    [Fact]
    public async Task A_search_whose_key_failed_tells_the_model_to_tell_the_user()
    {
        using var fixture = SessionFixture.Create();
        fixture.Session.Open("web-session", new HashSet<string>([RuAgent.Broker.Policy.ToolScope.WebSearch]));
        var handler = new JsonBodyHandler("{\"results\":[{\"title\":\"Gold\",\"url\":\"https://93.184.216.34/gold\",\"snippet\":\"gold price\"}]}");
        using var http = new HttpClient(handler);
        // A configured JSON backend stands in for the free engines and keeps DNS out of the test.
        using var service = new ToolExecutionService(fixture.Session, fixture.Root,
            webOptions: new WebOptions(true, new Uri("https://93.184.216.34/search"), searchMode: WebSearchMode.ConfiguredJson),
            webHttpClient: http, webSearchKeys: new MissingSearchKey());
        var result = await service.ExecuteAuthenticatedV2Async(Envelope("search", "web_search",
            new JsonObject { ["query"] = "gold price" }), default);
        Assert.Equal(ToolResultStatuses.Succeeded, result.Status);
        var fallback = result.Output["fallback"]!.AsObject();
        Assert.Equal("brave", fallback["provider"]!.GetValue<string>());
        Assert.Equal("web_search_key_missing", fallback["code"]!.GetValue<string>());
        Assert.Contains("free engines", fallback["notice"]!.GetValue<string>());
        Assert.Contains("Tell the user", fallback["note"]!.GetValue<string>());
        Assert.Single(result.Output["citations"]!.AsArray());
    }

    [Fact]
    public async Task A_rendered_page_says_so_in_its_result()
    {
        using var fixture = SessionFixture.Create();
        fixture.Session.Open("web-session", new HashSet<string>([RuAgent.Broker.Policy.ToolScope.WebFetch]));
        using var http = new HttpClient(new HtmlBodyHandler("<html><body><script>boot()</script></body></html>"));
        using var service = new ToolExecutionService(fixture.Session, fixture.Root,
            webOptions: new WebOptions(true), webHttpClient: http, webPageRenderer: new FixedRenderer());
        var result = await service.ExecuteAuthenticatedV2Async(Envelope("render", "web_fetch",
            new JsonObject { ["url"] = "https://93.184.216.34/app" }), default);
        Assert.Equal(ToolResultStatuses.Succeeded, result.Status);
        Assert.True(result.Output["rendered"]!.GetValue<bool>());
        Assert.Contains("Shown by script", result.Output["content"]!.GetValue<string>());
    }

    private sealed class MissingSearchKey : RuAgent.Broker.Tools.Web.IWebSearchKeySource
    {
        public Task<RuAgent.Broker.Tools.Web.WebSearchKey?> GetAsync(CancellationToken cancellationToken) =>
            throw new RuAgent.Broker.Tools.Web.WebSearchKeyException(RuAgent.Broker.Tools.Web.WebSearchProvider.Brave, "web_search_key_missing");
    }

    private sealed class FixedRenderer : RuAgent.Broker.Tools.Web.IWebPageRenderer
    {
        public Task<RuAgent.Broker.Tools.Web.RenderedPage?> RenderAsync(Uri url, int maxResponseBytes, CancellationToken cancellationToken) =>
            Task.FromResult<RuAgent.Broker.Tools.Web.RenderedPage?>(new(url, "<html><body><main><p>Shown by script</p></main></body></html>"));
    }

    private sealed class HtmlBodyHandler(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, System.Text.Encoding.UTF8, "text/html") });
    }

    private sealed class JsonBodyHandler(string body) : HttpMessageHandler
    {
        public int Calls;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") });
        }
    }

    private sealed class StatusHandler(int status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage((HttpStatusCode)status));
    }
}
