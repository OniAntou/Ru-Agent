using System.Net;
using System.Text.Json.Nodes;
using RuAgent.Runtime.Adapters.Models;
using Xunit;

namespace RuAgent.Runtime.Adapters.Tests;

/// <summary>
/// A 400 that names a parameter Ru sent gets that parameter's code instead of the
/// generic http_error, and the provider's text never leaves the adapter.
/// </summary>
public sealed class ProviderParameterRejectedTests
{
    private const string Secret = "upstream-detail-7f3a";

    [Theory]
    [InlineData("""{"error":{"message":"Unsupported value: 'max' for reasoning_effort upstream-detail-7f3a","param":"reasoning_effort"}}""")]
    [InlineData("""{"error":{"message":"Invalid reasoning effort upstream-detail-7f3a"}}""")]
    [InlineData("""{"error":{"message":"Provider returned error","code":400,"metadata":{"raw":"{\"error\":\"reasoning.effort must be one of low, medium, high upstream-detail-7f3a\"}","provider_name":"Example"}}}""")]
    public async Task A_refused_effort_is_named_when_the_request_sent_one(string body)
    {
        var error = await Assert.ThrowsAsync<ModelProviderException>(() => ChatAsync(body, Effort()));

        Assert.Equal("reasoning_effort_unsupported", error.Code);
        Assert.False(error.Retryable);
        Assert.DoesNotContain(Secret, error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_effort_error_without_an_effort_in_the_request_stays_generic()
    {
        var error = await Assert.ThrowsAsync<ModelProviderException>(() =>
            ChatAsync("""{"error":{"message":"Invalid reasoning effort"}}""", new JsonObject(), maximumOutputTokens: null));

        Assert.Equal("http_error", error.Code);
    }

    [Theory]
    [InlineData("""{"error":{"message":"max_tokens is too large: 524288. This model supports at most 32768 completion tokens. upstream-detail-7f3a","param":"max_tokens"}}""")]
    [InlineData("""{"error":{"message":"Provider returned error","metadata":{"raw":"max_completion_tokens exceeds the limit upstream-detail-7f3a"}}}""")]
    public async Task A_refused_output_cap_is_named(string body)
    {
        var error = await Assert.ThrowsAsync<ModelProviderException>(() => ChatAsync(body, new JsonObject()));

        Assert.Equal("output_limit_rejected", error.Code);
        Assert.False(error.Retryable);
        Assert.DoesNotContain(Secret, error.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"error":{"message":"input length and `max_tokens` exceed context limit: 180000 + 32000 > 200000"}}""")]
    [InlineData("""{"error":{"message":"Provider returned error","metadata":{"raw":"input length and `max_tokens` exceed context limit: 180000 + 32000 > 200000"}}}""")]
    public async Task A_context_overflow_that_names_the_cap_is_not_an_output_limit(string body)
    {
        var error = await Assert.ThrowsAsync<ModelProviderException>(() => ChatAsync(body, new JsonObject()));

        Assert.NotEqual("output_limit_rejected", error.Code);
    }

    [Fact]
    public async Task An_output_cap_error_without_a_cap_in_the_request_stays_generic()
    {
        var error = await Assert.ThrowsAsync<ModelProviderException>(() =>
            ChatAsync("""{"error":{"message":"max_tokens is too large"}}""", new JsonObject(), maximumOutputTokens: null));

        Assert.Equal("http_error", error.Code);
    }

    [Theory]
    [InlineData("""{"error":{"message":"Provider returned error","metadata":["effort"]}}""")]
    [InlineData("""{"error":{"message":"invalid JSON in tool arguments"}}""")]
    public async Task Other_bodies_keep_the_generic_code(string body)
    {
        var error = await Assert.ThrowsAsync<ModelProviderException>(() => ChatAsync(body, Effort()));

        Assert.Equal("http_error", error.Code);
    }

    [Fact]
    public async Task The_responses_adapter_names_a_refused_effort()
    {
        var settings = new JsonObject { ["reasoning"] = new JsonObject { ["effort"] = "max" } };
        var request = new ModelRequest("test-model", "system", "hello", [], settings,
            new Uri("https://api.example.invalid/v1/responses"), "synthetic", 1024);
        using var http = new HttpClient(new StaticHandler(
            """{"error":{"message":"Unsupported value: 'max' is not supported with this model.","param":"reasoning.effort"}}"""));

        var error = await Assert.ThrowsAsync<ModelProviderException>(async () =>
        {
            await foreach (var _ in new OpenAiResponsesModelProvider(http).GenerateAsync(request, default)) { }
        });

        Assert.Equal("reasoning_effort_unsupported", error.Code);
    }

    private const string EmptyBalance =
        """{"type":"error","error":{"type":"invalid_request_error","message":"Your credit balance is too low to access the Anthropic API. upstream-detail-7f3a"}}""";

    [Fact]
    public async Task An_anthropic_empty_balance_400_is_a_payment_failure()
    {
        using var http = new HttpClient(new StaticHandler(EmptyBalance));
        var request = new ModelRequest("test-model", "system", "hello", [], new JsonObject(),
            new Uri("https://api.example.invalid/v1/messages"), "synthetic", 1024);

        var error = await Assert.ThrowsAsync<ModelProviderException>(async () =>
        {
            await foreach (var _ in new AnthropicMessagesModelProvider(http).GenerateAsync(request, default)) { }
        });

        // A named payment failure, so the run says to top up and may follow the fallback chain (ADR 0066).
        Assert.Equal("provider_payment_required", error.Code);
        Assert.False(error.Retryable);
        Assert.DoesNotContain(Secret, error.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(EmptyBalance)]
    [InlineData("""{"error":{"message":"Provider returned error","metadata":{"raw":"{\"error\":{\"message\":\"Your credit balance is too low to access the Anthropic API.\"}}"}}}""")]
    public async Task A_gateway_relaying_an_empty_balance_is_a_payment_failure(string body)
    {
        var error = await Assert.ThrowsAsync<ModelProviderException>(() => ChatAsync(body, new JsonObject()));

        Assert.Equal("provider_payment_required", error.Code);
    }

    [Fact]
    public async Task Other_credit_wording_stays_generic()
    {
        var error = await Assert.ThrowsAsync<ModelProviderException>(() =>
            ChatAsync("""{"error":{"message":"credit card field is invalid"}}""", new JsonObject(), maximumOutputTokens: null));

        Assert.Equal("http_error", error.Code);
    }

    private static JsonObject Effort() => new() { ["reasoning_effort"] = "max" };

    private static async Task ChatAsync(string body, JsonObject settings, int? maximumOutputTokens = 8192)
    {
        using var http = new HttpClient(new StaticHandler(body));
        var request = new ModelRequest("test-model", "system", "hello", [], settings,
            new Uri("https://api.example.invalid/v1/chat/completions"), "synthetic", maximumOutputTokens);
        await foreach (var _ in new OpenAiCompatibleModelProvider(http).GenerateAsync(request, default)) { }
    }

    private sealed class StaticHandler(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent(body) });
    }
}
