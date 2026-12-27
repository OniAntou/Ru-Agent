using System.Net;
using System.Text;
using System.Text.Json;
using RuAgent.Cli.Acp;
using RuAgent.Client;
using RuAgent.Protocol.Harness;
using Xunit;

namespace RuAgent.Cli.Tests.Acp;

public sealed class AcpHttpHostTests
{
    private const string Run = "run_0123456789abcdef0123456789abcdef";
    private const string Payload = "payload_0123456789abcdef0123456789abcdef";

    [Fact]
    public async Task Reads_held_reply_text_from_an_assistant_step_payload()
    {
        // A held/steer-continued reply is stored as an AssistantStep JSON payload; the ACP host
        // must still read its visible text so the reply survives a lost transient narration row.
        var content = JsonSerializer.Serialize(new
        {
            run_id = Run,
            kind = "assistantstep",
            encoding = "json",
            content = JsonSerializer.Serialize(new
            {
                text = "Checking the folder first.",
                tool_calls = Array.Empty<object>(),
                finish_reason = "stop",
                estimated_input_tokens = 0,
            }),
        });
        var handler = new StaticHandler(content);
        using var http = new HttpClient(handler);
        var process = System.Diagnostics.Process.GetCurrentProcess();
        var session = PublicHostSession.FromDescriptor(new RuntimeDescriptor(
            1, "http://127.0.0.1:8000/", "bearer-" + new string('a', 56), process.Id,
            process.StartTime.ToUniversalTime().ToString("O"), new string('a', 32),
            DateTimeOffset.UtcNow.ToString("O")));
        var agent = new AgentApiClient(session, http);
        var host = new AcpHttpHost(null!, agent, null!, null!, new AcpOptions());

        var text = await host.ReadReplyTextAsync(Run, Payload, CancellationToken.None);

        Assert.Equal("Checking the folder first.", text);
    }

    [Fact]
    public async Task An_unavailable_audit_only_payload_reads_as_no_reply_text()
    {
        var handler = new StaticHandler("{\"error_code\":\"payload_not_found\",\"message\":\"Payload not found.\"}", HttpStatusCode.NotFound);
        using var http = new HttpClient(handler);
        var process = System.Diagnostics.Process.GetCurrentProcess();
        var session = PublicHostSession.FromDescriptor(new RuntimeDescriptor(
            1, "http://127.0.0.1:8000/", "bearer-" + new string('a', 56), process.Id,
            process.StartTime.ToUniversalTime().ToString("O"), new string('a', 32),
            DateTimeOffset.UtcNow.ToString("O")));
        var agent = new AgentApiClient(session, http);
        var host = new AcpHttpHost(null!, agent, null!, null!, new AcpOptions());

        var text = await host.ReadReplyTextAsync(Run, Payload, CancellationToken.None);

        Assert.Null(text);
    }

    private sealed class StaticHandler(string body, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            });
    }
}
