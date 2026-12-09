using System.Net;
using System.Text.Json.Nodes;
using RuAgent.Runtime.Adapters.Models;
using Xunit;

namespace RuAgent.Runtime.Adapters.Tests;

/// <summary>
/// A provider-mandated header reaches the wire on every protocol, not only chat
/// completions: OpenCode Go serves some models over Responses and Messages (ADR 0052)
/// and refuses any request without its conversation id.
/// </summary>
public sealed class ProviderHeaderAdapterTests
{
    private static readonly Dictionary<string, string> Session = new() { ["x-opencode-session"] = "sess_01" };

    [Fact]
    public async Task The_responses_adapter_sends_the_provider_header_beside_its_own_credential()
    {
        var handler = new Capture();
        var request = new ModelRequest("muse", "system", "hello", [], new JsonObject(),
            new Uri("https://opencode.ai/inference/go/openai/v1/responses"), "synthetic", 1024, providerHeaders: Session);

        await Assert.ThrowsAsync<ModelProviderException>(async () =>
        {
            await foreach (var _ in new OpenAiResponsesModelProvider(new HttpClient(handler)).GenerateAsync(request, default)) { }
        });

        Assert.Equal("sess_01", Assert.Single(handler.Request!.Headers.GetValues("x-opencode-session")));
        Assert.Equal("synthetic", handler.Request.Headers.Authorization?.Parameter);
    }

    [Fact]
    public async Task The_messages_adapter_sends_the_provider_header_beside_its_own_credential()
    {
        var handler = new Capture();
        var request = new ModelRequest("claude", "system", "hello", [], new JsonObject(),
            new Uri("https://opencode.ai/inference/go/anthropic/v1/messages"), "synthetic", 1024, providerHeaders: Session);

        await Assert.ThrowsAsync<ModelProviderException>(async () =>
        {
            await foreach (var _ in new AnthropicMessagesModelProvider(new HttpClient(handler)).GenerateAsync(request, default)) { }
        });

        Assert.Equal("sess_01", Assert.Single(handler.Request!.Headers.GetValues("x-opencode-session")));
        Assert.Equal("synthetic", Assert.Single(handler.Request.Headers.GetValues("x-api-key")));
    }

    /// <summary>Records the request and refuses it, so the adapter ends without a stream.</summary>
    private sealed class Capture : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
        }
    }
}
