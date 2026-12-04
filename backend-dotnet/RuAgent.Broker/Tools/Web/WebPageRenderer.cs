using System.Text.Json.Nodes;
using RuAgent.Broker.Tools.Browser;

namespace RuAgent.Broker.Tools.Web;

/// <summary>A page after its scripts ran: the address it ended on and its HTML.</summary>
public sealed record RenderedPage(Uri FinalUrl, string Html);

/// <summary>
/// Runs a page's scripts for web_fetch when its HTML alone has no readable text. Null means
/// the page could not be rendered (no Chromium browser, a navigation error, a timeout or a
/// page over the download bound) and the caller keeps its original failure.
/// </summary>
public interface IWebPageRenderer
{
    Task<RenderedPage?> RenderAsync(Uri url, int maxResponseBytes, CancellationToken cancellationToken);
}

/// <summary>
/// A throwaway headless Chromium per render, with an ephemeral profile (no cookies, no
/// sign-ins), downloads denied, and every connection forced through
/// <see cref="WebRenderProxy"/>, which holds the page's own requests to web_fetch's network
/// boundary. Renders run one at a time.
/// </summary>
public sealed class ChromiumWebPageRenderer : IWebPageRenderer
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan RenderBudget = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(400);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly string? _executable;
    private readonly Func<long, WebRenderProxy> _proxy;

    public ChromiumWebPageRenderer(string? executable = null)
        : this(executable, bound => new WebRenderProxy(bound))
    {
    }

    /// <summary>Tests only: a proxy whose connections they choose.</summary>
    internal ChromiumWebPageRenderer(string? executable, Func<long, WebRenderProxy> proxy)
    {
        _executable = executable;
        _proxy = proxy;
    }

    public async Task<RenderedPage?> RenderAsync(Uri url, int maxResponseBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (url.Scheme is not ("http" or "https")) return null;
        var executable = BrowserExecutableDiscovery.FindChromiumExecutable(_executable);
        if (executable is null) return null;

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            budget.CancelAfter(RenderBudget);
            // Scripts, styles and fonts count against the bound too, so the page gets a few
            // times the HTML bound before the render is discarded.
            await using var proxy = _proxy(4L * maxResponseBytes);
            proxy.Start();
            try
            {
                return await RenderCoreAsync(executable, proxy, url, maxResponseBytes, budget.Token).ConfigureAwait(false);
            }
            catch (Exception error) when (error is BrowserEngineException
                || (error is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                return null;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    internal static IReadOnlyList<string> ProxyArguments(int port) =>
    [
        "--proxy-server=http://127.0.0.1:" + port,
        // Chromium sends loopback straight out unless told otherwise; this removes that
        // exception so a page cannot reach the machine it runs on.
        "--proxy-bypass-list=<-loopback>",
        "--disable-quic",
        "--force-webrtc-ip-handling-policy=disable_non_proxied_udp",
        "--blink-settings=imagesEnabled=false",
        "--mute-audio",
    ];

    private static async Task<RenderedPage?> RenderCoreAsync(
        string executable,
        WebRenderProxy proxy,
        Uri url,
        int maxResponseBytes,
        CancellationToken cancellationToken)
    {
        await using var browser = await CdpBrowserProcess.StartAsync(
            executable, headless: true, persistentProfile: false, cancellationToken, ProxyArguments(proxy.Port)).ConfigureAwait(false);
        await using var connection = await CdpConnection.ConnectAsync(browser.WebSocketUri, cancellationToken).ConfigureAwait(false);
        try
        {
            await connection.SendAsync("Browser.setDownloadBehavior", new JsonObject { ["behavior"] = "deny" },
                sessionId: null, RequestTimeout, cancellationToken).ConfigureAwait(false);
            var created = await connection.SendAsync("Target.createTarget", new JsonObject { ["url"] = "about:blank" },
                sessionId: null, RequestTimeout, cancellationToken).ConfigureAwait(false);
            var attached = await connection.SendAsync("Target.attachToTarget",
                new JsonObject { ["targetId"] = Text(created, "targetId"), ["flatten"] = true },
                sessionId: null, RequestTimeout, cancellationToken).ConfigureAwait(false);
            var session = Text(attached, "sessionId");
            // A proxy policy set for the whole machine overrides --proxy-server. Then the page
            // would reach the network directly, so nothing is rendered unless the probe that
            // only this proxy answers comes back.
            if (!await ReachesProxyAsync(connection, session, proxy, cancellationToken).ConfigureAwait(false)) return null;
            var navigated = await connection.SendAsync("Page.navigate", new JsonObject { ["url"] = url.AbsoluteUri },
                session, RequestTimeout, cancellationToken).ConfigureAwait(false);
            if (navigated["errorText"] is JsonValue) return null;

            await WaitForSettledTextAsync(connection, session, proxy, cancellationToken).ConfigureAwait(false);
            if (proxy.OverBudget) return null;
            var location = await EvaluateAsync(connection, session, "location.href", cancellationToken).ConfigureAwait(false);
            if (!Uri.TryCreate(location, UriKind.Absolute, out var finalUrl) || finalUrl.Scheme is not ("http" or "https"))
                return null;
            var html = await EvaluateAsync(connection, session,
                $"(() => {{ const h = document.documentElement ? document.documentElement.outerHTML : ''; return h.length > {maxResponseBytes} ? null : h; }})()",
                cancellationToken).ConfigureAwait(false);
            return html is null ? null : new RenderedPage(finalUrl, html);
        }
        finally
        {
            try
            {
                await connection.SendAsync("Browser.close", null, sessionId: null, TimeSpan.FromSeconds(3), CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (BrowserEngineException)
            {
                // The browser closes the connection as it exits; disposal kills what is left.
            }
        }
    }

    private static async Task<bool> ReachesProxyAsync(CdpConnection connection, string session, WebRenderProxy proxy, CancellationToken cancellationToken)
    {
        var probe = await connection.SendAsync("Page.navigate", new JsonObject { ["url"] = proxy.ProbeUrl.AbsoluteUri },
            session, RequestTimeout, cancellationToken).ConfigureAwait(false);
        if (probe["errorText"] is JsonValue) return false;
        for (var attempt = 0; attempt < 25; attempt++)
        {
            var text = await EvaluateAsync(connection, session,
                "document.readyState === 'complete' && document.body ? document.body.innerText : ''", cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(text)) return text.Trim() == proxy.Nonce;
            await Task.Delay(PollInterval / 4, cancellationToken).ConfigureAwait(false);
        }

        return false;
    }

    /// <summary>
    /// Waits for the load to complete and the visible text to stop growing. A page that
    /// stays empty after loading, or downloads past its bound, ends the wait early instead
    /// of holding the one render slot for the whole budget.
    /// </summary>
    private static async Task WaitForSettledTextAsync(CdpConnection connection, string session, WebRenderProxy proxy, CancellationToken cancellationToken)
    {
        var lastLength = -1;
        var stableReads = 0;
        var emptyReads = 0;
        while (!proxy.OverBudget)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string? state = null;
            try
            {
                state = await EvaluateAsync(connection, session,
                    "document.readyState + ':' + (document.body ? document.body.innerText.length : 0)", cancellationToken).ConfigureAwait(false);
            }
            catch (BrowserEngineException error) when (error.Code is not "browser_timeout" and not "browser_closed")
            {
                // A navigation replaced the execution context; the next poll reads the new one.
            }

            if (state is not null && state.Split(':') is [var ready, var lengthText] && int.TryParse(lengthText, out var length))
            {
                stableReads = ready == "complete" && length > 0 && length == lastLength ? stableReads + 1 : 0;
                emptyReads = ready == "complete" && length == 0 ? emptyReads + 1 : 0;
                // About three seconds after load with no text at all: the scripts showed nothing.
                if (stableReads >= 2 || emptyReads >= 8) return;
                lastLength = length;
            }

            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<string?> EvaluateAsync(CdpConnection connection, string session, string expression, CancellationToken cancellationToken)
    {
        var result = await connection.SendAsync("Runtime.evaluate",
            new JsonObject { ["expression"] = expression, ["returnByValue"] = true },
            session, RequestTimeout, cancellationToken).ConfigureAwait(false);
        if (result["exceptionDetails"] is not null) return null;
        return result["result"] is JsonObject value && value["value"] is JsonValue text && text.TryGetValue<string>(out var s) ? s : null;
    }

    private static string Text(JsonObject result, string field) =>
        result[field] is JsonValue value && value.TryGetValue<string>(out var text)
            ? text
            : throw new BrowserEngineException("browser_cdp_error", $"The browser's answer has no {field}.");
}
