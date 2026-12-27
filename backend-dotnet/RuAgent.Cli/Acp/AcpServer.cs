using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using RuAgent.Cli.Rpc;
using RuAgent.Client;
using RuAgent.Protocol.Harness;

namespace RuAgent.Cli.Acp;

public static class AcpProtocol
{
    /// <summary>ACP v1, the one version this server speaks.</summary>
    public const int Version = 1;

    public const int InvalidRequest = -32600;
    public const int MethodNotFound = -32601;
    public const int InvalidParams = -32602;
    public const int InternalError = -32603;
    public const int ApplicationError = -32000;
}

/// <summary>
/// <c>ru agent acp</c>: an Agent Client Protocol (v1) server over stdio for automation (ADR 0072).
/// It is a thin translator onto the Public Host, beside <c>ru agent rpc</c>: sessions, text
/// prompts, committed replies, a generic tool lifecycle, one-shot permission requests and
/// cancellation. Preset and workspace trust come only from the spawn flags; the client gets no
/// file system, terminal or MCP surface, and stdout carries protocol frames only.
/// </summary>
public sealed class AcpServer
{
    private const int MaximumStreamResumes = 3;

    private readonly TextReader _input;
    private readonly TextWriter _output;
    private readonly TextWriter _log;
    private readonly IAcpHost _host;
    private readonly Channel<JsonObject> _outbound = Channel.CreateBounded<JsonObject>(
        new BoundedChannelOptions(RpcProtocol.MaxOutboundMessages) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
    private readonly ConcurrentDictionary<string, AcpSession> _sessions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonElement?>> _pendingRequests = new();
    private readonly ConcurrentDictionary<Task, byte> _prompts = new();
    private readonly CancellationTokenSource _closing = new();
    private long _nextRequestId;
    private bool _initialized;

    public AcpServer(TextReader input, TextWriter output, TextWriter log, IAcpHost host)
    {
        _input = input ?? throw new ArgumentNullException(nameof(input));
        _output = output ?? throw new ArgumentNullException(nameof(output));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _host = host ?? throw new ArgumentNullException(nameof(host));
    }

    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _closing.Token);
        var writer = WriterLoopAsync();
        var reader = new RpcFrameReader(_input, RpcProtocol.MaxFrameBytes);
        try
        {
            while (true)
            {
                var frame = await reader.ReadFrameAsync(cancellationToken).ConfigureAwait(false);
                if (frame.Status == RpcFrameStatus.EndOfInput) break;
                if (frame.Status == RpcFrameStatus.TooLarge)
                {
                    await SendAsync(Error(null, AcpProtocol.InvalidRequest, "request_too_large", "frame exceeds 1 MiB.")).ConfigureAwait(false);
                    continue;
                }
                if (string.IsNullOrWhiteSpace(frame.Line)) continue;
                await HandleFrameAsync(frame.Line, linked.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        finally
        {
            // The client is gone: no prompt can be answered, so its runs are cancelled rather
            // than left working or parked on a permission nobody will give.
            // Each prompt then settles from its run's state; only one still stuck after that is
            // torn down by the closing token.
            foreach (var session in _sessions.Values) await session.CancelAsync(_host).ConfigureAwait(false);
            foreach (var pending in _pendingRequests.Values) pending.TrySetResult(null);
            if (!await SettledAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false))
            {
                _closing.Cancel();
                await SettledAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            _outbound.Writer.TryComplete();
            await writer.ConfigureAwait(false);
        }
        return 0;
    }

    private async Task<bool> SettledAsync(TimeSpan timeout)
    {
        try
        {
            await Task.WhenAll(_prompts.Keys).WaitAsync(timeout).ConfigureAwait(false);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    private async Task HandleFrameAsync(string line, CancellationToken ct)
    {
        JsonElement message;
        try
        {
            using var document = JsonDocument.Parse(line);
            message = document.RootElement.Clone();
        }
        catch (JsonException)
        {
            await SendAsync(Error(null, -32700, "parse_error", "frame is not JSON.")).ConfigureAwait(false);
            return;
        }

        if (message.ValueKind != JsonValueKind.Object)
        {
            await SendAsync(Error(null, AcpProtocol.InvalidRequest, "invalid_request", "frame is not a JSON-RPC object.")).ConfigureAwait(false);
            return;
        }

        var id = message.TryGetProperty("id", out var idElement) && idElement.ValueKind is JsonValueKind.Number or JsonValueKind.String
            ? JsonNode.Parse(idElement.GetRawText()) : null;
        if (!message.TryGetProperty("method", out var methodElement) || methodElement.ValueKind != JsonValueKind.String)
        {
            // A response to one of this server's requests (session/request_permission).
            if (idElement.ValueKind == JsonValueKind.Number && idElement.TryGetInt64(out var responseId)
                && _pendingRequests.TryRemove(responseId, out var waiting))
                waiting.TrySetResult(message.TryGetProperty("result", out var result) ? result.Clone() : null);
            return;
        }

        var method = methodElement.GetString()!;
        var parameters = message.TryGetProperty("params", out var p) && p.ValueKind == JsonValueKind.Object ? p.Clone() : default;
        if (method == "session/prompt" && id is not null)
        {
            // A prompt stays open while the run works; the read loop keeps serving cancel and
            // permission answers meanwhile.
            var task = Task.Run(() => RespondAsync(id, () => PromptAsync(parameters, ct)), CancellationToken.None);
            _prompts.TryAdd(task, 0);
            _ = task.ContinueWith(done => _prompts.TryRemove(done, out _), TaskScheduler.Default);
            return;
        }

        if (method == "session/cancel")
        {
            if (Text(parameters, "sessionId") is { } cancelled && _sessions.TryGetValue(cancelled, out var session))
                await session.CancelAsync(_host).ConfigureAwait(false);
            return;
        }

        if (id is null) return; // Other notifications carry nothing this server acts on.
        await RespondAsync(id, () => DispatchAsync(method, parameters, ct)).ConfigureAwait(false);
    }

    private async Task RespondAsync(JsonNode id, Func<Task<JsonNode>> handler)
    {
        try
        {
            var result = await handler().ConfigureAwait(false);
            await SendAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone(), ["result"] = result }).ConfigureAwait(false);
        }
        catch (AcpException ex)
        {
            await SendAsync(Error(id, ex.RpcCode, ex.Code, ex.Message)).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            await SendAsync(Error(id, AcpProtocol.ApplicationError, "server_closing", "The server is shutting down.")).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.WriteLine($"acp internal_error: {ex.GetType().Name}: {ex.Message}");
            await SendAsync(Error(id, AcpProtocol.InternalError, "internal_error", "The request could not be completed.")).ConfigureAwait(false);
        }
    }

    private async Task<JsonNode> DispatchAsync(string method, JsonElement parameters, CancellationToken ct)
    {
        if (method == "initialize") return Initialize();
        if (!_initialized) throw new AcpException(AcpProtocol.InvalidRequest, "not_initialized", "initialize must be called first.");
        return method switch
        {
            // No authentication methods are advertised; the call is a no-op the spec allows.
            "authenticate" => new JsonObject(),
            "session/new" => await NewSessionAsync(parameters, ct).ConfigureAwait(false),
            _ => throw new AcpException(AcpProtocol.MethodNotFound, "method_not_found", $"{method} is not supported."),
        };
    }

    private JsonNode Initialize()
    {
        _initialized = true;
        return new JsonObject
        {
            ["protocolVersion"] = AcpProtocol.Version,
            ["agentInfo"] = new JsonObject
            {
                ["name"] = "ru",
                ["version"] = typeof(AcpServer).Assembly.GetName().Version?.ToString() ?? "0.0.0",
            },
            // Advertise only what is wired: no load/list/resume, no MCP from the client, text prompts only.
            ["agentCapabilities"] = new JsonObject
            {
                ["loadSession"] = false,
                ["promptCapabilities"] = new JsonObject { ["image"] = false, ["audio"] = false, ["embeddedContext"] = false },
                ["mcpCapabilities"] = new JsonObject { ["http"] = false, ["sse"] = false },
            },
            ["authMethods"] = new JsonArray(),
        };
    }

    private async Task<JsonNode> NewSessionAsync(JsonElement parameters, CancellationToken ct)
    {
        var cwd = Text(parameters, "cwd");
        if (string.IsNullOrWhiteSpace(cwd) || !Path.IsPathFullyQualified(cwd) || cwd.Length > AgentCliParser.MaxWorkspacePathLength)
            throw new AcpException(AcpProtocol.InvalidParams, "invalid_cwd", "cwd must be an absolute path.");
        if (!Directory.Exists(cwd))
            throw new AcpException(AcpProtocol.InvalidParams, "invalid_cwd", "cwd does not exist.");
        // Client MCP servers would add tools behind the user's own configuration; they are refused,
        // never silently dropped.
        if (parameters.TryGetProperty("mcpServers", out var servers) && servers.ValueKind == JsonValueKind.Array
            && servers.GetArrayLength() > 0)
            throw new AcpException(AcpProtocol.InvalidParams, "mcp_servers_unsupported",
                "Ru uses its own MCP configuration; client MCP servers are not accepted.");

        var sessionId = await _host.CreateSessionAsync(ct).ConfigureAwait(false);
        _sessions[sessionId] = new AcpSession(sessionId, cwd);
        return new JsonObject { ["sessionId"] = sessionId };
    }

    private async Task<JsonNode> PromptAsync(JsonElement parameters, CancellationToken ct)
    {
        if (!_initialized) throw new AcpException(AcpProtocol.InvalidRequest, "not_initialized", "initialize must be called first.");
        var sessionId = Text(parameters, "sessionId");
        if (sessionId is null || !_sessions.TryGetValue(sessionId, out var session))
            throw new AcpException(AcpProtocol.InvalidParams, "session_not_found", "Unknown sessionId.");
        var prompt = AcpPromptText.Build(parameters);
        if (!session.TryBegin())
            throw new AcpException(AcpProtocol.InvalidRequest, "prompt_in_progress", "This session already has a prompt in progress.");
        try
        {
            var runId = await _host.StartRunAsync(session.Id, session.Cwd, prompt, ct).ConfigureAwait(false);
            if (await session.AttachRunAsync(runId, _host).ConfigureAwait(false))
                return Stop("cancelled");
            var follow = new RunFollow(runId);
            try
            {
                return await FollowRunAsync(session, follow, ct).ConfigureAwait(false);
            }
            catch when (!follow.Ended)
            {
                // The prompt is answered while its run still works (a failed read, an approval
                // the Host refused, shutdown): stop the run rather than leave it beside the
                // session's next prompt, possibly parked on a question nobody will answer.
                await TryCancelRunAsync(runId).ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            session.End();
        }
    }

    private async Task<JsonNode> FollowRunAsync(AcpSession session, RunFollow follow, CancellationToken ct)
    {
        var runId = follow.RunId;
        var tools = new Dictionary<string, ToolRow>(StringComparer.Ordinal);
        var narrated = new HashSet<string>(StringComparer.Ordinal);
        var replies = new ReplyDelivery();
        long after = 0;
        var emptyPasses = 0;
        while (true)
        {
            var progressed = false;
            try
            {
                await foreach (var frame in _host.ReadEventsAsync(runId, after, ct).ConfigureAwait(false))
                {
                    progressed = true;
                    if (frame.IsTransient)
                    {
                        if (AgentActivityModel.TryParse(frame, out var activity) && activity is not null)
                            await PublishActivityAsync(session, tools, narrated, replies, activity).ConfigureAwait(false);
                        continue;
                    }

                    await HandleDurableAsync(session, runId, tools, replies, frame, ct).ConfigureAwait(false);
                    // Advanced only once the event is handled, so a stream that breaks while a
                    // permission question or reply read is in flight replays that event.
                    if (frame.DurableSequence is { } sequence && sequence > after) after = sequence;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException && !ct.IsCancellationRequested)
            {
                // A dropped stream is resumed from the last handled event, like a clean end.
            }

            var state = await _host.GetRunAsync(runId, ct).ConfigureAwait(false);
            switch (state.Status)
            {
                case "completed":
                    follow.Ended = true;
                    return Stop("end_turn");
                case "cancelled" or "interrupted" when session.CancelRequested:
                    follow.Ended = true;
                    return Stop("cancelled");
                case "failed" or "cancelled" or "interrupted":
                    // No silent substitution: a limit failure is returned with its code. A model
                    // fallback (ADR 0066) is a new run a client asks for, so none is started here.
                    follow.Ended = true;
                    var code = state.ErrorCode ?? "run_" + state.Status;
                    throw new AcpException(AcpProtocol.ApplicationError, code, $"The run ended {state.Status}: {code}.");
            }

            // Only passes that bring nothing count against the budget, so a long run whose
            // stream reconnects now and then is followed to its end.
            emptyPasses = progressed ? 0 : emptyPasses + 1;
            if (emptyPasses > MaximumStreamResumes)
                throw new AcpException(AcpProtocol.ApplicationError, "stream_interrupted", "The run's event stream ended before the run did.");
            await Task.Delay(300, ct).ConfigureAwait(false);
        }
    }

    private async Task HandleDurableAsync(AcpSession session, string runId, Dictionary<string, ToolRow> tools,
        ReplyDelivery replies, SseFrame frame, CancellationToken ct)
    {
        HarnessSafeEventEnvelope? envelope;
        try { envelope = JsonSerializer.Deserialize<HarnessSafeEventEnvelope>(frame.Data); }
        catch (JsonException) { return; }
        if (envelope is null) return;
        switch (envelope.EventType)
        {
            // A suppressed reply (`*_advised`) is audit-only and is never shown.
            case "model.step_completed" when envelope.PayloadRef is { Length: > 0 } payload
                && envelope.SafeSummary?.EndsWith("_advised", StringComparison.Ordinal) != true:
                if (await _host.ReadReplyTextAsync(runId, payload, ct).ConfigureAwait(false) is { } text
                    && replies.TakeReply(envelope.ModelStepId, text))
                    await MessageAsync(session, text).ConfigureAwait(false);
                break;
            case "approval.requested" when envelope.ApprovalId is { Length: > 0 } approvalId:
                var allow = await AskPermissionAsync(session, approvalId, envelope.SafeSummary, tools).ConfigureAwait(false);
                // A cancel while the question was open already stopped the run.
                if (!session.CancelRequested)
                    await _host.ResolveApprovalAsync(runId, approvalId, allow, ct).ConfigureAwait(false);
                break;
            // ACP carries no question to a person, and a reconciliation needs one: the run is
            // cancelled and the prompt ends with the reason instead of waiting forever.
            case "input.requested":
                await TryCancelRunAsync(runId).ConfigureAwait(false);
                throw new AcpException(AcpProtocol.ApplicationError, "input_unsupported",
                    "The agent asked the user a question, which this ACP client cannot answer; the run was cancelled.");
            case "reconciliation.required":
                await TryCancelRunAsync(runId).ConfigureAwait(false);
                throw new AcpException(AcpProtocol.ApplicationError, "reconciliation_required",
                    "The workspace changed outside the run and needs the user's review; the run was cancelled.");
        }
    }

    private async Task<bool> AskPermissionAsync(AcpSession session, string approvalId, string? reasonCode, Dictionary<string, ToolRow> tools)
    {
        var requestId = Interlocked.Increment(ref _nextRequestId);
        var waiting = new TaskCompletionSource<JsonElement?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingRequests[requestId] = waiting;
        using var cancelled = session.OnCancel(() => waiting.TrySetResult(null));
        // The safe event names no tool call, so the question is tied to the one tool row that
        // waits, when exactly one does; otherwise it stands on its own under the approval id.
        var waitingRows = tools.Where(row => row.Value.State == AgentActivityState.Waiting).Take(2).ToArray();
        var reason = AgentApprovalCopy.Render(reasonCode);
        var toolCall = waitingRows.Length == 1
            ? new JsonObject { ["toolCallId"] = waitingRows[0].Key, ["title"] = waitingRows[0].Value.Title }
            : new JsonObject { ["toolCallId"] = approvalId, ["title"] = reason };
        toolCall["status"] = "pending";
        toolCall["content"] = new JsonArray(new JsonObject
        {
            ["type"] = "content",
            ["content"] = new JsonObject { ["type"] = "text", ["text"] = reason },
        });
        await SendAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = requestId,
            ["method"] = "session/request_permission",
            ["params"] = new JsonObject
            {
                ["sessionId"] = session.Id,
                ["toolCall"] = toolCall,
                // One-shot choices only: an ACP answer is never remembered as a grant.
                ["options"] = new JsonArray
                {
                    new JsonObject { ["optionId"] = "allow-once", ["name"] = "Allow once", ["kind"] = "allow_once" },
                    new JsonObject { ["optionId"] = "reject-once", ["name"] = "Reject", ["kind"] = "reject_once" },
                },
            },
        }).ConfigureAwait(false);
        var result = await waiting.Task.ConfigureAwait(false);
        _pendingRequests.TryRemove(requestId, out _);
        // Anything but an explicit allow-once (an error, a cancel, an unknown option) is a denial.
        return result is { ValueKind: JsonValueKind.Object } answer
            && answer.TryGetProperty("outcome", out var outcome) && outcome.ValueKind == JsonValueKind.Object
            && Text(outcome, "outcome") == "selected" && Text(outcome, "optionId") == "allow-once";
    }

    private async Task PublishActivityAsync(AcpSession session, Dictionary<string, ToolRow> tools, HashSet<string> narrated,
        ReplyDelivery replies, AgentActivityModel activity)
    {
        // What the model says between tool calls reaches the client as reply text, once per step.
        if (activity.Kind == AgentActivityKind.Narration)
        {
            if (!string.IsNullOrWhiteSpace(activity.Detail) && narrated.Add(activity.ActivityId)
                && replies.TakeNarration(activity.ActivityId, activity.Detail!))
                await MessageAsync(session, activity.Detail!).ConfigureAwait(false);
            return;
        }

        if (AcpToolKinds.For(activity) is not { } kind) return;
        var status = activity.State switch
        {
            AgentActivityState.Waiting => "pending",
            AgentActivityState.Completed => "completed",
            AgentActivityState.Failed => "failed",
            _ => "in_progress",
        };
        var known = tools.TryGetValue(activity.ActivityId, out var previous);
        if (known && previous!.State == activity.State) return;
        var title = known ? previous!.Title : AcpToolKinds.Title(activity);
        tools[activity.ActivityId] = new ToolRow(activity.State, title);
        var update = new JsonObject
        {
            ["sessionUpdate"] = known ? "tool_call_update" : "tool_call",
            ["toolCallId"] = activity.ActivityId,
            ["status"] = status,
        };
        if (!known)
        {
            update["title"] = title;
            update["kind"] = kind;
        }
        await UpdateAsync(session, update).ConfigureAwait(false);
    }

    private Task MessageAsync(AcpSession session, string text) => UpdateAsync(session, new JsonObject
    {
        ["sessionUpdate"] = "agent_message_chunk",
        ["content"] = new JsonObject { ["type"] = "text", ["text"] = text },
    });

    private async Task TryCancelRunAsync(string runId)
    {
        try { await _host.CancelRunAsync(runId, CancellationToken.None).ConfigureAwait(false); }
        // A run that already ended cannot be cancelled; that is the outcome wanted.
        catch (Exception ex) when (ex is AcpException or AgentApiException or HttpRequestException) { }
    }

    /// <summary>
    /// A held or steer-continued step commits a client-readable assistant payload and then
    /// settles the same sentence as a narration row (ADR 0074). Both streams may carry it in
    /// either order and other rows may interleave, so the pair is matched by model step, not by
    /// adjacency or text alone: the durable event names its model step and its narration row's
    /// activity id is derived from that step. A narration with the same text from another step
    /// still reaches the client, and a later reply with the same text is never dropped.
    /// </summary>
    private sealed class ReplyDelivery
    {
        private const int MaximumPending = 64;
        private readonly Dictionary<string, string> _awaitingNarration = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _awaitingReply = new(StringComparer.Ordinal);
        private readonly Queue<string> _narrationOrder = new();
        private readonly Queue<string> _replyOrder = new();

        public bool TakeReply(string? modelStepId, string text)
        {
            if (string.IsNullOrEmpty(modelStepId)) return true;
            var narrationId = AgentActivityIdentity.NarrationForStep(modelStepId);
            if (_awaitingNarration.Remove(narrationId, out var narrated)
                && string.Equals(narrated, text, StringComparison.Ordinal))
                return false;
            Remember(_awaitingReply, _replyOrder, narrationId, text);
            return true;
        }

        public bool TakeNarration(string activityId, string text)
        {
            if (_awaitingReply.Remove(activityId, out var replied)
                && string.Equals(replied, text, StringComparison.Ordinal))
                return false;
            Remember(_awaitingNarration, _narrationOrder, activityId, text);
            return true;
        }

        private static void Remember(Dictionary<string, string> pending, Queue<string> order,
            string key, string text)
        {
            if (!pending.ContainsKey(key)) order.Enqueue(key);
            pending[key] = text;
            while (pending.Count > MaximumPending && order.Count > 0)
                pending.Remove(order.Dequeue());
        }
    }

    private sealed record ToolRow(AgentActivityState State, string Title);

    private sealed class RunFollow(string runId)
    {
        public string RunId { get; } = runId;

        /// <summary>The run reached a terminal state, so nothing is left to cancel.</summary>
        public bool Ended { get; set; }
    }

    private Task UpdateAsync(AcpSession session, JsonObject update) => SendAsync(new JsonObject
    {
        ["jsonrpc"] = "2.0",
        ["method"] = "session/update",
        ["params"] = new JsonObject { ["sessionId"] = session.Id, ["update"] = update },
    });

    private async Task SendAsync(JsonObject message) =>
        await _outbound.Writer.WriteAsync(message).ConfigureAwait(false);

    private async Task WriterLoopAsync()
    {
        await foreach (var message in _outbound.Reader.ReadAllAsync().ConfigureAwait(false))
            await RpcFrameCodec.WriteFrameAsync(_output, message, CancellationToken.None).ConfigureAwait(false);
    }

    private static JsonObject Stop(string reason) => new() { ["stopReason"] = reason };

    private static JsonObject Error(JsonNode? id, int code, string ruCode, string message) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id?.DeepClone(),
        ["error"] = new JsonObject
        {
            ["code"] = code,
            ["message"] = $"{ruCode}: {message}",
            ["data"] = new JsonObject { ["code"] = ruCode },
        },
    };

    internal static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
