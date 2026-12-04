using System.Net;
using System.Net.Sockets;
using System.Text;

namespace RuAgent.Broker.Tools.Web;

/// <summary>
/// The only way out for a page web_fetch renders in a headless browser. Page scripts make
/// requests web_fetch never would, so every connection the browser opens comes here and is
/// held to web_fetch's own boundary: ports 80 and 443 only, the host resolved here, and the
/// socket opened to an address that passed the private-range checks
/// (<see cref="WebConnectionPolicy.OpenValidatedConnectionAsync"/>), so DNS rebinding cannot
/// reach loopback or the LAN either. A refused connection gets 403 and nothing else.
/// </summary>
internal sealed class WebRenderProxy : IAsyncDisposable
{
    private const int MaxHeadBytes = 16 * 1024;
    private const int MaxConnections = 256;
    private static readonly byte[] Established = Encoding.ASCII.GetBytes("HTTP/1.1 200 Connection Established\r\n\r\n");
    private static readonly byte[] Forbidden = Encoding.ASCII.GetBytes("HTTP/1.1 403 Forbidden\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");

    /// <summary>
    /// A name that never resolves (RFC 2606). Only this proxy answers it, with
    /// <see cref="Nonce"/>; a browser that shows the nonce proves its traffic comes here,
    /// which a machine-wide proxy policy overriding the command line would break.
    /// </summary>
    internal const string ProbeHost = "ru-render-probe.invalid";

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly Func<string, int, CancellationToken, ValueTask<Stream>> _connect;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly long _maxDownloadBytes;
    private readonly List<Task> _connections = [];
    private Task? _acceptLoop;
    private long _downloaded;
    private int _opened;

    public WebRenderProxy(long maxDownloadBytes, Func<string, CancellationToken, Task<IPAddress[]>>? resolve = null)
        : this(maxDownloadBytes, Validated(resolve ?? ((host, cancellationToken) => Dns.GetHostAddressesAsync(host, cancellationToken))))
    {
    }

    /// <summary>Tests only: replaces the validated connection with their own.</summary>
    internal WebRenderProxy(long maxDownloadBytes, Func<string, int, CancellationToken, ValueTask<Stream>> connect)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxDownloadBytes, 1);
        _maxDownloadBytes = maxDownloadBytes;
        _connect = connect ?? throw new ArgumentNullException(nameof(connect));
    }

    private static Func<string, int, CancellationToken, ValueTask<Stream>> Validated(
        Func<string, CancellationToken, Task<IPAddress[]>> resolve) =>
        (host, port, cancellationToken) => WebConnectionPolicy.OpenValidatedConnectionAsync(resolve, host, port, cancellationToken);

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public string Nonce { get; } = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));

    public Uri ProbeUrl => new($"http://{ProbeHost}/{Nonce}");

    /// <summary>Connections refused because their target was private, a disallowed port or malformed.</summary>
    public int Refused => Volatile.Read(ref _refused);
    private int _refused;

    /// <summary>Whether the page downloaded more than the bound; the render is then discarded.</summary>
    public bool OverBudget => Interlocked.Read(ref _downloaded) > _maxDownloadBytes;

    public void Start()
    {
        _listener.Start();
        _acceptLoop = AcceptAsync(_lifetime.Token);
    }

    private async Task AcceptAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception error) when (error is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                return;
            }

            if (Interlocked.Increment(ref _opened) > MaxConnections)
            {
                client.Dispose();
                continue;
            }

            lock (_connections) _connections.Add(ServeAsync(client, cancellationToken));
        }
    }

    private async Task ServeAsync(TcpClient client, CancellationToken cancellationToken)
    {
        using (client)
        {
            var browser = client.GetStream();
            Stream? upstream = null;
            try
            {
                var (head, rest) = await ReadHeadAsync(browser, cancellationToken).ConfigureAwait(false);
                if (head is null) return;
                var requestLine = head[..head.IndexOf("\r\n", StringComparison.Ordinal)];
                var parts = requestLine.Split(' ');
                if (parts.Length != 3) { await RefuseAsync(browser).ConfigureAwait(false); return; }

                byte[]? forward;
                string host;
                int port;
                if (parts[0] == "CONNECT")
                {
                    if (!TrySplitAuthority(parts[1], out host, out port)) { await RefuseAsync(browser).ConfigureAwait(false); return; }
                    forward = null;
                }
                else if (Uri.TryCreate(parts[1], UriKind.Absolute, out var target) && target.Scheme == "http"
                    && string.IsNullOrEmpty(target.UserInfo))
                {
                    host = target.IdnHost;
                    port = target.Port;
                    if (host == ProbeHost)
                    {
                        await AnswerProbeAsync(browser, target, cancellationToken).ConfigureAwait(false);
                        return;
                    }
                    forward = Encoding.ASCII.GetBytes(OriginForm(head, parts, target));
                }
                else
                {
                    await RefuseAsync(browser).ConfigureAwait(false);
                    return;
                }

                if (port is not (80 or 443)) { await RefuseAsync(browser).ConfigureAwait(false); return; }
                try
                {
                    upstream = await _connect(host, port, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception error) when (error is UnauthorizedAccessException or HttpRequestException or SocketException)
                {
                    await RefuseAsync(browser).ConfigureAwait(false);
                    return;
                }

                if (forward is null) await browser.WriteAsync(Established, cancellationToken).ConfigureAwait(false);
                else await upstream.WriteAsync(forward, cancellationToken).ConfigureAwait(false);
                if (rest.Length > 0) await upstream.WriteAsync(rest, cancellationToken).ConfigureAwait(false);

                using var both = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                var up = PumpAsync(browser, upstream, counted: false, both.Token);
                var down = PumpAsync(upstream, browser, counted: true, both.Token);
                await Task.WhenAny(up, down).ConfigureAwait(false);
                both.Cancel();
                await Task.WhenAll(Observe(up), Observe(down)).ConfigureAwait(false);
            }
            catch (Exception error) when (error is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
            {
                // The browser or the site closed the connection; nothing to report.
            }
            finally
            {
                if (upstream is not null) await upstream.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private async Task PumpAsync(Stream from, Stream to, bool counted, CancellationToken cancellationToken)
    {
        var buffer = new byte[16 * 1024];
        while (true)
        {
            var read = await from.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0) return;
            if (counted && Interlocked.Add(ref _downloaded, read) > _maxDownloadBytes)
            {
                // Over the bound: stop every transfer; the render is discarded.
                await _lifetime.CancelAsync().ConfigureAwait(false);
                return;
            }

            await to.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task Observe(Task task)
    {
        try { await task.ConfigureAwait(false); }
        catch (Exception error) when (error is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
    }

    private async Task AnswerProbeAsync(Stream browser, Uri target, CancellationToken cancellationToken)
    {
        var body = target.AbsolutePath == "/" + Nonce ? Nonce : string.Empty;
        var answer = $"HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}";
        await browser.WriteAsync(Encoding.ASCII.GetBytes(answer), cancellationToken).ConfigureAwait(false);
    }

    private async Task RefuseAsync(Stream browser)
    {
        Interlocked.Increment(ref _refused);
        try { await browser.WriteAsync(Forbidden).ConfigureAwait(false); }
        catch (Exception error) when (error is IOException or SocketException or ObjectDisposedException) { }
    }

    /// <summary>Reads up to the blank line that ends the request head; null when the browser gave up first.</summary>
    internal static async Task<(string? Head, byte[] Remainder)> ReadHeadAsync(Stream stream, CancellationToken cancellationToken)
    {
        var buffer = new byte[MaxHeadBytes];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(length), cancellationToken).ConfigureAwait(false);
            if (read == 0) return (null, []);
            length += read;
            var end = buffer.AsSpan(0, length).IndexOf("\r\n\r\n"u8);
            if (end >= 0)
                return (Encoding.ASCII.GetString(buffer, 0, end + 4), buffer[(end + 4)..length]);
        }

        return (null, []);
    }

    internal static bool TrySplitAuthority(string authority, out string host, out int port)
    {
        host = string.Empty;
        port = 0;
        var colon = authority.LastIndexOf(':');
        if (colon <= 0 || !int.TryParse(authority[(colon + 1)..], System.Globalization.NumberStyles.None, null, out port))
            return false;
        host = authority[..colon].Trim('[', ']');
        return host.Length > 0 && Uri.CheckHostName(host) != UriHostNameType.Unknown;
    }

    /// <summary>
    /// Rewrites a proxy request for the origin: the path alone on the request line, the
    /// proxy's own headers dropped, and the connection closed after one response, so a
    /// browser that reuses the proxy connection for another host must open a new one and
    /// pass the checks again.
    /// </summary>
    internal static string OriginForm(string head, string[] requestLine, Uri target)
    {
        var builder = new StringBuilder();
        builder.Append(requestLine[0]).Append(' ').Append(target.PathAndQuery).Append(' ').Append(requestLine[2]).Append("\r\n");
        foreach (var line in head.Split("\r\n").Skip(1))
        {
            if (line.Length == 0) continue;
            var name = line.Split(':', 2)[0].Trim();
            if (name.Equals("Proxy-Connection", StringComparison.OrdinalIgnoreCase)
                || name.Equals("Proxy-Authorization", StringComparison.OrdinalIgnoreCase)
                || name.Equals("Connection", StringComparison.OrdinalIgnoreCase)
                || name.Equals("Keep-Alive", StringComparison.OrdinalIgnoreCase)) continue;
            builder.Append(line).Append("\r\n");
        }

        return builder.Append("Connection: close\r\n\r\n").ToString();
    }

    public async ValueTask DisposeAsync()
    {
        await _lifetime.CancelAsync().ConfigureAwait(false);
        _listener.Stop();
        if (_acceptLoop is not null) await Observe(_acceptLoop).ConfigureAwait(false);
        Task[] open;
        lock (_connections) open = _connections.ToArray();
        await Task.WhenAll(open.Select(Observe)).ConfigureAwait(false);
        _lifetime.Dispose();
    }
}
