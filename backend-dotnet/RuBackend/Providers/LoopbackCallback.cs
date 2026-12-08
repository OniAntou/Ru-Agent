using System.Net;
using System.Net.Sockets;
using System.Text;

namespace RuBackend.Providers;

/// <summary>The query the browser brought back to the redirect URI.</summary>
internal sealed record LoopbackRedirect(IReadOnlyDictionary<string, string> Query);

/// <summary>
/// The one-shot loopback listener that receives a browser sign-in's redirect. It binds
/// 127.0.0.1 only, answers only its own callback path, reads a bounded request line, and
/// stops after the first callback or when its token is canceled. A raw socket is used
/// because http.sys would need a URL reservation for a 127.0.0.1 prefix. The host in the
/// redirect URI is the provider's choice: ChatGPT refuses <c>localhost</c>, OpenRouter
/// documents only <c>localhost</c>.
/// </summary>
internal sealed class LoopbackCallback : IDisposable
{
    private const int MaximumRequestBytes = 16 * 1024;
    private readonly TcpListener _listener;

    private LoopbackCallback(TcpListener listener, string redirectHost, string path)
    {
        _listener = listener;
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        RedirectUri = new Uri($"http://{redirectHost}:{port}{path}");
    }

    public Uri RedirectUri { get; }

    /// <summary>Binds the preferred port, or any free loopback port when it is taken.</summary>
    public static LoopbackCallback Start(string redirectHost, string path, int preferredPort = 0)
    {
        foreach (var port in new[] { preferredPort, 0 }.Distinct())
        {
            var listener = new TcpListener(IPAddress.Loopback, port);
            try
            {
                listener.Server.ExclusiveAddressUse = true;
                listener.Start(4);
                return new LoopbackCallback(listener, redirectHost, path);
            }
            catch (SocketException) when (port != 0)
            {
                listener.Stop();
            }
        }

        throw new InvalidOperationException("No loopback port is available.");
    }

    /// <summary>
    /// Waits for the browser to arrive at the callback path; other paths get 404. The
    /// accepted callback's connection stays open while <paramref name="finish"/> runs, so
    /// the page the browser shows is the real outcome of the sign-in, not just its arrival.
    /// </summary>
    public async Task<T> WaitAsync<T>(
        Func<LoopbackRedirect, bool> accepted,
        Func<LoopbackRedirect, Task<(T Result, bool Ok, string Page)>> finish,
        CancellationToken ct)
    {
        while (true)
        {
            using var client = await _listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            NetworkStream stream;
            LoopbackRedirect callback;
            using (var connection = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                connection.CancelAfter(TimeSpan.FromSeconds(10));
                try
                {
                    stream = client.GetStream();
                    var target = await ReadRequestTargetAsync(stream, connection.Token).ConfigureAwait(false);
                    if (target is null || !Uri.TryCreate(new Uri("http://127.0.0.1"), target, out var uri)
                        || uri.AbsolutePath != RedirectUri.AbsolutePath)
                    {
                        await RespondAsync(stream, HttpStatusCode.NotFound, "Not found.", connection.Token).ConfigureAwait(false);
                        continue;
                    }

                    callback = new LoopbackRedirect(ParseQuery(uri.Query));
                    if (!accepted(callback))
                    {
                        await RespondAsync(stream, HttpStatusCode.BadRequest,
                            "This sign-in link is not the one Ru started. Return to Ru and try again.", connection.Token)
                            .ConfigureAwait(false);
                        continue;
                    }
                }
                catch (Exception error) when (error is IOException or SocketException
                    || (error is OperationCanceledException && !ct.IsCancellationRequested))
                {
                    // One broken or slow browser connection does not end the sign-in.
                    continue;
                }
            }

            var (result, ok, page) = await finish(callback).ConfigureAwait(false);
            using var reply = CancellationTokenSource.CreateLinkedTokenSource(ct);
            reply.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                await RespondAsync(stream, ok ? HttpStatusCode.OK : HttpStatusCode.BadRequest, page, reply.Token)
                    .ConfigureAwait(false);
            }
            catch (Exception error) when (error is IOException or SocketException or OperationCanceledException)
            {
                // The browser left; the outcome is already recorded for Ru's own surfaces.
            }

            return result;
        }
    }

    public void Dispose() => _listener.Stop();

    private static async Task<string?> ReadRequestTargetAsync(NetworkStream stream, CancellationToken ct)
    {
        var buffer = new byte[MaximumRequestBytes];
        var used = 0;
        while (used < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(used), ct).ConfigureAwait(false);
            if (read == 0) break;
            used += read;
            if (buffer.AsSpan(0, used).IndexOf("\r\n\r\n"u8) >= 0) break;
        }

        var text = Encoding.ASCII.GetString(buffer, 0, used);
        var lineEnd = text.IndexOf("\r\n", StringComparison.Ordinal);
        if (lineEnd <= 0) return null;
        var parts = text[..lineEnd].Split(' ');
        return parts.Length == 3 && parts[0] == "GET" && parts[1].StartsWith('/') ? parts[1] : null;
    }

    private static async Task RespondAsync(NetworkStream stream, HttpStatusCode status, string message, CancellationToken ct)
    {
        var body = "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>Ru</title></head>"
            + "<body style=\"font-family:system-ui,sans-serif;margin:3rem\"><p>"
            + WebUtility.HtmlEncode(message) + "</p></body></html>";
        var bytes = Encoding.UTF8.GetBytes(body);
        var head = $"HTTP/1.1 {(int)status} {status}\r\nContent-Type: text/html; charset=utf-8\r\n"
            + $"Content-Length: {bytes.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), ct).ConfigureAwait(false);
        await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Take(32))
        {
            var separator = pair.IndexOf('=');
            var key = Uri.UnescapeDataString((separator < 0 ? pair : pair[..separator]).Replace('+', ' '));
            var value = separator < 0 ? string.Empty : Uri.UnescapeDataString(pair[(separator + 1)..].Replace('+', ' '));
            result.TryAdd(key, value);
        }

        return result;
    }
}
