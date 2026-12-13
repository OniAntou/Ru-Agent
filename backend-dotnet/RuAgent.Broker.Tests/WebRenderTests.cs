using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using RuAgent.Broker.Tests.Browser;
using RuAgent.Broker.Tools.Web;
using RuAgent.Broker.Tests.Support;
using Xunit;

namespace RuAgent.Broker.Tests;

/// <summary>web_fetch running a script-only page in a headless browser held to its own boundary.</summary>
[Collection(RealBrowserCollection.Name)]
public sealed class WebRenderTests
{
    private const string Shell = "<html><head><title>App</title></head><body><div id='root'></div><script>boot()</script></body></html>";

    [Fact]
    public async Task A_script_only_page_is_rendered_once_and_marked()
    {
        var renderer = new FakeRenderer(new RenderedPage(new Uri("https://example.com/app"),
            "<html><head><title>App</title></head><body><main><p>Rendered text</p></main></body></html>"));
        var result = await Fetch(Shell, renderer).FetchAsync(new Uri("https://example.com/app"), CancellationToken.None);

        Assert.True(result.Rendered);
        Assert.Contains("Rendered text", result.SanitizedText);
        Assert.Equal(1, renderer.Calls);
    }

    [Fact]
    public async Task A_page_that_cannot_be_rendered_keeps_its_original_failure()
    {
        var renderer = new FakeRenderer(null);
        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            Fetch(Shell, renderer).FetchAsync(new Uri("https://example.com/app"), CancellationToken.None));
        Assert.Equal("web_content_empty", error.Message);
        Assert.Equal(1, renderer.Calls);
    }

    [Fact]
    public async Task A_page_with_text_is_never_rendered()
    {
        var renderer = new FakeRenderer(null);
        var result = await Fetch("<html><body><p>Plain text</p></body></html>", renderer)
            .FetchAsync(new Uri("https://example.com/"), CancellationToken.None);
        Assert.False(result.Rendered);
        Assert.Equal(0, renderer.Calls);
    }

    [Fact]
    public async Task A_render_that_ends_on_a_private_address_is_refused()
    {
        var renderer = new FakeRenderer(new RenderedPage(new Uri("http://192.168.1.1/admin"), "<p>router</p>"));
        var policy = new WebPolicy((host, _) => Task.FromResult(new[]
        {
            IPAddress.Parse(host == "example.com" ? "93.184.216.34" : "192.168.1.1"),
        }));
        using var http = new HttpClient(new Handler(Shell));
        var adapter = new WebFetchAdapter(http, policy, new WebContentSanitizer(), renderer: renderer);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            adapter.FetchAsync(new Uri("https://example.com/app"), CancellationToken.None));
    }

    [Theory]
    [InlineData("CONNECT localhost:443 HTTP/1.1\r\nHost: localhost:443\r\n\r\n")]
    [InlineData("CONNECT example.com:8443 HTTP/1.1\r\nHost: example.com:8443\r\n\r\n")]
    [InlineData("GET http://127.0.0.1/secret HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n")]
    [InlineData("GET http://router.lan/ HTTP/1.1\r\nHost: router.lan\r\n\r\n")]
    [InlineData("GET /relative HTTP/1.1\r\nHost: example.com\r\n\r\n")]
    [InlineData("GET ftp://example.com/ HTTP/1.1\r\n\r\n")]
    public async Task The_proxy_refuses_private_hosts_other_ports_and_malformed_requests(string request)
    {
        // Every name resolves to a private address, as a rebinding DNS answer would.
        await using var proxy = new WebRenderProxy(1024 * 1024, (_, _) => Task.FromResult(new[] { IPAddress.Parse("10.0.0.5") }));
        proxy.Start();

        var answer = await SendRawAsync(proxy.Port, request);

        Assert.StartsWith("HTTP/1.1 403", answer);
        Assert.Equal(1, proxy.Refused);
    }

    [Fact]
    public async Task Only_the_proxy_answers_its_probe_and_only_with_its_nonce()
    {
        await using var proxy = new WebRenderProxy(1024, (_, _, _) => throw new UnauthorizedAccessException("web_private_host"));
        proxy.Start();

        var right = await SendRawAsync(proxy.Port, $"GET {proxy.ProbeUrl} HTTP/1.1\r\nHost: {WebRenderProxy.ProbeHost}\r\n\r\n");
        var wrong = await SendRawAsync(proxy.Port, $"GET http://{WebRenderProxy.ProbeHost}/guess HTTP/1.1\r\nHost: {WebRenderProxy.ProbeHost}\r\n\r\n");

        Assert.EndsWith("\r\n\r\n" + proxy.Nonce, right);
        Assert.EndsWith("\r\n\r\n", wrong);
        Assert.Equal(0, proxy.Refused);
    }

    [Fact]
    public async Task The_proxy_tunnels_connect_and_rewrites_plain_requests_for_the_origin()
    {
        await using var origin = new TinyServer("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok");
        var asked = new List<(string Host, int Port)>();
        await using var proxy = new WebRenderProxy(1024 * 1024, async (host, port, cancellationToken) =>
        {
            lock (asked) asked.Add((host, port));
            var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, origin.Port, cancellationToken);
            return client.GetStream();
        });
        proxy.Start();

        var plain = await SendRawAsync(proxy.Port,
            "GET http://example.com/path?q=1 HTTP/1.1\r\nHost: example.com\r\nProxy-Connection: keep-alive\r\n\r\n");

        Assert.EndsWith("ok", plain);
        Assert.Contains(("example.com", 80), asked);
        var seen = Assert.Single(origin.Requests);
        Assert.StartsWith("GET /path?q=1 HTTP/1.1\r\n", seen);
        Assert.DoesNotContain("Proxy-Connection", seen);
        Assert.Contains("Connection: close", seen);
    }

    [Fact]
    public async Task The_proxy_stops_a_page_that_downloads_past_its_bound()
    {
        await using var origin = new TinyServer("HTTP/1.1 200 OK\r\nConnection: close\r\n\r\n" + new string('x', 64 * 1024));
        await using var proxy = new WebRenderProxy(1024, async (_, _, cancellationToken) =>
        {
            var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, origin.Port, cancellationToken);
            return client.GetStream();
        });
        proxy.Start();

        var answer = await SendRawAsync(proxy.Port, "GET http://example.com/big HTTP/1.1\r\nHost: example.com\r\n\r\n");

        Assert.True(proxy.OverBudget);
        Assert.True(answer.Length < 64 * 1024);
    }

    [BrowserFact]
    public async Task The_rendered_page_runs_its_scripts_and_cannot_reach_this_machine()
    {
        await using var secret = new TinyServer("HTTP/1.1 200 OK\r\nContent-Length: 6\r\nConnection: close\r\n\r\nsecret");
        var page = $$"""
            <html><head><title>Shell</title></head><body><div id="root"></div>
            <script>
              document.getElementById('root').textContent = 'Rendered by script for Ru';
              fetch('http://127.0.0.1:{{secret.Port}}/steal').catch(() => {});
            </script></body></html>
            """;
        await using var site = new TinyServer("HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nContent-Length: "
            + Encoding.UTF8.GetByteCount(page) + "\r\nConnection: close\r\n\r\n" + page);
        // Only the page's own host is reachable, standing in for the public internet.
        var renderer = new ChromiumWebPageRenderer(null, bound => new WebRenderProxy(bound, async (host, port, cancellationToken) =>
        {
            if (host != "page.test") throw new UnauthorizedAccessException("web_private_host");
            var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, site.Port, cancellationToken);
            return client.GetStream();
        }));

        var rendered = await renderer.RenderAsync(new Uri("http://page.test/"), 1024 * 1024, CancellationToken.None);

        Assert.NotNull(rendered);
        Assert.Contains("Rendered by script for Ru", rendered.Html);
        await Task.Delay(500);
        Assert.Empty(secret.Requests);
    }

    [BrowserFact]
    public async Task Loopback_is_sent_to_the_proxy_instead_of_straight_out()
    {
        // Chromium sends loopback directly unless its implicit bypass is removed; the proxy
        // must see the request, and the server on this machine must not.
        await using var local = new TinyServer("HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nContent-Length: 12\r\nConnection: close\r\n\r\n<p>local</p>");
        WebRenderProxy? proxy = null;
        var renderer = new ChromiumWebPageRenderer(null, bound => proxy = new WebRenderProxy(bound,
            (_, _, _) => throw new UnauthorizedAccessException("web_private_host")));

        Assert.Null(await renderer.RenderAsync(new Uri($"http://127.0.0.1:{local.Port}/"), 1024 * 1024, CancellationToken.None));
        Assert.Empty(local.Requests);
        // The proxy refused it (its port is neither 80 nor 443), so it did go to the proxy.
        Assert.True(proxy!.Refused > 0);
    }

    [BrowserFact]
    public async Task A_page_on_this_machine_is_never_rendered()
    {
        await using var local = new TinyServer("HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nContent-Length: 11\r\nConnection: close\r\n\r\n<p>local</p>");
        var rendered = await new ChromiumWebPageRenderer().RenderAsync(
            new Uri($"http://127.0.0.1:{local.Port}/"), 1024 * 1024, CancellationToken.None);

        Assert.Null(rendered);
        Assert.Empty(local.Requests);
    }

    private static WebFetchAdapter Fetch(string html, IWebPageRenderer renderer) =>
        new(new HttpClient(new Handler(html)),
            new WebPolicy((_, _) => Task.FromResult(new[] { IPAddress.Parse("93.184.216.34") })),
            new WebContentSanitizer(),
            renderer: renderer);

    private static async Task<string> SendRawAsync(int port, string request)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port);
        var stream = client.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes(request));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var buffer = new MemoryStream();
        var chunk = new byte[8192];
        try
        {
            int read;
            while ((read = await stream.ReadAsync(chunk, timeout.Token)) > 0) buffer.Write(chunk, 0, read);
        }
        catch (IOException) { }
        return Encoding.ASCII.GetString(buffer.ToArray());
    }

    private sealed class FakeRenderer(RenderedPage? page) : IWebPageRenderer
    {
        public int Calls;

        public Task<RenderedPage?> RenderAsync(Uri url, int maxResponseBytes, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult(page);
        }
    }

    private sealed class Handler(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
            response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/html");
            return Task.FromResult(response);
        }
    }

    /// <summary>A loopback server that records each request head and answers every one the same way.</summary>
    private sealed class TinyServer : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly List<string> _requests = [];
        private readonly Task _loop;

        public TinyServer(string response)
        {
            _listener.Start();
            _loop = ServeAsync(Encoding.UTF8.GetBytes(response));
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public IReadOnlyList<string> Requests
        {
            get { lock (_requests) return _requests.ToArray(); }
        }

        private async Task ServeAsync(byte[] response)
        {
            while (!_stop.IsCancellationRequested)
            {
                TcpClient client;
                try { client = await _listener.AcceptTcpClientAsync(_stop.Token); }
                catch (Exception) { return; }
                _ = Task.Run(async () =>
                {
                    using (client)
                    {
                        try
                        {
                            var stream = client.GetStream();
                            var (head, _) = await WebRenderProxy.ReadHeadAsync(stream, _stop.Token);
                            if (head is null) return;
                            lock (_requests) _requests.Add(head);
                            await stream.WriteAsync(response, _stop.Token);
                        }
                        catch (Exception error) when (error is IOException or SocketException or OperationCanceledException) { }
                    }
                });
            }
        }

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            _listener.Stop();
            try { await _loop; } catch (Exception) { }
            _stop.Dispose();
        }
    }
}
