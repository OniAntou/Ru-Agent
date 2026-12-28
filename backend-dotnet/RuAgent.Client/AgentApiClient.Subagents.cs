using System.Globalization;
using System.Text;
using System.Text.Json;
using RuAgent.Protocol.Harness;
using RuAgent.Protocol.Subagents;

namespace RuAgent.Client;

public sealed partial class AgentApiClient
{
    public Task<SubagentListResponse> ListSubagentsAsync(string rootRunId, CancellationToken ct = default) =>
        SendSubagentRequestAsync<SubagentListResponse>(rootRunId, null, "", HttpMethod.Get, null, ct);

    public Task<SubagentDetailResponse> GetSubagentAsync(string rootRunId, string agentId,
        long? resultVersion = null, int offset = 0, int limit = 32768, CancellationToken ct = default)
    {
        if (resultVersion is < 1 or > 3 || offset < 0 || limit is < 4 or > 32768 || resultVersion is null && offset != 0)
            throw new AgentApiException("invalid_subagent_arguments", "Invalid result page");
        var query = resultVersion is null ? "" : FormattableString.Invariant($"?result_version={resultVersion}&offset={offset}&limit={limit}");
        return SendSubagentRequestAsync<SubagentDetailResponse>(rootRunId, agentId, query, HttpMethod.Get, null, ct);
    }

    /// <summary>Read-only proposed files for one coding result; applying stays a parent-agent action.</summary>
    public Task<SubagentChangesResponse> GetSubagentChangesAsync(string rootRunId, string agentId,
        long resultVersion, CancellationToken ct = default)
    {
        if (resultVersion is < 1 or > 3)
            throw new AgentApiException("invalid_subagent_arguments", "Invalid result version");
        return SendSubagentRequestAsync<SubagentChangesResponse>(rootRunId, agentId,
            FormattableString.Invariant($"/changes?result_version={resultVersion}"), HttpMethod.Get, null, ct);
    }

    /// <summary>
    /// Pins the model and effort the child's next attempt starts with (ADR 0022 amendment);
    /// the running attempt keeps its own. Returns the child's row with the pending choice.
    /// </summary>
    public Task<SubagentDetailResponse> SetSubagentModelAsync(string rootRunId, string agentId,
        string backend, string model, string? reasoningEffort = null, CancellationToken ct = default) =>
        SendSubagentRequestAsync<SubagentDetailResponse>(rootRunId, agentId, "/model", HttpMethod.Put,
            new SubagentModelRequest(backend, model, reasoningEffort), ct);

    /// <summary>Drops the pending choice: the next attempt keeps the last attempt's pin.</summary>
    public Task<SubagentDetailResponse> ClearSubagentModelAsync(string rootRunId, string agentId, CancellationToken ct = default) =>
        SendSubagentRequestAsync<SubagentDetailResponse>(rootRunId, agentId, "/model", HttpMethod.Delete, null, ct);

    /// <summary>
    /// Stops one child, as the main agent's agent_cancel does; the root and siblings keep running.
    /// Returns the child's row.
    /// </summary>
    public Task<SubagentDetailResponse> CancelSubagentAsync(string rootRunId, string agentId, CancellationToken ct = default) =>
        SendSubagentRequestAsync<SubagentDetailResponse>(rootRunId, agentId, "/cancel", HttpMethod.Post, null, ct);

    /// <summary>
    /// Soft-stops the child's current attempt without setting the terminal cancellation
    /// tombstone, so a later follow-up can continue it under the same family and policy. A child
    /// that already ended is an accepted no-op (<c>Interrupted == false</c>); the detail is read
    /// under its creating root even when addressed through a later root of the same chat.
    /// </summary>
    public Task<SubagentInterruptResponse> InterruptSubagentAsync(string rootRunId, string agentId, CancellationToken ct = default) =>
        SendSubagentRequestAsync<SubagentInterruptResponse>(rootRunId, agentId, "/interrupt", HttpMethod.Post, null, ct);

    /// <summary>
    /// Queues the user's durable follow-up for a visible child through the same inbox the main
    /// agent uses. The answer reports <c>Delivery == "queued"</c>: the child reads it at its next
    /// step boundary, or a continuation attempt starts after the current attempt ends. It never
    /// grants permissions, and a canceled child or one with no attempts left is refused with
    /// its named error code.
    /// </summary>
    public Task<SubagentMessageResponse> SendSubagentMessageAsync(string rootRunId, string agentId, string message,
        CancellationToken ct = default)
    {
        ValidateRunId(rootRunId);
        if (!SubagentContractValidator.IsValidId(agentId))
            throw new AgentApiException("invalid_subagent_arguments", "Invalid agent ID");
        if (string.IsNullOrWhiteSpace(message) || message.Length > SubagentLimits.MaxTaskCharacters)
            throw new AgentApiException("invalid_subagent_arguments", "Invalid follow-up message");
        return SendSubagentRequestAsync<SubagentMessageResponse>(rootRunId, agentId, "/message", HttpMethod.Post,
            new SubagentMessageRequest(message), ct);
    }

    /// <summary>
    /// One read-only page of the chat-scoped Shared work task board. <paramref name="cursor"/> is
    /// the opaque <c>NextCursor</c> of a previous page; <paramref name="limit"/> is 1..100. The
    /// board is coordination metadata only: no task can be mutated through the client.
    /// </summary>
    public Task<SubagentTaskListResponse> ListSubagentTasksAsync(string rootRunId, string? status = null,
        string? owner = null, bool? unowned = null, bool? ready = null, int limit = 50, string? cursor = null,
        CancellationToken ct = default)
    {
        if (status is not null && status is not ("pending" or "in_progress" or "completed" or "deleted"))
            throw new AgentApiException("invalid_subagent_arguments", "Invalid task status");
        if (owner is not null && (string.IsNullOrWhiteSpace(owner) || owner.Length > 128))
            throw new AgentApiException("invalid_subagent_arguments", "Invalid task owner");
        if (owner is not null && unowned is not null)
            throw new AgentApiException("invalid_subagent_arguments", "Use owner or unowned, not both");
        if (limit is < 1 or > 100)
            throw new AgentApiException("invalid_subagent_arguments", "Invalid task page size");
        if (cursor is not null && (cursor.Length == 0 || !cursor.All(char.IsAsciiDigit)))
            throw new AgentApiException("invalid_subagent_arguments", "Invalid task cursor");
        var query = string.Join('&', new[]
        {
            status is null ? null : "status=" + Uri.EscapeDataString(status),
            owner is null ? null : "owner=" + Uri.EscapeDataString(owner),
            unowned is null ? null : "unowned=" + (unowned.Value ? "true" : "false"),
            ready is null ? null : "ready=" + (ready.Value ? "true" : "false"),
            limit == 50 ? null : "limit=" + limit.ToString(CultureInfo.InvariantCulture),
            cursor is null ? null : "cursor=" + cursor,
        }.Where(part => part is not null));
        var suffix = "/tasks" + (query.Length == 0 ? "" : "?" + query);
        return SendSubagentRequestAsync<SubagentTaskListResponse>(rootRunId, null, suffix, HttpMethod.Get, null, ct);
    }

    /// <summary>
    /// One read-only page of a child attempt's own run replay, addressed through its creating
    /// root so observation never needs the generic run routes that refuse internal runs.
    /// </summary>
    public async Task<AgentRunActivityReplay> GetSubagentAttemptActivityAsync(string rootRunId, string agentId,
        int attempt, long? beforeSequence = null, int? limit = null, CancellationToken ct = default)
    {
        ValidateSubagentAttempt(rootRunId, agentId, attempt);
        if (beforeSequence is < 1) throw new AgentApiException("invalid_subagent_arguments", "Invalid activity cursor");
        if (limit is < 1) throw new AgentApiException("invalid_subagent_arguments", "Invalid activity page size");
        var query = string.Join('&', new[]
        {
            beforeSequence is { } before ? "before_sequence=" + before.ToString(CultureInfo.InvariantCulture) : null,
            limit is { } size ? "limit=" + size.ToString(CultureInfo.InvariantCulture) : null,
        }.Where(part => part is not null));
        var suffix = "/attempts/" + attempt.ToString(CultureInfo.InvariantCulture) + "/activity"
            + (query.Length == 0 ? "" : "?" + query);
        using var response = await SendSubagentGetAsync(rootRunId, agentId, suffix, ct).ConfigureAwait(false);
        var body = await ReadBoundedResponseAsync(response.Content, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new AgentApiException(ExtractErrorCode(body) ?? "subagent_request_failed", body, (int)response.StatusCode);
        return ParseActivityReplay(body);
    }

    /// <summary>
    /// The child attempt's own run row and newest context-usage report, read-only through its
    /// creating root. Only what the context meter reads is returned; provider credentials and
    /// request options never travel.
    /// </summary>
    public async Task<SubagentAttemptContextResponse> GetSubagentAttemptContextAsync(string rootRunId, string agentId,
        int attempt, CancellationToken ct = default)
    {
        ValidateSubagentAttempt(rootRunId, agentId, attempt);
        var suffix = "/attempts/" + attempt.ToString(CultureInfo.InvariantCulture) + "/context";
        using var response = await SendSubagentGetAsync(rootRunId, agentId, suffix, ct).ConfigureAwait(false);
        var json = await ReadBoundedResponseAsync(response.Content, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new AgentApiException(ExtractErrorCode(json) ?? "subagent_request_failed", json, (int)response.StatusCode);
        try
        {
            var result = JsonSerializer.Deserialize<SubagentAttemptContextResponse>(json, JsonOptions)
                ?? throw new AgentApiException("invalid_response", "Empty subagent context response");
            if (!string.Equals(result.RootRunId, rootRunId, StringComparison.Ordinal)
                || !MatchesRequestedAgent(agentId, result.AgentId)
                || result.Attempt != attempt
                || result.Run is null
                || string.IsNullOrWhiteSpace(result.Run.RunId))
                throw new AgentApiException("invalid_response", "Invalid subagent context response");
            return result;
        }
        catch (JsonException e) { throw new AgentApiException("invalid_response", e.Message); }
    }

    // The Host answers with the canonical agent id. A request may name the child by its short
    // name; that differs only when the requested token is a valid name and the response is a
    // canonical id (ids contain an underscore, names never do).
    private static bool MatchesRequestedAgent(string requested, string returned) =>
        string.Equals(returned, requested, StringComparison.Ordinal)
        || (SubagentNames.IsValid(requested) && SubagentContractValidator.IsValidId(returned)
            && !SubagentNames.IsValid(returned));

    private async Task<HttpResponseMessage> SendSubagentGetAsync(string rootRunId, string agentId, string suffix,
        CancellationToken ct)
    {
        var path = $"agent/v1/runs/{rootRunId}/subagents/{Uri.EscapeDataString(agentId)}{suffix}";
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(_session.BaseUri, path));
        EnsureAuth(request);
        return await _httpClient.SendAsync(request, ct).ConfigureAwait(false);
    }

    private static void ValidateSubagentAttempt(string rootRunId, string agentId, int attempt)
    {
        ValidateRunId(rootRunId);
        if (!SubagentContractValidator.IsValidId(agentId))
            throw new AgentApiException("invalid_subagent_arguments", "Invalid agent ID");
        if (attempt is < 1 or > SubagentLimits.MaxAttempts)
            throw new AgentApiException("invalid_subagent_arguments", "Invalid attempt");
    }

    /// <summary>
    /// Parses the run activities/transcript page shared by the generic replay and a root's
    /// read-only child attempt activity route. A page that claims more without a usable cursor
    /// cannot be followed, so it is treated as the last.
    /// </summary>
    private static AgentRunActivityReplay ParseActivityReplay(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("activities", out var items)
                || items.ValueKind != JsonValueKind.Array)
                throw new AgentApiException("invalid_response", "Missing run activities.");
            var rows = new List<AgentActivityModel>();
            foreach (var item in items.EnumerateArray())
            {
                AgentActivityWire wire;
                try
                {
                    wire = AgentActivityWireCodec.Parse(item.GetRawText());
                }
                catch (JsonException)
                {
                    continue;
                }

                rows.Add(new AgentActivityModel(
                    wire.ActivityId,
                    wire.Kind,
                    wire.State,
                    wire.FileName,
                    wire.LineStart,
                    wire.LineEnd,
                    wire.Symbol,
                    wire.Count,
                    wire.Added,
                    wire.Removed,
                    wire.DurationMs,
                    wire.SafeCode,
                    wire.ToolDisplay,
                    DurableSequence: wire.DurableSequence,
                    TransientSequence: null,
                    wire.Detail,
                    wire.Todos,
                    wire.ExitCode,
                    wire.RelativePath,
                    wire.ReasoningPayloadId,
                    DeliveredAt: wire.DeliveredAt));
            }

            var transcript = new List<AgentRunTranscriptEntry>();
            if (doc.RootElement.TryGetProperty("transcript", out var entries) && entries.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in entries.EnumerateArray())
                {
                    if (entry.ValueKind != JsonValueKind.Object
                        || !entry.TryGetProperty("sequence", out var sequence) || !sequence.TryGetInt64(out var position)
                        || !entry.TryGetProperty("kind", out var kind) || kind.ValueKind != JsonValueKind.String) continue;
                    transcript.Add(new AgentRunTranscriptEntry(position, kind.GetString()!,
                        entry.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String ? text.GetString() : null,
                        entry.TryGetProperty("activity_id", out var id) && id.ValueKind == JsonValueKind.String ? id.GetString() : null));
                }
            }

            var hasMore = doc.RootElement.TryGetProperty("has_more", out var more) && more.ValueKind == JsonValueKind.True;
            long? next = hasMore && doc.RootElement.TryGetProperty("next_before_sequence", out var cursor)
                && cursor.TryGetInt64(out var nextBefore) && nextBefore > 0 ? nextBefore : null;
            var older = doc.RootElement.TryGetProperty("older_count", out var count)
                && count.TryGetInt32(out var olderRows) && olderRows > 0 ? olderRows : 0;
            // A page that claims more without a usable cursor cannot be followed: treat it as the last.
            return new AgentRunActivityReplay(rows, transcript, next is not null, next, next is null ? 0 : older);
        }
        catch (JsonException ex)
        {
            throw new AgentApiException("invalid_response", ex.Message);
        }
    }

    private async Task<T> SendSubagentRequestAsync<T>(string rootRunId, string? agentId, string suffix,
        HttpMethod method, object? body, CancellationToken ct)
    {
        ValidateRunId(rootRunId);
        if (agentId is not null && !SubagentContractValidator.IsValidId(agentId))
            throw new AgentApiException("invalid_subagent_arguments", "Invalid agent ID");
        var path = $"agent/v1/runs/{rootRunId}/subagents" + (agentId is null ? "" : "/" + Uri.EscapeDataString(agentId)) + suffix;
        using var request = new HttpRequestMessage(method, new Uri(_session.BaseUri, path));
        if (body is not null) request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        EnsureAuth(request);
        using var response = await _httpClient.SendAsync(request, ct).ConfigureAwait(false);
        var json = await ReadBoundedResponseAsync(response.Content, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new AgentApiException(ExtractErrorCode(json) ?? "subagent_request_failed", json, (int)response.StatusCode);
        try { return JsonSerializer.Deserialize<T>(json, JsonOptions) ?? throw new JsonException("Empty subagent response"); }
        catch (JsonException e) { throw new AgentApiException("invalid_response", e.Message); }
    }
}
