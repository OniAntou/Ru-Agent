using System.Text.Json;
using RuAgent.Cli.Rpc;
using Xunit;

namespace RuAgent.Cli.Tests.Rpc;

public sealed partial class RpcDispatchSurfaceTests
{
    [Fact]
    public async Task Session_get_returns_a_bounded_replay_of_the_history()
    {
        List<string> seen = [];
        var longText = new string('x', 7000);
        var body = JsonSerializer.Serialize(new
        {
            status = "ok",
            session = new
            {
                id = "sess_1",
                title = "Fix the build",
                messages = new object[]
                {
                    new { role = "user", content = "hello" },
                    new { role = "tool", content = "hidden" },
                    new { role = "ai", content = longText },
                },
            },
        });
        var dispatcher = await CreateInitializedAsync(_ => Task.FromResult(RpcTestHost.Json(body)), seen);

        var result = await dispatcher.DispatchAsync(Req("session.get", "{\"sessionId\":\"sess_1\"}"), CancellationToken.None);

        Assert.Contains("POST /sessions/sess_1/activate", seen);
        Assert.Equal("Fix the build", result!["title"]!.GetValue<string>());
        var messages = result["messages"]!.AsArray();
        Assert.Equal(2, messages.Count);
        Assert.Equal("user", messages[0]!["role"]!.GetValue<string>());
        Assert.Equal("assistant", messages[1]!["role"]!.GetValue<string>());
        Assert.True(messages[1]!["text"]!.GetValue<string>().Length < longText.Length);
        Assert.Equal(1, result["hidden"]!.GetValue<int>());
        Assert.Equal(1, result["shortened"]!.GetValue<int>());
    }

    [Fact]
    public async Task Session_delete_sends_the_hosts_delete_route()
    {
        List<string> seen = [];
        var dispatcher = await CreateInitializedAsync(_ => Task.FromResult(RpcTestHost.Json("{\"status\":\"ok\"}")), seen);

        var result = await dispatcher.DispatchAsync(Req("session.delete", "{\"sessionId\":\"sess_1\"}"), CancellationToken.None);

        Assert.Contains("DELETE /sessions/sess_1", seen);
        Assert.Equal("ok", result!["status"]!.GetValue<string>());
    }

    [Fact]
    public async Task Session_delete_that_left_artifacts_answers_as_deleted()
    {
        var body = JsonSerializer.Serialize(new { status = "error", message = SessionDeleteResult.PartialArtifactsMessage });
        var dispatcher = await CreateInitializedAsync(_ => Task.FromResult(RpcTestHost.Json(body)), []);

        var result = await dispatcher.DispatchAsync(Req("session.delete", "{\"sessionId\":\"sess_1\"}"), CancellationToken.None);

        Assert.Equal("ok", result!["status"]!.GetValue<string>());
        Assert.True(result["artifacts_pending"]!.GetValue<bool>());
    }

    [Fact]
    public void A_replayed_turn_keeps_record_order_and_its_ending()
    {
        static RuAgent.Client.AgentActivityModel Row(string id, RuAgent.Protocol.Harness.AgentActivityKind kind, string? detail = null) =>
            new(id, kind, RuAgent.Protocol.Harness.AgentActivityState.Completed, null, null, null, null, null, null, null,
                250, "succeeded", "Terminal", 1, null, detail);
        var replay = new RuAgent.Client.AgentRunActivityReplay(
            [Row("act_1", RuAgent.Protocol.Harness.AgentActivityKind.Terminal, new string('c', 900))],
            [
                new RuAgent.Client.AgentRunTranscriptEntry(1, "text", "Let me ", null),
                new RuAgent.Client.AgentRunTranscriptEntry(2, "text", "look.", null),
                new RuAgent.Client.AgentRunTranscriptEntry(3, "activity", null, "act_1"),
                new RuAgent.Client.AgentRunTranscriptEntry(4, "text", "Done.", null),
            ]);
        var run = new RuAgent.Protocol.Harness.GetAgentRunResponse(
            "run_1", "sess_1", "ws_1", "failed", null, "standard", 1, "sha", 1, 9,
            "2026-12-12T18:40:29Z", "2026-12-12T18:41:17Z", "2026-12-12T18:41:17Z", "repeated_tool_call");
        // The stored reply repeats the last narration, so it is not drawn twice.
        var turn = new ChatReplayTurn("run_1", ["check it"], ["Done."], run, replay);

        var items = RpcDispatcher.ReplayTurnNode(turn)["items"]!.AsArray();

        Assert.Equal(["user", "text", "activity", "text", "end"], items.Select(i => i!["type"]!.GetValue<string>()).ToArray());
        Assert.Equal("Let me look.", items[1]!["text"]!.GetValue<string>());
        var activity = items[2]!["activity"]!;
        Assert.Equal("terminal", activity["kind"]!.GetValue<string>());
        Assert.True(activity["detail"]!.GetValue<string>().Length < 900);
        Assert.Equal("repeated_tool_call", items[4]!["error_code"]!.GetValue<string>());
        Assert.Equal("failed", items[4]!["status"]!.GetValue<string>());
    }

    [Fact]
    public void A_replayed_edit_keeps_its_whole_before_and_after_preview()
    {
        var preview = RuAgent.Protocol.Harness.AgentEditPreviewCodec.Encode(new string('a', 900), new string('b', 900))!;
        var edit = new RuAgent.Client.AgentActivityModel("act_e", RuAgent.Protocol.Harness.AgentActivityKind.Edit,
            RuAgent.Protocol.Harness.AgentActivityState.Completed, "x.ts", null, null, null, null, 1, 1,
            20, "succeeded", "Edit", 1, null, preview);
        var replay = new RuAgent.Client.AgentRunActivityReplay(
            [edit], [new RuAgent.Client.AgentRunTranscriptEntry(1, "activity", null, "act_e")]);
        var run = new RuAgent.Protocol.Harness.GetAgentRunResponse(
            "run_1", "sess_1", "ws_1", "completed", null, "standard", 1, "sha", 1, 9,
            "2026-12-12T18:40:29Z", "2026-12-12T18:41:17Z", "2026-12-12T18:41:17Z", null);

        var items = RpcDispatcher.ReplayTurnNode(new ChatReplayTurn("run_1", ["fix"], [], run, replay))["items"]!.AsArray();

        var detail = items.Single(i => i!["type"]!.GetValue<string>() == "activity")!["activity"]!["detail"]!.GetValue<string>();
        Assert.Equal(preview, detail);
        Assert.True(RuAgent.Protocol.Harness.AgentEditPreviewCodec.TryDecode(detail, out var before, out var after));
        Assert.Equal(900, before.Length);
        Assert.Equal(900, after.Length);
    }

    [Fact]
    public void A_replayed_thinking_row_keeps_the_hosts_whole_excerpt()
    {
        // Under the Host's own bound, so the Host names no stored reasoning: the excerpt is all there is.
        var thinking = new string('t', 3000);
        var row = new RuAgent.Client.AgentActivityModel("act_t", RuAgent.Protocol.Harness.AgentActivityKind.Thinking,
            RuAgent.Protocol.Harness.AgentActivityState.Completed, null, null, null, null, null, null, null,
            4000, "succeeded", null, 1, null, thinking);
        var replay = new RuAgent.Client.AgentRunActivityReplay(
            [row], [new RuAgent.Client.AgentRunTranscriptEntry(1, "activity", null, "act_t")]);
        var run = new RuAgent.Protocol.Harness.GetAgentRunResponse(
            "run_1", "sess_1", "ws_1", "completed", null, "standard", 1, "sha", 1, 9,
            "2026-12-12T18:40:29Z", "2026-12-12T18:41:17Z", "2026-12-12T18:41:17Z", null);

        var items = RpcDispatcher.ReplayTurnNode(new ChatReplayTurn("run_1", ["why"], [], run, replay))["items"]!.AsArray();

        var detail = items.Single(i => i!["type"]!.GetValue<string>() == "activity")!["activity"]!["detail"]!.GetValue<string>();
        Assert.Equal(thinking, detail);
    }

    [Fact]
    public async Task Session_get_restores_the_context_of_the_last_model_step()
    {
        var runId = "run_" + new string('a', 32);
        var payloadId = "payload_" + new string('b', 32);
        var run = JsonSerializer.Serialize(new
        {
            run_id = runId, session_id = "sess_1", workspace_id = "ws_1", status = "completed", preset = "standard",
            policy_snapshot_version = 1, policy_snapshot_sha256 = "sha", version = 1, last_sequence = 9,
            created_at = "2026-12-12T10:00:00Z", updated_at = "2026-12-12T10:00:09Z", terminal_at = "2026-12-12T10:00:09Z",
            provider_protocol = "openai_responses", context_window_tokens = 1_048_576,
        });
        var dispatcher = await CreateInitializedAsync(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            return Task.FromResult(path switch
            {
                "/agent/v1/sessions/sess_1/runs" => RpcTestHost.Json($"{{\"items\":[{run}]}}"),
                _ when path == $"/agent/v1/runs/{runId}/events" => RpcTestHost.Json(
                    $"{{\"event_type\":\"model.usage_recorded\",\"sequence\":4,\"model_step_id\":\"step_a\",\"payload_ref\":\"{payloadId}\"}}"),
                _ when path == $"/agent/v1/runs/{runId}/payloads/{payloadId}" => RpcTestHost.Json(JsonSerializer.Serialize(new
                {
                    run_id = runId, kind = "modelusage", encoding = "json", content = "{\"input_tokens\":16669,\"output_tokens\":5}",
                })),
                _ => RpcTestHost.Json("{\"status\":\"ok\",\"session\":{\"id\":\"sess_1\",\"title\":\"t\",\"messages\":[]}}"),
            });
        }, []);

        var result = await dispatcher.DispatchAsync(Req("session.get", "{\"sessionId\":\"sess_1\"}"), CancellationToken.None);

        Assert.Equal(16669, result!["context"]!["used"]!.GetValue<long>());
        Assert.Equal(1_048_576, result["context"]!["max"]!.GetValue<long>());
    }

    [Fact]
    public async Task Session_get_restores_the_speed_of_the_newest_timed_request()
    {
        var runId = "run_" + new string('a', 32);
        var timed = "payload_" + new string('b', 32);
        var untimed = "payload_" + new string('c', 32);
        var run = JsonSerializer.Serialize(new
        {
            run_id = runId, session_id = "sess_1", workspace_id = "ws_1", status = "completed", preset = "standard",
            policy_snapshot_version = 1, policy_snapshot_sha256 = "sha", version = 1, last_sequence = 9,
            created_at = "2026-12-12T10:00:00Z", updated_at = "2026-12-12T10:00:09Z", terminal_at = "2026-12-12T10:00:09Z",
        });
        var dispatcher = await CreateInitializedAsync(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            return Task.FromResult(path switch
            {
                "/agent/v1/sessions/sess_1/runs" => RpcTestHost.Json($"{{\"items\":[{run}]}}"),
                _ when path == $"/agent/v1/runs/{runId}/events" => RpcTestHost.Json(
                    $"{{\"event_type\":\"model.usage_recorded\",\"sequence\":4,\"model_step_id\":\"step_a\",\"payload_ref\":\"{timed}\"}}\n"
                    + $"{{\"event_type\":\"model.usage_recorded\",\"sequence\":7,\"model_step_id\":\"step_b\",\"payload_ref\":\"{untimed}\"}}"),
                // The newest request was not timed, so the one before it gives the speed.
                _ when path == $"/agent/v1/runs/{runId}/payloads/{untimed}" => RpcTestHost.Json(JsonSerializer.Serialize(new
                {
                    run_id = runId, kind = "modelusage", encoding = "json", content = "{\"input_tokens\":10,\"output_tokens\":408}",
                })),
                _ when path == $"/agent/v1/runs/{runId}/payloads/{timed}" => RpcTestHost.Json(JsonSerializer.Serialize(new
                {
                    run_id = runId, kind = "modelusage", encoding = "json", content = "{\"input_tokens\":10,\"output_tokens\":3136,\"generation_ms\":24336}",
                })),
                _ => RpcTestHost.Json("{\"status\":\"ok\",\"session\":{\"id\":\"sess_1\",\"title\":\"t\",\"messages\":[]}}"),
            });
        }, []);

        var result = await dispatcher.DispatchAsync(Req("session.get", "{\"sessionId\":\"sess_1\"}"), CancellationToken.None);

        Assert.Equal(128.9, result!["speed"]!.GetValue<double>(), 1);
    }

    [Fact]
    public void A_turn_without_a_record_replays_its_reply_text()
    {
        var turn = new ChatReplayTurn(null, ["hi"], ["hello"]);

        var items = RpcDispatcher.ReplayTurnNode(turn)["items"]!.AsArray();

        Assert.Equal(["user", "text"], items.Select(i => i!["type"]!.GetValue<string>()).ToArray());
    }

    [Fact]
    public async Task Model_list_groups_the_active_provider_with_its_ordered_catalog()
    {
        List<string> seen = [];
        var dispatcher = await CreateInitializedAsync(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            return Task.FromResult(path switch
            {
                "/settings" => RpcTestHost.Json("{\"status\":\"ok\",\"backend\":\"OpenAI\",\"openai_model\":\"gpt-b\",\"has_openai_api_key\":true}"),
                "/models" => RpcTestHost.Json("{\"catalog\":[{\"id\":\"gpt-a\",\"supported\":true},{\"id\":\"gpt-b\",\"supported\":true},{\"id\":\"old\",\"supported\":false}]}"),
                _ => RpcTestHost.Json("{\"status\":\"ok\",\"keys\":[],\"providers\":[]}"),
            });
        }, seen);

        var result = await dispatcher.DispatchAsync(Req("model.list"), CancellationToken.None);

        Assert.Equal("OpenAI", result!["backend"]!.GetValue<string>());
        Assert.Equal("gpt-b", result["model"]!.GetValue<string>());
        var group = Assert.Single(result["groups"]!.AsArray())!;
        Assert.Equal("openai", group["wire_choice"]!.GetValue<string>());
        Assert.True(group["current"]!.GetValue<bool>());
        var models = group["models"]!.AsArray();
        // The current model leads; unsupported models stay listed, last.
        Assert.Equal("gpt-b", models[0]!["id"]!.GetValue<string>());
        Assert.Equal("old", models[^1]!["id"]!.GetValue<string>());
        Assert.False(models[^1]!["supported"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Model_select_saves_provider_and_model_in_one_update()
    {
        string? posted = null;
        var dispatcher = await CreateInitializedAsync(async request =>
        {
            posted = await request.Content!.ReadAsStringAsync();
            return RpcTestHost.Json("{\"status\":\"ok\"}");
        });

        await dispatcher.DispatchAsync(
            Req("model.select", "{\"wireChoice\":\"anthropic\",\"model\":\"claude-x\"}"),
            CancellationToken.None);

        using var doc = JsonDocument.Parse(posted!);
        Assert.Equal("anthropic", doc.RootElement.GetProperty("backend_choice").GetString());
        Assert.Equal("claude-x", doc.RootElement.GetProperty("selected_model").GetString());
        Assert.Equal(2, doc.RootElement.EnumerateObject().Count());
    }

    [Fact]
    public async Task Reasoning_get_reports_the_levels_of_the_selected_model()
    {
        var dispatcher = await CreateInitializedAsync(request => Task.FromResult(
            request.RequestUri!.AbsolutePath == "/settings"
                ? RpcTestHost.Json("{\"status\":\"ok\",\"backend\":\"OpenAI\"}")
                : RpcTestHost.Json("{\"identity\":\"id-1\",\"selected_model\":\"gpt-a\",\"selected_effort\":\"high\",\"catalog\":[{\"id\":\"gpt-a\",\"reasoning\":{\"state\":\"supported\",\"options\":[\"low\",\"high\"]}}]}")));

        var result = await dispatcher.DispatchAsync(Req("reasoning.get"), CancellationToken.None);

        Assert.Equal("id-1", result!["identity"]!.GetValue<string>());
        Assert.Equal("gpt-a", result["model"]!.GetValue<string>());
        Assert.Equal("high", result["effort"]!.GetValue<string>());
        Assert.Equal(["low", "high"], result["options"]!.AsArray().Select(node => node!.GetValue<string>()));
    }

    [Fact]
    public async Task Reasoning_set_sends_exactly_the_three_bound_fields()
    {
        string? posted = null;
        var dispatcher = await CreateInitializedAsync(async request =>
        {
            posted = await request.Content!.ReadAsStringAsync();
            return RpcTestHost.Json("{\"status\":\"ok\"}");
        });

        await dispatcher.DispatchAsync(
            Req("reasoning.set", "{\"effort\":\"low\",\"model\":\"gpt-a\",\"identity\":\"id-1\"}"),
            CancellationToken.None);

        using var doc = JsonDocument.Parse(posted!);
        Assert.Equal(
            ["reasoning_effort", "reasoning_model", "reasoning_identity"],
            doc.RootElement.EnumerateObject().Select(property => property.Name));
        Assert.Equal("id-1", doc.RootElement.GetProperty("reasoning_identity").GetString());
    }

    [Fact]
    public async Task Reasoning_set_requires_the_displayed_identity()
    {
        var dispatcher = await CreateInitializedAsync(_ => Task.FromResult(RpcTestHost.Json("{\"status\":\"ok\"}")));

        var ex = await Assert.ThrowsAsync<RpcDispatchException>(() => dispatcher.DispatchAsync(
            Req("reasoning.set", "{\"effort\":\"low\",\"model\":\"gpt-a\"}"),
            CancellationToken.None));

        Assert.Equal(RpcProtocol.InvalidParams, ex.RpcErrorCode);
    }
}
