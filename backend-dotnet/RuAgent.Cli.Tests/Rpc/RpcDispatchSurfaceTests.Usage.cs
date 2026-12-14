using System.Text.Json;
using RuAgent.Cli.Rpc;
using Xunit;

namespace RuAgent.Cli.Tests.Rpc;

public sealed partial class RpcDispatchSurfaceTests
{
    private const string UsageRun = "run_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string UsagePayload = "payload_bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    private static Func<HttpRequestMessage, Task<HttpResponseMessage>> UsageHost(string usageJson, string catalogJson, string kind = "modelusage") =>
        request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/payloads/" + UsagePayload, StringComparison.Ordinal))
                return Task.FromResult(RpcTestHost.Json(JsonSerializer.Serialize(new
                {
                    run_id = UsageRun, payload_id = UsagePayload, kind, encoding = "json", content = usageJson,
                })));
            if (path == "/agent/v1/runs/" + UsageRun)
                return Task.FromResult(RpcTestHost.Json("{\"run_id\":\"" + UsageRun + "\",\"session_id\":\"s1\",\"workspace_id\":\"w1\",\"status\":\"running\",\"history_wait_kind\":null,\"preset\":\"standard\",\"policy_snapshot_version\":1,\"policy_snapshot_sha256\":\"x\",\"version\":2,\"last_sequence\":9,\"created_at\":\"2026-09-29T00:00:00Z\",\"updated_at\":\"2026-09-29T00:00:00Z\",\"terminal_at\":null,\"terminal_error_code\":null,\"provider_backend\":\"OpenRouter\",\"provider_model\":\"m-1\"}"));
            if (path == "/models")
                return Task.FromResult(RpcTestHost.Json(catalogJson));
            return Task.FromResult(RpcTestHost.Json("{\"status\":\"ok\"}"));
        };

    private static Task<System.Text.Json.Nodes.JsonNode?> UsageAsync(RpcDispatcher dispatcher) =>
        dispatcher.DispatchAsync(
            Req("run.usage", $"{{\"runId\":\"{UsageRun}\",\"payloadId\":\"{UsagePayload}\"}}"),
            CancellationToken.None);

    [Fact]
    public async Task Run_usage_prices_a_request_at_its_models_catalog_rates()
    {
        List<string> seen = [];
        var dispatcher = await CreateInitializedAsync(UsageHost(
            "{\"input_tokens\":1000000,\"output_tokens\":200000,\"model\":\"m-1\",\"generation_ms\":4000}",
            "{\"catalog\":[{\"id\":\"m-1\",\"cost\":{\"input\":2,\"output\":10}}]}"), seen);

        var result = await UsageAsync(dispatcher);

        Assert.Equal("m-1", result!["model"]!.GetValue<string>());
        Assert.Equal(200000, result["output_tokens"]!.GetValue<long>());
        Assert.Equal(4000, result["generation_ms"]!.GetValue<int>());
        Assert.Equal(4.0, result["cost_usd"]!.GetValue<double>(), 6);
        // The rates are read for the run's own provider.
        Assert.Contains(seen, s => s.StartsWith("GET /models", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Run_usage_prices_cache_traffic_by_the_shared_rules()
    {
        var dispatcher = await CreateInitializedAsync(UsageHost(
            "{\"input_tokens\":1000000,\"output_tokens\":0,\"cache_read_input_tokens\":500000,\"cache_write_input_tokens\":0,\"input_tokens_include_cache\":true,\"model\":\"m-1\"}",
            "{\"catalog\":[{\"id\":\"m-1\",\"cost\":{\"input\":2,\"output\":10,\"cache_read\":0.5,\"cache_write\":2.5}}]}"), []);

        var result = await UsageAsync(dispatcher);

        // 500k uncached at $2/M plus 500k read at $0.50/M.
        Assert.Equal(1.25, result!["cost_usd"]!.GetValue<double>(), 6);
    }

    [Fact]
    public async Task Run_usage_has_no_cost_when_the_model_has_no_published_rate()
    {
        var dispatcher = await CreateInitializedAsync(UsageHost(
            "{\"input_tokens\":10,\"output_tokens\":5,\"model\":\"m-1\"}",
            "{\"catalog\":[{\"id\":\"other\",\"cost\":{\"input\":2,\"output\":10}}]}"), []);

        var result = await UsageAsync(dispatcher);

        Assert.Null(result!["cost_usd"]);
        Assert.Equal(5, result["output_tokens"]!.GetValue<long>());
    }

    [Fact]
    public async Task Run_usage_has_no_cost_when_the_report_names_no_model()
    {
        List<string> seen = [];
        var dispatcher = await CreateInitializedAsync(UsageHost(
            "{\"input_tokens\":10,\"output_tokens\":5}",
            "{\"catalog\":[{\"id\":\"m-1\",\"cost\":{\"input\":2,\"output\":10}}]}"), seen);

        var result = await UsageAsync(dispatcher);

        Assert.Null(result!["cost_usd"]);
        Assert.DoesNotContain(seen, s => s.StartsWith("GET /models", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Run_usage_refuses_a_payload_that_is_not_a_usage_report()
    {
        var dispatcher = await CreateInitializedAsync(UsageHost("{\"answer\":1}", "{\"catalog\":[]}", kind: "assistant_text"), []);

        var ex = await Assert.ThrowsAsync<RpcDispatchException>(() => UsageAsync(dispatcher));

        Assert.Equal("not_a_usage_payload", ex.RuCode);
    }
}
