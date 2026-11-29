using System.Net;
using System.Text;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

/// <summary>
/// The GUI reads a tool's stored image through the existing payload route. Tool images are
/// opaque payloads, so the envelope's content is plain base64; a data URL is still understood
/// because that is the shape the image routes use. Any failure reads as "no image", never as
/// an exception out of a row.
/// </summary>
public sealed class ToolImagePayloadReadTests
{
    private const string PayloadId = "payload_0123456789abcdef0123456789abcdef";
    private static readonly byte[] ImageBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0xFF];

    [Fact]
    public async Task An_opaque_payload_content_is_decoded_from_base64()
    {
        using var handler = new PayloadHandler(
            HttpStatusCode.OK,
            Envelope("opaque", "toolimage", Convert.ToBase64String(ImageBytes)));
        using var api = NewApi(handler);

        var bytes = await api.ReadPayloadBytesAsync("run_abc", PayloadId, CancellationToken.None);

        Assert.NotNull(bytes);
        Assert.Equal(ImageBytes, bytes);
        Assert.Equal($"/agent/v1/runs/run_abc/payloads/{PayloadId}", handler.Path);
        Assert.Equal(HttpMethod.Get, handler.Method);
    }

    [Fact]
    public async Task A_data_url_content_falls_back_to_the_image_decoder()
    {
        using var handler = new PayloadHandler(
            HttpStatusCode.OK,
            Envelope("dataurl", "image", "data:image/png;base64," + Convert.ToBase64String(ImageBytes)));
        using var api = NewApi(handler);

        var bytes = await api.ReadPayloadBytesAsync("run_abc", PayloadId, CancellationToken.None);

        Assert.NotNull(bytes);
        Assert.Equal(ImageBytes, bytes);
    }

    [Fact]
    public async Task A_non_success_response_reads_as_no_image()
    {
        using var handler = new PayloadHandler(HttpStatusCode.NotFound, """{"status":"error"}""");
        using var api = NewApi(handler);

        Assert.Null(await api.ReadPayloadBytesAsync("run_abc", PayloadId, CancellationToken.None));
    }

    [Fact]
    public async Task Content_that_is_not_base64_reads_as_no_image()
    {
        using var handler = new PayloadHandler(HttpStatusCode.OK, Envelope("opaque", "toolimage", "not base64 at all *"));
        using var api = NewApi(handler);

        Assert.Null(await api.ReadPayloadBytesAsync("run_abc", PayloadId, CancellationToken.None));
    }

    [Fact]
    public async Task An_empty_content_reads_as_no_image()
    {
        using var handler = new PayloadHandler(HttpStatusCode.OK, Envelope("opaque", "toolimage", string.Empty));
        using var api = NewApi(handler);

        Assert.Null(await api.ReadPayloadBytesAsync("run_abc", PayloadId, CancellationToken.None));
    }

    private static ApiService NewApi(HttpMessageHandler handler) =>
        new(new BackendSession(new Uri("http://127.0.0.1:59999/"), "synthetic"),
            handler,
            logRoot: Path.Combine(Path.GetTempPath(), "ru-gui-tests-" + Guid.NewGuid().ToString("N")));

    private static string Envelope(string encoding, string kind, string content) =>
        $$"""{"kind":"{{kind}}","encoding":"{{encoding}}","content":"{{content}}"}""";

    private sealed class PayloadHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public string? Path { get; private set; }

        public HttpMethod? Method { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Path = request.RequestUri!.AbsolutePath;
            Method = request.Method;
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            });
        }
    }
}
