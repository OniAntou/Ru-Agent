using System.Net;
using System.Net.Http;
using System.Text;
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
    private const string RootId = "run_12345678901234567890123456789012";
    private const string ChildId = "run_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string ContextPath = "/agent/v1/runs/" + RootId + "/subagents/agent_one/attempts/1/context";

    private sealed class Handler(string body) : HttpMessageHandler
    {
        public List<string> Paths { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Paths.Add(request.RequestUri!.PathAndQuery);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private static string ContextBody(string? usageJson)
    {
        var run = new
        {
            run_id = ChildId, session_id = "ses_child", workspace_id = "ws", status = "running", preset = "standard",
            policy_snapshot_version = 1, policy_snapshot_sha256 = new string('a', 64), version = 1, last_sequence = 3,
            created_at = "2026-12-17T00:00:00Z", updated_at = "2026-12-17T00:00:00Z",
            provider_protocol = "chat_completions", context_window_tokens = 200000,
        };
        return "{\"root_run_id\":\"" + RootId + "\",\"agent_id\":\"agent_one\",\"attempt\":1,\"run\":"
            + JsonSerializer.Serialize(run) + ",\"usage\":" + (usageJson ?? "null") + "}";
    }

    private static async Task<(SubagentContextSource Source, Handler Handler)> Read(
        string? usageJson = "{\"input_tokens\":1234,\"output_tokens\":5,\"input_tokens_include_cache\":true}")
    {
        var handler = new Handler(ContextBody(usageJson));
        using var http = new HttpClient(handler);
        using var adapter = new AgentRunClientAdapter(PublicHostSession.FromDescriptor(new RuntimeDescriptor(
            RuntimeDescriptor.CurrentProtocolVersion, "http://127.0.0.1:5180/", "test-token", Environment.ProcessId,
            DateTime.UtcNow.ToString("O"), Guid.NewGuid().ToString("N"), DateTime.UtcNow.ToString("O"))), http);
        return (await adapter.GetChildContextAsync(RootId, "agent_one", 1, CancellationToken.None), handler);
    }

    [Fact]
    public async Task Reads_the_childs_window_and_report_through_the_dedicated_attempt_context_route()
    {
        var (source, handler) = await Read();

        Assert.Equal(ChildId, source.Run.RunId);
        Assert.Equal(200000, source.Run.ContextWindowTokens);
        Assert.Equal(1234, source.Usage?.InputTokens);
        // No generic run read or event/payload scan: the child run is internal and would be refused.
        Assert.Equal(ContextPath, Assert.Single(handler.Paths));
        Assert.DoesNotContain(handler.Paths, path => path.Contains("/runs/" + ChildId, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_child_with_no_own_report_has_no_usage()
    {
        var (source, handler) = await Read("null");

        Assert.Null(source.Usage);
        Assert.Equal(ContextPath, Assert.Single(handler.Paths));
    }
}