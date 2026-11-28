using System.Text.Json;
using RuAgent.Cli.Rpc;
using RuAgent.Protocol.Harness;
using Xunit;

namespace RuAgent.Cli.Tests.Rpc;

public sealed partial class RpcDispatchSurfaceTests
{
    /// <summary>Answers a run.steer POST from the row it stored, echoing the request's steer id (ADR 0056).</summary>
    private static async Task<(HttpResponseMessage Response, string SteerId)> AnswerSteerAsync(
        string runId, string state, HttpRequestMessage request)
    {
        var body = await request.Content!.ReadAsStringAsync();
        using var document = JsonDocument.Parse(body);
        var steerId = document.RootElement.GetProperty("steer_id").GetString()!;
        var response = RpcTestHost.Json(JsonSerializer.Serialize(new
        {
            run_id = runId,
            steer_id = steerId,
            state,
            delivered_payload_id = "payload_" + steerId[AgentSteerLimits.IdPrefix.Length..],
        }));
        return (response, steerId);
    }

    [Fact]
    public async Task Run_steer_generates_a_steer_id_when_absent()
    {
        var runId = "run_" + new string('a', 32);
        string? sentSteerId = null;
        List<string> seen = [];
        var dispatcher = await CreateInitializedAsync(async request =>
        {
            var answered = await AnswerSteerAsync(runId, "pending", request);
            sentSteerId = answered.SteerId;
            return answered.Response;
        }, seen);

        var result = await dispatcher.DispatchAsync(
            Req("run.steer", $"{{\"runId\":\"{runId}\",\"text\":\"keep going\"}}"),
            CancellationToken.None);

        Assert.Contains($"POST /agent/v1/runs/{runId}/steers", seen);
        var steerId = result!["steerId"]!.GetValue<string>();
        Assert.Matches("^steer_[0-9a-f]{32}$", steerId);
        Assert.NotNull(sentSteerId);
        Assert.Equal(steerId, sentSteerId);
        Assert.Equal("pending", result["state"]!.GetValue<string>());
    }

    [Fact]
    public async Task Run_steer_generates_a_steer_id_when_null()
    {
        var runId = "run_" + new string('a', 32);
        string? sentSteerId = null;
        List<string> seen = [];
        var dispatcher = await CreateInitializedAsync(async request =>
        {
            var answered = await AnswerSteerAsync(runId, "pending", request);
            sentSteerId = answered.SteerId;
            return answered.Response;
        }, seen);

        var result = await dispatcher.DispatchAsync(
            Req("run.steer", $"{{\"runId\":\"{runId}\",\"text\":\"keep going\",\"steerId\":null}}"),
            CancellationToken.None);

        Assert.Contains($"POST /agent/v1/runs/{runId}/steers", seen);
        var steerId = result!["steerId"]!.GetValue<string>();
        Assert.Matches("^steer_[0-9a-f]{32}$", steerId);
        Assert.NotNull(sentSteerId);
        Assert.Equal(steerId, sentSteerId);
    }

    [Theory]
    [InlineData("7")]
    [InlineData("true")]
    [InlineData("{}")]
    [InlineData("[]")]
    public async Task Run_steer_rejects_a_present_steer_id_that_is_not_a_string(string steerIdJson)
    {
        var runId = "run_" + new string('a', 32);
        List<string> seen = [];
        var dispatcher = await CreateInitializedAsync(_ => Task.FromResult(RpcTestHost.Json("{}")), seen);

        var ex = await Assert.ThrowsAsync<RpcDispatchException>(
            () => dispatcher.DispatchAsync(
                Req("run.steer", $"{{\"runId\":\"{runId}\",\"text\":\"keep going\",\"steerId\":{steerIdJson}}}"),
                CancellationToken.None));

        Assert.Equal(RpcProtocol.InvalidParams, ex.RpcErrorCode);
        Assert.Equal("invalid_params: steerId must be a string.", ex.Message);
        // A malformed retry must not append a second steer under a freshly generated id.
        Assert.Empty(seen);
    }

    [Theory]
    [InlineData("")]
    [InlineData("nope")]
    [InlineData("steer_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("steer_ZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZ")]
    public async Task Run_steer_rejects_a_malformed_steer_id_string(string steerId)
    {
        var runId = "run_" + new string('a', 32);
        List<string> seen = [];
        var dispatcher = await CreateInitializedAsync(_ => Task.FromResult(RpcTestHost.Json("{}")), seen);

        var ex = await Assert.ThrowsAsync<RpcDispatchException>(
            () => dispatcher.DispatchAsync(
                Req("run.steer",
                    $"{{\"runId\":\"{runId}\",\"text\":\"keep going\",\"steerId\":{JsonSerializer.Serialize(steerId)}}}"),
                CancellationToken.None));

        Assert.Equal(RpcProtocol.InvalidParams, ex.RpcErrorCode);
        Assert.Equal("invalid_params: steerId must be 'steer_' and 32 lowercase hex characters.", ex.Message);
        Assert.Empty(seen);
    }

    [Fact]
    public async Task Run_steer_forwards_a_supplied_id_and_its_stored_state()
    {
        var runId = "run_" + new string('a', 32);
        var steerId = "steer_" + new string('b', 32);
        string? sentSteerId = null;
        List<string> seen = [];
        var dispatcher = await CreateInitializedAsync(async request =>
        {
            var answered = await AnswerSteerAsync(runId, "delivered", request);
            sentSteerId = answered.SteerId;
            return answered.Response;
        }, seen);

        var result = await dispatcher.DispatchAsync(
            Req("run.steer", $"{{\"runId\":\"{runId}\",\"text\":\"keep going\",\"steerId\":\"{steerId}\"}}"),
            CancellationToken.None);

        Assert.NotNull(sentSteerId);
        Assert.Equal(steerId, sentSteerId);
        Assert.Equal(steerId, result!["steerId"]!.GetValue<string>());
        Assert.Equal("delivered", result["state"]!.GetValue<string>());
    }
}
