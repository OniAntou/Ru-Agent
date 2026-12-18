using System.Net;
using System.Net.Http;
using System.Text.Json;
using RuAgent.Client;
using RuAgent.Protocol.Harness;
using RuApp.Models;
using RuApp.Services;
using Xunit;
namespace RuApp.Tests;
public sealed class SubagentContextMeterTests
{
    private static AgentRunModel Run(long? window) =>
        new("run_child", "session", "workspace", "running", null, "standard", 1, "hash", 1, 0, "", "", null, null, null, null,
            ProviderProtocol: "chat_completions", ContextWindowTokens: window);

    private static AgentModelUsage Usage(int input, ContextTokenBreakdown? breakdown) =>
        new(input, 500, null, null, null, InputTokensIncludeCache: true) { ContextTokens = breakdown };

    [Fact]
    public void The_last_request_is_measured_against_the_attempts_own_window()
    {
        var readout = SubagentContextMeter.Project(new(Run(200_000), Usage(50_000, new(10_000, 15_000, 25_000))));

        Assert.Equal(25, readout.Percentage);
        Assert.Equal("25% of context used", readout.Headline);
        Assert.Equal(50_000, readout.UsedTokens);
        Assert.Equal(200_000, readout.MaximumTokens);
        Assert.True(readout.Breakdown.HasBreakdown);
        Assert.Equal((10_000, 15_000, 25_000),
            (readout.Breakdown.SystemWeight, readout.Breakdown.ToolWeight, readout.Breakdown.MessageWeight));
    }

    [Fact]
    public void A_child_that_has_not_reported_yet_shows_no_figure()
    {
        foreach (var source in new SubagentContextSource?[] { null, new(Run(200_000), null) })
        {
            var readout = SubagentContextMeter.Project(source);
            Assert.Equal("No context reading yet", readout.Headline);
            Assert.Equal("", readout.Used);
            Assert.Equal(0, readout.Percentage);
            Assert.False(readout.Breakdown.HasBreakdown);
            Assert.Equal("—", readout.Breakdown.Messages);
            Assert.Equal("Available after this subagent's first model request", readout.Breakdown.Note);
        }
    }

    [Fact]
    public void An_unknown_window_shows_tokens_without_a_share()
    {
        var readout = SubagentContextMeter.Project(new(Run(null), Usage(50_000, null)));

        Assert.Equal("Context size unknown", readout.Headline);
        Assert.StartsWith("~", readout.Used);
        Assert.EndsWith(" tokens", readout.Used);
        Assert.Equal(0, readout.Percentage);
        Assert.Equal(0, readout.MaximumTokens);
        Assert.Equal("No breakdown was reported for the last request", readout.Breakdown.Note);
    }

    [Theory]
    [InlineData(150_000, AgentContextMeterSeverity.Warning)]
    [InlineData(190_000, AgentContextMeterSeverity.Danger)]
    public void A_filling_window_is_painted_like_the_chats(int input, AgentContextMeterSeverity severity) =>
        Assert.Equal(severity, SubagentContextMeter.Project(new(Run(200_000), Usage(input, null))).Severity);
}

public sealed class SubagentContextReadTests
{
    private const string RunId = "run_12345678901234567890123456789012";
    private const string Own = "payload_11111111111111111111111111111111";

    private sealed class Handler(string events) : HttpMessageHandler
    {
        public List<string> Paths { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            Paths.Add(path);
            var body = path.EndsWith("/events", StringComparison.Ordinal) ? events
                : path.Contains("/payloads/", StringComparison.Ordinal)
                    ? JsonSerializer.Serialize(new { run_id = RunId, payload_id = Own, encoding = "json",
                        content = """{"input_tokens":1234,"output_tokens":5,"input_tokens_include_cache":true}""" })
                    : JsonSerializer.Serialize(new { run_id = RunId, session_id = "ses_child", workspace_id = "ws", status = "running",
                        preset = "standard", policy_snapshot_version = 1, policy_snapshot_sha256 = new string('a', 64), version = 1,
                        last_sequence = 3, created_at = "2026-12-17T00:00:00Z", updated_at = "2026-12-17T00:00:00Z", context_window_tokens = 200000 });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }

    private static string Report(int sequence, string payload, string? code = null) =>
        JsonSerializer.Serialize(new { event_type = "model.usage_recorded", sequence, payload_ref = payload, safe_summary = code });

    private static async Task<(SubagentContextSource Source, Handler Handler)> Read(params string[] events)
    {
        var handler = new Handler(string.Join('\n', events));
        using var http = new HttpClient(handler);
        using var adapter = new AgentRunClientAdapter(PublicHostSession.FromDescriptor(new RuntimeDescriptor(
            RuntimeDescriptor.CurrentProtocolVersion, "http://127.0.0.1:5180/", "test-token", Environment.ProcessId,
            DateTime.UtcNow.ToString("O"), Guid.NewGuid().ToString("N"), DateTime.UtcNow.ToString("O"))), http);
        return (await adapter.GetChildContextAsync(RunId, CancellationToken.None), handler);
    }

    [Fact]
    public async Task Reads_the_childs_window_and_its_newest_own_report()
    {
        var (source, handler) = await Read(
            Report(1, "payload_00000000000000000000000000000000"), Report(2, Own),
            Report(3, "payload_22222222222222222222222222222222", "advisor_usage"),
            Report(4, "payload_33333333333333333333333333333333", "checkpoint_usage"));

        Assert.Equal(200000, source.Run.ContextWindowTokens);
        Assert.Equal(1234, source.Usage?.InputTokens);
        Assert.Equal($"/agent/v1/runs/{RunId}/payloads/{Own}", Assert.Single(handler.Paths, path => path.Contains("/payloads/")));
    }

    [Fact]
    public async Task A_child_with_no_own_report_has_no_usage_and_reads_no_payload()
    {
        var (source, handler) = await Read(Report(1, Own, "advisor_usage"));

        Assert.Null(source.Usage);
        Assert.DoesNotContain(handler.Paths, path => path.Contains("/payloads/"));
    }
}
