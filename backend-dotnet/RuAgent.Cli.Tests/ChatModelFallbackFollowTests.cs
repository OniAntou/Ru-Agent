using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RuAgent.Cli;
using Xunit;

namespace RuAgent.Cli.Tests;

/// <summary>
/// A terminal chat follows the user's model fallback chain (ADR 0066) end to end: the prompt's
/// run fails on a limit, the chat names it to the Host, follows the run the Host created and
/// stays on that model at the chain's effort.
/// </summary>
public sealed class ChatModelFallbackFollowTests
{
    private const string SessionId = "sess_existing";
    private static readonly string FailedRun = "run_" + new string('a', 32);
    private static readonly string FallbackRun = "run_" + new string('b', 32);

    [Fact]
    public async Task A_limit_failure_starts_the_fallback_run_and_keeps_the_chat_on_its_model_and_effort()
    {
        using var host = new Host();
        using var http = new HttpClient(host);
        using var output = new StringWriter();
        using var errors = new StringWriter();
        using var input = new StringReader("pay for this\n");
        using var commands = new AgentCommands(ChatTestSession.Value, http, output, errors, input);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));

        await commands.ChatAsync(new ChatCommand(Path.GetTempPath(), SessionId, "standard", Json: false), deadline.Token);

        Assert.DoesNotContain("settlement", errors.ToString(), StringComparison.Ordinal);
        Assert.Equal(FailedRun, host.FallbackOf);
        Assert.True(host.FollowedFallback);
        Assert.Contains(host.SettingsSaves, save =>
            save["backend_choice"]?.GetValue<string>() == "Anthropic" && save["selected_model"]?.GetValue<string>() == "model-b");
        Assert.Contains(host.SettingsSaves, save =>
            save["reasoning_effort"]?.GetValue<string>() == "low"
            && save["reasoning_model"]?.GetValue<string>() == "model-b"
            && save["reasoning_identity"]?.GetValue<string>() == "identity-1");
    }

    private sealed class Host : HttpMessageHandler
    {
        private readonly object _gate = new();
        private bool _fallbackCreated;

        public string? FallbackOf { get; private set; }
        public bool FollowedFallback { get; private set; }
        public List<JsonObject> SettingsSaves { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            lock (_gate) return Handle(request, body);
        }

        private HttpResponseMessage Handle(HttpRequestMessage request, string? body)
        {
            var path = request.RequestUri!.AbsolutePath;
            var post = request.Method == HttpMethod.Post;
            if (path == "/settings" && post)
            {
                SettingsSaves.Add(JsonNode.Parse(body!)!.AsObject());
                return Json(new { status = "ok" });
            }

            if (path == "/settings")
            {
                return _fallbackCreated
                    ? Json(new { status = "ok", backend = "Anthropic", anthropic_model = "model-b", backend_choice = "Anthropic", selected_model = "model-b" })
                    : Json(new { status = "ok", backend = "OpenAI", openai_model = "model-a" });
            }

            if (path == "/models")
            {
                return Json(new
                {
                    identity = "identity-1", selected_model = _fallbackCreated ? "model-b" : "model-a", selected_effort = "default",
                    catalog = new[]
                    {
                        new { id = "model-b", reasoning = new { state = "levels", options = new[] { "low", "high" } } },
                    },
                });
            }

            if (path == "/agent/v1/policies" && post)
                return Json(new { session_id = SessionId, preset = "standard", version = 1 });
            if (post && path is "/agent/v1/runs" or "/agent/v1/runs/selected")
            {
                var created = JsonNode.Parse(body!)!.AsObject();
                if (created["fallback_of_run_id"]?.GetValue<string>() is { } of)
                {
                    FallbackOf = of;
                    _fallbackCreated = true;
                    return Json(FallbackRunBody(terminal: false), HttpStatusCode.Created);
                }

                return Json(Run(FailedRun, "running", null), HttpStatusCode.Created);
            }

            if (path == $"/agent/v1/runs/{FailedRun}")
            {
                var failed = Run(FailedRun, "failed", "provider_payment_required");
                if (!_fallbackCreated) failed["model_fallback_available"] = true;
                return Json(failed);
            }

            if (path == $"/agent/v1/runs/{FallbackRun}") return Json(FallbackRunBody(terminal: true));
            if (path == $"/agent/v1/runs/{FailedRun}/events") return Events(FailedRun, "failed", "provider_payment_required");
            if (path == $"/agent/v1/runs/{FallbackRun}/events")
            {
                FollowedFallback = true;
                return Events(FallbackRun, "completed", null);
            }

            return Json(new { status = "ok", items = Array.Empty<object>(), models = Array.Empty<object>() });
        }

        private static JsonObject FallbackRunBody(bool terminal)
        {
            var run = Run(FallbackRun, terminal ? "completed" : "running", null);
            run["provider_backend"] = "Anthropic";
            run["provider_model"] = "model-b";
            run["model_fallback"] = new JsonObject
            {
                ["of_run_id"] = FailedRun, ["hop"] = 1, ["source_code"] = "provider_payment_required", ["reasoning_effort"] = "low",
            };
            return run;
        }

        private static JsonObject Run(string runId, string status, string? errorCode)
        {
            var terminal = status is "failed" or "completed";
            return new JsonObject
            {
                ["run_id"] = runId, ["session_id"] = SessionId, ["workspace_id"] = "ws_" + new string('c', 32),
                ["status"] = status, ["history_wait_kind"] = null, ["preset"] = "standard",
                ["policy_snapshot_version"] = 1, ["policy_snapshot_sha256"] = new string('d', 64), ["version"] = 1,
                ["last_sequence"] = terminal ? 1 : 0, ["created_at"] = "2026-12-10T00:00:00Z", ["updated_at"] = "2026-12-10T00:00:00Z",
                ["terminal_at"] = terminal ? "2026-12-10T00:00:01Z" : null, ["terminal_error_code"] = errorCode,
            };
        }

        private static HttpResponseMessage Events(string runId, string status, string? errorCode)
        {
            var frame = JsonSerializer.Serialize(new
            {
                protocol_version = 1, event_id = "evt_" + new string(runId[^1], 32),
                run_id = runId, session_id = SessionId, sequence = 1,
                event_type = "run.state_changed", occurred_at = "2026-12-10T00:00:01Z",
                status, terminal_error_code = errorCode, safe_summary = status,
            });
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent($"id: 1\ndata: {frame}\n\n", Encoding.UTF8, "text/event-stream"),
            };
        }

        private static HttpResponseMessage Json(object body, HttpStatusCode code = HttpStatusCode.OK) =>
            new(code)
            {
                Content = new StringContent(body is JsonNode node ? node.ToJsonString() : JsonSerializer.Serialize(body),
                    Encoding.UTF8, "application/json"),
            };
    }
}
