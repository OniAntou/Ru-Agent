using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using RuAgent.Cli.Acp;
using RuAgent.Client;
using RuAgent.Protocol.Harness;
using Xunit;

namespace RuAgent.Cli.Tests.Acp;

/// <summary>
/// <c>ru agent acp</c> (ADR 0072) driven by a scripted ACP client over in-memory stdio: the
/// handshake, a prompt with its committed reply and tool lifecycle, a one-shot permission
/// question, cancellation, and every parked state ending the prompt with a named code.
/// </summary>
public sealed class AcpServerTests
{
    private const string Run = "run_0123456789abcdef0123456789abcdef";
    private const string StepOne = "step_11111111111111111111111111111111";
    private const string StepTwo = "step_22222222222222222222222222222222";
    private const string StepThree = "step_33333333333333333333333333333333";
    private static readonly string Cwd = Path.GetTempPath();

    [Fact]
    public async Task Initialize_advertises_only_what_is_wired()
    {
        await using var acp = Harness.Start(new FakeHost());
        var result = await acp.RequestAsync("initialize", new JsonObject { ["protocolVersion"] = 1, ["clientCapabilities"] = new JsonObject() });

        Assert.Equal(1, result["protocolVersion"]!.GetValue<int>());
        var capabilities = result["agentCapabilities"]!;
        Assert.False(capabilities["loadSession"]!.GetValue<bool>());
        Assert.False(capabilities["promptCapabilities"]!["image"]!.GetValue<bool>());
        Assert.False(capabilities["mcpCapabilities"]!["http"]!.GetValue<bool>());
        Assert.Empty(result["authMethods"]!.AsArray());
        Assert.Equal(JsonValueKind.Object, (await acp.RequestAsync("authenticate", new JsonObject { ["methodId"] = "none" })).GetValueKind());
    }

    [Fact]
    public async Task A_prompt_streams_the_committed_reply_and_tool_lifecycle_then_ends_the_turn()
    {
        var host = new FakeHost();
        host.Frames.Add(Activity("act_1", "explore", "started", "Read", "src/app.cs"));
        host.Frames.Add(Activity("act_1", "explore", "started", "Read", "src/app.cs"));
        host.Frames.Add(Activity("act_1", "explore", "completed", "Read", "src/app.cs"));
        host.Frames.Add(Activity("act_2", "thinking", "completed", null, null));
        host.Frames.Add(Durable(1, "model.step_completed", payloadRef: "pay_reply"));
        host.Frames.Add(Durable(2, "model.step_completed", payloadRef: "pay_hidden", summary: "reply_advised"));
        host.Replies["pay_reply"] = "The app reads its config at startup.";
        host.Replies["pay_hidden"] = "audit only";
        await using var acp = Harness.Start(host);
        var session = await acp.NewSessionAsync();

        var result = await acp.RequestAsync("session/prompt", new JsonObject
        {
            ["sessionId"] = session,
            ["prompt"] = new JsonArray(
                new JsonObject { ["type"] = "text", ["text"] = "Explain " },
                new JsonObject { ["type"] = "resource_link", ["uri"] = "file:///src/app.cs", ["name"] = "app.cs" }),
        });

        Assert.Equal("end_turn", result["stopReason"]!.GetValue<string>());
        Assert.Equal("Explain [resource_link name=app.cs uri=file:///src/app.cs]", Assert.Single(host.Prompts));
        var updates = acp.Updates(session);
        Assert.Collection(updates,
            update =>
            {
                Assert.Equal("tool_call", update["sessionUpdate"]!.GetValue<string>());
                Assert.Equal("act_1", update["toolCallId"]!.GetValue<string>());
                Assert.Equal("read", update["kind"]!.GetValue<string>());
                Assert.Equal("Read src/app.cs", update["title"]!.GetValue<string>());
                Assert.Equal("in_progress", update["status"]!.GetValue<string>());
            },
            update =>
            {
                Assert.Equal("tool_call_update", update["sessionUpdate"]!.GetValue<string>());
                Assert.Equal("completed", update["status"]!.GetValue<string>());
            },
            update =>
            {
                Assert.Equal("agent_message_chunk", update["sessionUpdate"]!.GetValue<string>());
                Assert.Equal("The app reads its config at startup.", update["content"]!["text"]!.GetValue<string>());
            });
        acp.AssertStdoutIsProtocolOnly();
    }

    [Theory]
    [InlineData("allow-once", true)]
    [InlineData("reject-once", false)]
    [InlineData("allow-always", false)]
    public async Task A_permission_question_is_one_shot_and_anything_but_allow_once_denies(string optionId, bool allowed)
    {
        var host = new FakeHost();
        host.Frames.Add(Durable(1, "approval.requested", approvalId: "apr_0123456789abcdef0123456789abcdef", summary: "Write src/app.cs"));
        await using var acp = Harness.Start(host);
        acp.OnPermission = request =>
        {
            Assert.Equal(["allow_once", "reject_once"], request["options"]!.AsArray().Select(o => o!["kind"]!.GetValue<string>()));
            return new JsonObject { ["outcome"] = new JsonObject { ["outcome"] = "selected", ["optionId"] = optionId } };
        };
        var session = await acp.NewSessionAsync();

        var result = await acp.PromptAsync(session, "edit it");

        Assert.Equal("end_turn", result["stopReason"]!.GetValue<string>());
        Assert.Equal(("apr_0123456789abcdef0123456789abcdef", allowed), Assert.Single(host.Approvals));
    }

    [Fact]
    public async Task Cancel_releases_an_open_permission_question_and_ends_the_prompt_cancelled()
    {
        var host = new FakeHost { HoldStream = true, StatusAfterStream = "cancelled" };
        host.Frames.Add(Durable(1, "approval.requested", approvalId: "apr_0123456789abcdef0123456789abcdef"));
        await using var acp = Harness.Start(host);
        var asked = new TaskCompletionSource();
        acp.OnPermission = _ => { asked.TrySetResult(); return null; }; // never answered
        var session = await acp.NewSessionAsync();

        var prompt = acp.PromptAsync(session, "edit it");
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(10));
        acp.Notify("session/cancel", new JsonObject { ["sessionId"] = session });

        Assert.Equal("cancelled", (await prompt.WaitAsync(TimeSpan.FromSeconds(10)))["stopReason"]!.GetValue<string>());
        Assert.Contains(Run, host.Cancelled);
        Assert.Empty(host.Approvals);
    }

    [Theory]
    [InlineData("input.requested", "input_unsupported")]
    [InlineData("reconciliation.required", "reconciliation_required")]
    public async Task A_state_that_needs_a_person_cancels_the_run_and_names_why(string eventType, string code)
    {
        var host = new FakeHost();
        host.Frames.Add(Durable(1, eventType));
        await using var acp = Harness.Start(host);
        var session = await acp.NewSessionAsync();

        var error = await acp.PromptErrorAsync(session, "go");

        Assert.Equal(code, error);
        Assert.Contains(Run, host.Cancelled);
    }

    [Fact]
    public async Task A_failed_run_returns_its_code_and_a_second_prompt_is_refused()
    {
        var host = new FakeHost { StatusAfterStream = "failed", ErrorCode = "provider_quota_exhausted", HoldStream = true };
        await using var acp = Harness.Start(host);
        var session = await acp.NewSessionAsync();

        var first = acp.PromptErrorAsync(session, "one");
        await host.StreamOpened.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("prompt_in_progress", await acp.PromptErrorAsync(session, "two"));
        host.ReleaseStream();
        Assert.Equal("provider_quota_exhausted", await first.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task Refusals_are_named_and_change_nothing()
    {
        var host = new FakeHost { StartError = "workspace_trust_required" };
        await using var acp = Harness.Start(host);
        await acp.RequestAsync("initialize", new JsonObject { ["protocolVersion"] = 1 });

        Assert.Equal("mcp_servers_unsupported", await acp.ErrorAsync("session/new", new JsonObject
        {
            ["cwd"] = Cwd,
            ["mcpServers"] = new JsonArray(new JsonObject { ["name"] = "x", ["command"] = "x.exe", ["args"] = new JsonArray() }),
        }));
        Assert.Equal("invalid_cwd", await acp.ErrorAsync("session/new", new JsonObject { ["cwd"] = "relative", ["mcpServers"] = new JsonArray() }));
        Assert.Empty(host.Sessions);

        var session = await acp.NewSessionAsync(initialize: false);
        Assert.Equal("prompt_content_unsupported", await acp.ErrorAsync("session/prompt", new JsonObject
        {
            ["sessionId"] = session,
            ["prompt"] = new JsonArray(new JsonObject { ["type"] = "image", ["data"] = "AA==", ["mimeType"] = "image/png" }),
        }));
        Assert.Equal("session_not_found", await acp.PromptErrorAsync("not-a-session", "hi"));
        Assert.Equal("workspace_trust_required", await acp.PromptErrorAsync(session, "hi"));
        Assert.Equal("method_not_found", await acp.ErrorAsync("session/load", new JsonObject { ["sessionId"] = session }));
        Assert.Empty(host.Prompts);
    }

    [Fact]
    public async Task Closing_stdin_mid_prompt_cancels_the_run_and_settles_it()
    {
        var host = new FakeHost { HoldStream = true, StatusAfterStream = "cancelled" };
        var acp = Harness.Start(host);
        var session = await acp.NewSessionAsync();
        var prompt = acp.PromptAsync(session, "long work");
        await host.StreamOpened.Task.WaitAsync(TimeSpan.FromSeconds(10));

        await acp.DisposeAsync();

        Assert.Contains(Run, host.Cancelled);
        Assert.Equal("cancelled", (await prompt.WaitAsync(TimeSpan.FromSeconds(10)))["stopReason"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_prompt_that_fails_while_its_run_works_cancels_the_run()
    {
        var host = new FakeHost { ResolveError = "approval_not_pending" };
        host.Frames.Add(Durable(1, "approval.requested", approvalId: "apr_0123456789abcdef0123456789abcdef"));
        await using var acp = Harness.Start(host);
        acp.OnPermission = _ => new JsonObject { ["outcome"] = new JsonObject { ["outcome"] = "selected", ["optionId"] = "allow-once" } };
        var session = await acp.NewSessionAsync();

        Assert.Equal("approval_not_pending", await acp.PromptErrorAsync(session, "edit it"));
        Assert.Contains(Run, host.Cancelled);
    }

    [Fact]
    public async Task A_stream_that_keeps_ending_early_is_named_and_the_run_cancelled()
    {
        var host = new FakeHost { StatusAfterStream = "running" };
        await using var acp = Harness.Start(host);
        var session = await acp.NewSessionAsync();

        Assert.Equal("stream_interrupted", await acp.PromptErrorAsync(session, "go"));
        Assert.Contains(Run, host.Cancelled);
    }

    [Fact]
    public async Task A_stream_that_reconnects_while_it_progresses_is_followed_to_the_end()
    {
        var host = new FakeHost { FramesPerPass = 1 };
        for (var sequence = 1; sequence <= 6; sequence++)
            host.Frames.Add(Durable(sequence, "model.step_started"));
        await using var acp = Harness.Start(host);
        var session = await acp.NewSessionAsync();

        Assert.Equal("end_turn", (await acp.PromptAsync(session, "go"))["stopReason"]!.GetValue<string>());
        Assert.Empty(host.Cancelled);
    }

    [Fact]
    public async Task Narration_is_reply_text_and_a_question_names_the_waiting_tool()
    {
        var host = new FakeHost();
        host.Frames.Add(Activity("act_n", "narration", "completed", null, null, detail: "Checking the folder first."));
        host.Frames.Add(Activity("act_n", "narration", "completed", null, null, detail: "Checking the folder first."));
        host.Frames.Add(Activity("act_t", "terminal", "waiting", "Terminal", null, detail: "dir C:\\"));
        host.Frames.Add(Durable(1, "approval.requested", approvalId: "apr_0123456789abcdef0123456789abcdef",
            summary: "terminal_external_cwd_requires_approval"));
        await using var acp = Harness.Start(host);
        JsonObject? question = null;
        acp.OnPermission = request =>
        {
            question = request;
            return new JsonObject { ["outcome"] = new JsonObject { ["outcome"] = "cancelled" } };
        };
        var session = await acp.NewSessionAsync();

        await acp.PromptAsync(session, "list C:");

        var toolCall = question!["toolCall"]!;
        Assert.Equal("act_t", toolCall["toolCallId"]!.GetValue<string>());
        Assert.Equal("Terminal dir C:\\", toolCall["title"]!.GetValue<string>());
        Assert.False(string.IsNullOrWhiteSpace(toolCall["content"]![0]!["content"]!["text"]!.GetValue<string>()));
        var chunk = Assert.Single(acp.Updates(session), u => u["sessionUpdate"]!.GetValue<string>() == "agent_message_chunk");
        Assert.Equal("Checking the folder first.", chunk["content"]!["text"]!.GetValue<string>());
        Assert.Equal(("apr_0123456789abcdef0123456789abcdef", false), Assert.Single(host.Approvals));
    }

    [Fact]
    public async Task A_held_reply_sent_by_the_step_and_its_narration_reaches_the_client_once()
    {
        var host = new FakeHost();
        host.Frames.Add(Durable(1, "model.step_completed", payloadRef: "pay_held", summary: "completion_review_held", modelStepId: StepOne));
        host.Frames.Add(Activity(AgentActivityIdentity.NarrationForStep(StepOne), "narration", "completed", null, null, detail: "Checking the folder first."));
        host.Frames.Add(Activity(AgentActivityIdentity.NarrationForStep(StepTwo), "narration", "completed", null, null, detail: "Checking the folder first."));
        host.Frames.Add(Durable(2, "model.step_completed", payloadRef: "pay_final", summary: "completed", modelStepId: StepThree));
        host.Replies["pay_held"] = "Checking the folder first.";
        host.Replies["pay_final"] = "All done.";
        await using var acp = Harness.Start(host);
        var session = await acp.NewSessionAsync();

        var result = await acp.PromptAsync(session, "go");

        Assert.Equal("end_turn", result["stopReason"]!.GetValue<string>());
        var texts = acp.Updates(session)
            .Where(update => update["sessionUpdate"]!.GetValue<string>() == "agent_message_chunk")
            .Select(update => update["content"]!["text"]!.GetValue<string>())
            .ToArray();
        Assert.Equal(new[] { "Checking the folder first.", "Checking the folder first.", "All done." }, texts);
    }

    [Fact]
    public async Task A_held_reply_and_its_narration_pair_across_an_interleaved_narration()
    {
        var host = new FakeHost();
        host.Frames.Add(Durable(1, "model.step_completed", payloadRef: "pay_held", summary: "completion_review_held", modelStepId: StepOne));
        host.Frames.Add(Activity(AgentActivityIdentity.NarrationForStep(StepTwo), "narration", "completed", null, null, detail: "Reading the next file."));
        host.Frames.Add(Activity(AgentActivityIdentity.NarrationForStep(StepOne), "narration", "completed", null, null, detail: "Checking the folder first."));
        host.Frames.Add(Durable(2, "model.step_completed", payloadRef: "pay_final", summary: "completed", modelStepId: StepThree));
        host.Replies["pay_held"] = "Checking the folder first.";
        host.Replies["pay_final"] = "All done.";
        await using var acp = Harness.Start(host);
        var session = await acp.NewSessionAsync();

        var result = await acp.PromptAsync(session, "go");

        Assert.Equal("end_turn", result["stopReason"]!.GetValue<string>());
        var texts = acp.Updates(session)
            .Where(update => update["sessionUpdate"]!.GetValue<string>() == "agent_message_chunk")
            .Select(update => update["content"]!["text"]!.GetValue<string>())
            .ToArray();
        Assert.Equal(new[] { "Checking the folder first.", "Reading the next file.", "All done." }, texts);
    }

    [Fact]
    public async Task A_final_reply_matching_an_earlier_steps_narration_is_not_suppressed()
    {
        var host = new FakeHost();
        host.Frames.Add(Activity(AgentActivityIdentity.NarrationForStep(StepOne), "narration", "completed", null, null, detail: "All done."));
        host.Frames.Add(Durable(1, "model.step_completed", payloadRef: "pay_final", summary: "completed", modelStepId: StepTwo));
        host.Replies["pay_final"] = "All done.";
        await using var acp = Harness.Start(host);
        var session = await acp.NewSessionAsync();

        var result = await acp.PromptAsync(session, "go");

        Assert.Equal("end_turn", result["stopReason"]!.GetValue<string>());
        var texts = acp.Updates(session)
            .Where(update => update["sessionUpdate"]!.GetValue<string>() == "agent_message_chunk")
            .Select(update => update["content"]!["text"]!.GetValue<string>())
            .ToArray();
        Assert.Equal(new[] { "All done.", "All done." }, texts);
    }

    private static SseFrame Durable(long sequence, string eventType, string? payloadRef = null, string? approvalId = null,
        string? summary = null, string? modelStepId = null) => new(sequence, eventType, JsonSerializer.Serialize(new
        {
            protocol_version = 1,
            event_id = Guid.NewGuid().ToString("N"),
            run_id = Run,
            session_id = "0123456789abcdef0123456789abcdef",
            sequence,
            event_type = eventType,
            occurred_at = "2026-12-16T00:00:00Z",
            status = "running",
            safe_summary = summary ?? eventType,
            payload_ref = payloadRef,
            approval_id = approvalId,
            model_step_id = modelStepId,
        }), IsTransient: false, TransientSequence: null);

    private static SseFrame Activity(string id, string kind, string state, string? tool, string? file, string? detail = null)
    {
        var wire = new JsonObject
        {
            ["activity_id"] = id,
            ["kind"] = kind,
            ["state"] = state,
            ["safe_code"] = "ok",
        };
        if (tool is not null) wire["tool_display"] = tool;
        if (detail is not null) wire["detail"] = detail;
        if (file is not null)
        {
            wire["file_name"] = Path.GetFileName(file);
            wire["relative_path"] = file;
        }
        var data = new JsonObject { ["kind"] = "agent.activity", ["data"] = wire.ToJsonString() }.ToJsonString();
        return new SseFrame(null, "transient", data, IsTransient: true, TransientSequence: 1);
    }

    private sealed class FakeHost : IAcpHost
    {
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private long _lastDelivered;

        public List<SseFrame> Frames { get; } = [];
        public Dictionary<string, string> Replies { get; } = [];
        public List<string> Sessions { get; } = [];
        public List<string> Prompts { get; } = [];
        public List<(string, bool)> Approvals { get; } = [];
        public List<string> Cancelled { get; } = [];
        public string StatusAfterStream { get; init; } = "completed";
        public string? ErrorCode { get; init; }
        public string? StartError { get; init; }
        public string? ResolveError { get; init; }
        public int FramesPerPass { get; init; } = int.MaxValue;
        public bool HoldStream { get; init; }
        public TaskCompletionSource StreamOpened { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void ReleaseStream() => _release.TrySetResult();

        public Task<string> CreateSessionAsync(CancellationToken ct)
        {
            var id = Guid.NewGuid().ToString("N");
            lock (Sessions) Sessions.Add(id);
            return Task.FromResult(id);
        }

        public Task<string> StartRunAsync(string sessionId, string workspace, string prompt, CancellationToken ct)
        {
            if (StartError is not null) throw new AcpException(AcpProtocol.ApplicationError, StartError, StartError);
            lock (Prompts) Prompts.Add(prompt);
            return Task.FromResult(Run);
        }

        public async IAsyncEnumerable<SseFrame> ReadEventsAsync(string runId, long afterSequence, [EnumeratorCancellation] CancellationToken ct)
        {
            StreamOpened.TrySetResult();
            foreach (var frame in Frames.Where(frame => frame.DurableSequence is null || frame.DurableSequence > afterSequence)
                .Take(FramesPerPass))
            {
                _lastDelivered = Math.Max(_lastDelivered, frame.DurableSequence ?? 0);
                yield return frame;
            }
            if (HoldStream) await _release.Task.WaitAsync(ct);
        }

        public Task<AcpRunState> GetRunAsync(string runId, CancellationToken ct) =>
            Task.FromResult(Frames.Any(frame => frame.DurableSequence > _lastDelivered)
                ? new AcpRunState("running", null)
                : new AcpRunState(StatusAfterStream, ErrorCode));

        public Task<string?> ReadReplyTextAsync(string runId, string payloadRef, CancellationToken ct) =>
            Task.FromResult(Replies.TryGetValue(payloadRef, out var text) ? text : null);

        public Task ResolveApprovalAsync(string runId, string approvalId, bool allow, CancellationToken ct)
        {
            if (ResolveError is not null) throw new AcpException(AcpProtocol.ApplicationError, ResolveError, ResolveError);
            lock (Approvals) Approvals.Add((approvalId, allow));
            return Task.CompletedTask;
        }

        public Task CancelRunAsync(string runId, CancellationToken ct)
        {
            lock (Cancelled) Cancelled.Add(runId);
            ReleaseStream();
            return Task.CompletedTask;
        }
    }

    /// <summary>A scripted ACP client: writes frames to the server's stdin and reads its stdout.</summary>
    private sealed class Harness : IAsyncDisposable
    {
        private readonly LineReader _stdin = new();
        private readonly LineWriter _stdout = new();
        private readonly Task<int> _server;
        private readonly Dictionary<long, TaskCompletionSource<JsonObject>> _responses = [];
        private readonly List<JsonObject> _updates = [];
        private readonly Task _pump;
        private long _nextId;
        private bool _disposed;

        private Harness(IAcpHost host)
        {
            _server = Task.Run(() => new AcpServer(_stdin, _stdout, TextWriter.Null, host).RunAsync(CancellationToken.None));
            _pump = Task.Run(PumpAsync);
        }

        public Func<JsonObject, JsonObject?> OnPermission { get; set; } = _ =>
            new JsonObject { ["outcome"] = new JsonObject { ["outcome"] = "cancelled" } };

        public static Harness Start(IAcpHost host) => new(host);

        public async Task<string> NewSessionAsync(bool initialize = true)
        {
            if (initialize) await RequestAsync("initialize", new JsonObject { ["protocolVersion"] = 1 });
            var result = await RequestAsync("session/new", new JsonObject { ["cwd"] = Cwd, ["mcpServers"] = new JsonArray() });
            return result["sessionId"]!.GetValue<string>();
        }

        public Task<JsonObject> PromptAsync(string session, string text) =>
            RequestAsync("session/prompt", PromptParams(session, text));

        public Task<string> PromptErrorAsync(string session, string text) => ErrorAsync("session/prompt", PromptParams(session, text));

        public async Task<JsonObject> RequestAsync(string method, JsonObject parameters)
        {
            var response = await SendAsync(method, parameters);
            Assert.True(response["result"] is JsonObject, response.ToJsonString());
            return (JsonObject)response["result"]!;
        }

        public async Task<string> ErrorAsync(string method, JsonObject parameters)
        {
            var response = await SendAsync(method, parameters);
            Assert.True(response["error"] is JsonObject, response.ToJsonString());
            return response["error"]!["data"]!["code"]!.GetValue<string>();
        }

        public void Notify(string method, JsonObject parameters) =>
            _stdin.Add(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method, ["params"] = parameters }.ToJsonString());

        public IReadOnlyList<JsonObject> Updates(string session)
        {
            lock (_updates) return _updates.Where(u => u["sessionId"]!.GetValue<string>() == session)
                .Select(u => (JsonObject)u["update"]!).ToArray();
        }

        public void AssertStdoutIsProtocolOnly()
        {
            foreach (var line in _stdout.Lines)
            {
                using var document = JsonDocument.Parse(line);
                Assert.Equal("2.0", document.RootElement.GetProperty("jsonrpc").GetString());
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed) return;
            _disposed = true;
            _stdin.Complete();
            await _server.WaitAsync(TimeSpan.FromSeconds(15));
            _stdout.Dispose();
            await _pump.WaitAsync(TimeSpan.FromSeconds(5));
        }

        private static JsonObject PromptParams(string session, string text) => new()
        {
            ["sessionId"] = session,
            ["prompt"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }),
        };

        private async Task<JsonObject> SendAsync(string method, JsonObject parameters)
        {
            var waiting = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
            long id;
            lock (_responses)
            {
                id = ++_nextId;
                _responses[id] = waiting;
            }
            _stdin.Add(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = parameters }.ToJsonString());
            return await waiting.Task.WaitAsync(TimeSpan.FromSeconds(15));
        }

        private async Task PumpAsync()
        {
            await foreach (var line in _stdout.ReadAllAsync())
            {
                var message = JsonNode.Parse(line)!.AsObject();
                if (message["method"]?.GetValue<string>() == "session/update")
                {
                    lock (_updates) _updates.Add((JsonObject)message["params"]!);
                }
                else if (message["method"]?.GetValue<string>() == "session/request_permission")
                {
                    var answer = OnPermission((JsonObject)message["params"]!);
                    if (answer is not null)
                        _stdin.Add(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = message["id"]!.DeepClone(), ["result"] = answer }.ToJsonString());
                }
                else if (message["id"] is { } id && id.GetValueKind() == JsonValueKind.Number)
                {
                    TaskCompletionSource<JsonObject>? waiting;
                    lock (_responses) _responses.Remove(id.GetValue<long>(), out waiting);
                    waiting?.TrySetResult(message);
                }
            }
        }
    }

    /// <summary>stdin: lines the client writes, read by the server until the client closes it.</summary>
    private sealed class LineReader : TextReader
    {
        private readonly Channel<string> _lines = Channel.CreateUnbounded<string>();
        private string _current = string.Empty;
        private int _offset;

        public void Add(string line) => _lines.Writer.TryWrite(line + "\n");

        public void Complete() => _lines.Writer.TryComplete();

        public override async ValueTask<int> ReadAsync(Memory<char> buffer, CancellationToken cancellationToken = default)
        {
            if (_offset >= _current.Length)
            {
                if (!await _lines.Reader.WaitToReadAsync(cancellationToken)) return 0;
                _current = await _lines.Reader.ReadAsync(cancellationToken);
                _offset = 0;
            }
            var count = Math.Min(buffer.Length, _current.Length - _offset);
            _current.AsMemory(_offset, count).CopyTo(buffer);
            _offset += count;
            return count;
        }
    }

    /// <summary>stdout: every line the server writes, kept for the purity check and streamed to the client.</summary>
    private sealed class LineWriter : TextWriter
    {
        private readonly Channel<string> _lines = Channel.CreateUnbounded<string>();
        private readonly StringBuilder _pending = new();
        private readonly List<string> _all = [];

        public override Encoding Encoding => Encoding.UTF8;

        public IReadOnlyList<string> Lines
        {
            get { lock (_all) return _all.ToArray(); }
        }

        public IAsyncEnumerable<string> ReadAllAsync() => _lines.Reader.ReadAllAsync();

        public override void Write(char value)
        {
            lock (_pending)
            {
                if (value == '\n')
                {
                    var line = _pending.ToString().TrimEnd('\r');
                    _pending.Clear();
                    lock (_all) _all.Add(line);
                    _lines.Writer.TryWrite(line);
                }
                else _pending.Append(value);
            }
        }

        public override void Write(string? value)
        {
            foreach (var c in value ?? string.Empty) Write(c);
        }

        public override void WriteLine(string? value)
        {
            Write(value);
            Write('\n');
        }

        public override Task WriteLineAsync(string? value)
        {
            WriteLine(value);
            return Task.CompletedTask;
        }

        public override Task FlushAsync() => Task.CompletedTask;

        protected override void Dispose(bool disposing)
        {
            _lines.Writer.TryComplete();
            base.Dispose(disposing);
        }
    }
}
