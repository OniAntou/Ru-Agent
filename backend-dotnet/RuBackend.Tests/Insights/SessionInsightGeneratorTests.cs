using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using RuAgent.Harness.Core;
using RuAgent.Harness.Persistence.Privacy;
using RuAgent.Protocol.Harness;
using RuAgent.Runtime.Adapters.Bootstrap;
using RuAgent.Runtime.Adapters.Models;
using RuAgent.Runtime.Model;
using RuBackend.Harness.Insights;
using Xunit;

namespace RuBackend.Tests.Insights;

public sealed class SessionInsightGeneratorTests
{
    private const string Secret = "sk-test-1234567890-secret";

    [Fact]
    public async Task Uses_pinned_identity_lowest_reasoning_and_no_tools_with_bounded_output_and_redacted_text()
    {
        var provider = new StubProvider(_ => new ModelDelta(
            $"\"{Secret} parser fix.\"", [], completed: true, finishReason: "stop",
            usage: new ModelUsage(120, 30, 150, null, null, null, true) { GenerationMs = 500 }));
        var redactor = new KnownSecretRedactor([Secret]);
        var bootstrap = Bootstrap(requestOptions: Effort("high"), reduced: Effort("none"), reserve: 8_192);
        var generator = new SessionInsightGenerator(new ModelStepService(provider),
            (_, _) => Task.FromResult(bootstrap), new CryptographicIdGenerator(), redactor);

        var result = await generator.GenerateTitleAsync(Run(), "Sửa parser", "Đã sửa", default);

        Assert.Null(result.FailureCode);
        Assert.NotNull(result.Text);
        Assert.DoesNotContain(Secret, result.Text!, StringComparison.Ordinal);
        Assert.DoesNotContain("\"", result.Text, StringComparison.Ordinal);
        var sent = Assert.Single(provider.Requests);
        Assert.Equal(bootstrap.Model, sent.Model);
        Assert.Equal(bootstrap.Endpoint, sent.Endpoint);
        Assert.Equal("none", sent.Settings["reasoning_effort"]!.GetValue<string>());
        Assert.Equal(SessionInsightGenerator.RequestedOutputCap(bootstrap), sent.MaximumOutputTokens);
        Assert.False(sent.Settings.ContainsKey("model_tools"));
        Assert.False(sent.ProviderWebSearch);
        Assert.NotNull(result.Usage);
        Assert.Equal(bootstrap.Model, result.Usage!.Model);
        Assert.Null(result.Usage.GenerationMs);
    }

    [Theory]
    [InlineData(1_024, 1_024)]
    [InlineData(128, 128)]
    [InlineData(65_536, 2_048)]
    public void Output_cap_never_exceeds_pinned_reserve(int reserve, int expected)
    {
        Assert.Equal(expected, SessionInsightGenerator.RequestedOutputCap(Bootstrap(reserve: reserve)));
    }

    [Theory]
    [InlineData("length", "ai_summary_incomplete")]
    [InlineData("content_filter", "ai_summary_incomplete")]
    public async Task Unfinished_or_invalid_text_keeps_billing_usage_without_output(string finish, string expectedCode)
    {
        var provider = new StubProvider(_ => new ModelDelta("partial text", [], completed: true, finishReason: finish,
            usage: new ModelUsage(80, 20, 100, null, null, null, true)));
        var generator = Generator(provider);

        var result = await generator.GenerateTurnSummaryAsync(Run(), "Fix it", "- edit a.cs", "partial", default);

        Assert.Null(result.Text);
        Assert.Equal(expectedCode, result.FailureCode);
        Assert.NotNull(result.Usage);
        Assert.Equal("model-run", result.Usage!.Model);
        Assert.Single(provider.Requests);
    }

    [Fact]
    public async Task Returned_tool_calls_are_rejected_once_without_executing_or_substituting()
    {
        var provider = new StubProvider(_ => new ModelDelta(null,
            [new ModelToolFragment("call_1", "bash", "{}")], completed: true, finishReason: "tool_calls",
            usage: new ModelUsage(40, 10, 50, null, null, null, true)));
        var result = await Generator(provider).GenerateTurnSummaryAsync(Run(), "Fix it", "facts", "reply", default);

        Assert.NotNull(result.FailureCode);
        Assert.StartsWith("ai_summary_", result.FailureCode, StringComparison.Ordinal);
        Assert.Null(result.Text);
        Assert.Equal(1, provider.Calls);
    }

    [Fact]
    public async Task Provider_failure_ends_with_named_code_and_never_retries_another_identity()
    {
        // Adapter codes carry no provider_ prefix; ModelStepService maps rate_limited -> provider_rate_limited.
        var provider = new StubProvider(_ => throw new ModelProviderException("rate_limited", retryable: true));
        var result = await Generator(provider).GenerateTurnSummaryAsync(Run(), "Fix it", "facts", "reply", default);

        Assert.Equal("ai_summary_provider_busy", result.FailureCode);
        Assert.Equal(1, provider.Calls);
        Assert.Single(provider.Requests);
        Assert.Equal("model-run", provider.Requests[0].Model);
    }

    [Fact]
    public async Task Honors_pre_dispatch_cancellation_and_bounded_timeout()
    {
        var provider = new StubProvider(_ => new ModelDelta("ok", [], true, "stop"));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Generator(provider).GenerateTitleAsync(Run(), "a", "b", cancelled.Token));
        Assert.Equal(0, provider.Calls);

        var hung = new BlockingProvider();
        var generator = new SessionInsightGenerator(new ModelStepService(hung),
            (_, _) => Task.FromResult(Bootstrap()), new CryptographicIdGenerator())
        {
            TimeoutOverride = TimeSpan.FromMilliseconds(150),
        };
        var timeout = await generator.GenerateTitleAsync(Run(), "a", "b", default);
        Assert.Equal("ai_summary_timeout", timeout.FailureCode);
        Assert.Equal(1, hung.Calls);
    }

    private static SessionInsightGenerator Generator(StubProvider provider) =>
        new(new ModelStepService(provider), (_, _) => Task.FromResult(Bootstrap()), new CryptographicIdGenerator());

    private static JsonObject Effort(string value) => new() { ["reasoning_effort"] = value };

    private static ProviderBootstrapData Bootstrap(JsonObject? requestOptions = null, JsonObject? reduced = null, int reserve = 8_192) =>
        new("Custom", "chat_completions", new Uri("https://provider.invalid/v1"), "model-run", "key",
            requestOptions ?? Effort("high"), contextWindowTokens: 128_000, outputTokenReserve: reserve,
            reducedEffortRequestOptions: reduced ?? Effort("low"));

    private static AgentRun Run()
    {
        var now = DateTimeOffset.UtcNow;
        return new AgentRun(
            new RunId("run_" + new string('1', 32)), new SessionId(new string('2', 32)), new WorkspaceId("ws_" + new string('3', 32)),
            new HarnessRunStatus(HarnessRunState.Completed), 1, 2, 1, 1, 1,
            AgentPermissionPreset.Standard, 1, new string('a', 64), now.AddMinutes(-1), now, terminalAt: now);
    }

    private sealed class StubProvider(Func<ModelRequest, ModelDelta> next) : IModelProvider, IModelRequestBodyProjector
    {
        public int Calls { get; private set; }
        public List<ModelRequest> Requests { get; } = [];

        public string ProjectRequestBody(ModelRequest request) =>
            new JsonObject { ["model"] = request.Model }.ToJsonString();

        public async IAsyncEnumerable<ModelDelta> GenerateAsync(ModelRequest request,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Calls++;
            Requests.Add(request);
            await Task.Yield();
            yield return next(request);
        }
    }

    private sealed class BlockingProvider : IModelProvider, IModelRequestBodyProjector
    {
        public int Calls { get; private set; }
        public string ProjectRequestBody(ModelRequest request) => "{\"model\":\"" + request.Model + "\"}";

        public async IAsyncEnumerable<ModelDelta> GenerateAsync(ModelRequest request,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Calls++;
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            yield break;
        }
    }
}
