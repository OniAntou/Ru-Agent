using System.Text.Json;
using RuAgent.Harness.Core;
using RuAgent.Harness.Persistence;
using RuAgent.Harness.Persistence.Subagents;
using RuAgent.Protocol.Subagents;
using RuBackend.Harness.Subagents;

namespace RuBackend.Harness;

public static partial class AgentV1Endpoints
{
    private static void MapSubagents(WebApplication app)
    {
        app.MapGet("/agent/v1/runs/{runId}/subagents", ListSubagentsAsync);
        app.MapGet("/agent/v1/runs/{runId}/subagents/tasks", ListSubagentTasksAsync);
        app.MapGet("/agent/v1/runs/{runId}/subagents/{agentId}", GetSubagentAsync);
        app.MapGet("/agent/v1/runs/{runId}/subagents/{agentId}/changes", GetSubagentChangesAsync);
        app.MapGet("/agent/v1/runs/{runId}/subagents/{agentId}/attempts/{attempt}/activity", GetSubagentAttemptActivityAsync);
        app.MapGet("/agent/v1/runs/{runId}/subagents/{agentId}/attempts/{attempt}/context", GetSubagentAttemptContextAsync);
        app.MapPut("/agent/v1/runs/{runId}/subagents/{agentId}/model", PutSubagentModelAsync);
        app.MapDelete("/agent/v1/runs/{runId}/subagents/{agentId}/model", DeleteSubagentModelAsync);
        app.MapPost("/agent/v1/runs/{runId}/subagents/{agentId}/cancel", CancelSubagentAsync);
        app.MapPost("/agent/v1/runs/{runId}/subagents/{agentId}/interrupt", InterruptSubagentAsync);
        app.MapPost("/agent/v1/runs/{runId}/subagents/{agentId}/message", SendSubagentMessageAsync);
    }

    /// <summary>
    /// Cancels one child through the same path the main agent's agent_cancel uses. It stops
    /// only that child's running work and settles queued follow-ups; a later follow-up can
    /// revive the child. Stopping grants nothing, so it needs no approval. The desktop composer
    /// exposes no Stop button; this route remains for API clients.
    /// </summary>
    private static Task<IResult> CancelSubagentAsync(string runId, string agentId, SqliteSubagentStore agents,
        SubagentCancellationCoordinator cancellation, SubagentPublicService service, CancellationToken ct) => SubagentResponseAsync(async () =>
        {
            if (!SubagentContractValidator.IsValidId(agentId)) throw new FormatException();
            var target = await agents.FindVisibleAsync(new(runId), agentId, ct).ConfigureAwait(false)
                ?? throw new HarnessStoreException("subagent_not_found");
            await cancellation.CancelAsync(target.RootRunId, target.AgentId, ct).ConfigureAwait(false);
            // The cancel may be addressed through a later root of the same chat, but the row
            // belongs to the creating root: read it back there so the answer is the stopped
            // child (not a 404 for the later root) without widening what the later root may do.
            return await service.DetailAsync(target.RootRunId, target.AgentId, null, 0, 32768, ct).ConfigureAwait(false);
        }, 200);

    /// <summary>
    /// Ends only the current attempt as Interrupted so the child is not tombstoned; a follow-up
    /// can continue it under the same family and policy. A terminal child is an accepted no-op
    /// (<c>interrupted: false</c>); a canceled child refuses with <c>subagent_canceled</c>. Like
    /// cancel, the answer is read
    /// under the creating root even when addressed through a later root of the same chat.
    /// </summary>
    private static Task<IResult> InterruptSubagentAsync(string runId, string agentId, SqliteSubagentStore agents,
        SubagentCancellationCoordinator cancellation, SubagentPublicService service, CancellationToken ct) => SubagentResponseAsync(async () =>
        {
            if (!SubagentContractValidator.IsValidId(agentId)) throw new FormatException();
            var target = await agents.FindVisibleAsync(new(runId), agentId, ct).ConfigureAwait(false)
                ?? throw new HarnessStoreException("subagent_not_found");
            var interrupted = await cancellation.InterruptAsync(target.RootRunId, target.AgentId, ct).ConfigureAwait(false);
            var detail = await service.DetailAsync(target.RootRunId, target.AgentId, null, 0, 32768, ct).ConfigureAwait(false);
            return new SubagentInterruptResponse(interrupted, detail);
        }, 200);

    /// <summary>
    /// The user's durable follow-up to a visible child, stored through the same inbox the main
    /// agent uses. The answer is 202 Accepted with <c>delivery: queued</c>: the child reads the
    /// message at its next step boundary, or a continuation attempt is scheduled after the current
    /// attempt ends. It never grants permissions or claims immediate delivery. A stopped or
    /// canceled detached child is revived by the new attempt; attempts are never capped.
    /// </summary>
    private static Task<IResult> SendSubagentMessageAsync(string runId, string agentId, HttpContext context,
        SqliteSubagentStore agents, SubagentPublicService service, CancellationToken ct) => SubagentResponseAsync(async () =>
        {
            if (!SubagentContractValidator.IsValidId(agentId)) throw new FormatException();
            // A 65,536-character follow-up can be ~384 KiB once JSON-escaped; bound the body
            // generously so the length rule, not an oversized-body refusal, names a too-long text.
            var text = await ReadBoundedBodyTextAsync(context.Request, ct, MaxSubagentMessageBodyBytes).ConfigureAwait(false)
                ?? throw new FormatException();
            var request = JsonSerializer.Deserialize<SubagentMessageRequest>(text) ?? throw new FormatException();
            if (string.IsNullOrWhiteSpace(request.Message) || request.Message.Length > SubagentLimits.MaxTaskCharacters)
                throw new HarnessStoreException("subagent_message_invalid");
            var target = await agents.FindVisibleAsync(new(runId), agentId, ct).ConfigureAwait(false)
                ?? throw new HarnessStoreException("subagent_not_found");
            // A generated id with a "user_" prefix records the human author; the store accepts
            // repeated delivery of the same (agent, message id) as the same message.
            var messageId = "user_" + Guid.NewGuid().ToString("N");
            await agents.AppendMessageAsync(new(runId), target.RootRunId, target.AgentId, messageId, request.Message, ct).ConfigureAwait(false);
            var detail = await service.DetailAsync(target.RootRunId, target.AgentId, null, 0, 32768, ct).ConfigureAwait(false);
            return new SubagentMessageResponse(true, messageId, "user", "queued", detail);
        }, 202);

    /// <summary>
    /// The read-only Shared work task board for the chat a root belongs to; a later root of the
    /// same chat reads the same durable board. Filters and cursor paging are applied here over
    /// the service's chat-scoped list, so no task mutation is reachable from this route.
    /// </summary>
    private static Task<IResult> ListSubagentTasksAsync(string runId, HttpContext context,
        SubagentTaskBoardService board, CancellationToken ct) => SubagentResponseAsync(async () =>
        {
            var query = context.Request.Query;
            string? status = null;
            if (query.TryGetValue("status", out var rawStatus) && !string.IsNullOrWhiteSpace(rawStatus))
            {
                status = rawStatus.ToString();
                if (status is not ("pending" or "in_progress" or "completed" or "deleted"))
                    throw new HarnessStoreException("subagent_task_arguments_invalid");
            }
            string? owner = null;
            if (query.TryGetValue("owner", out var rawOwner) && !string.IsNullOrWhiteSpace(rawOwner))
            {
                owner = rawOwner.ToString();
                if (owner.Length > 128) throw new HarnessStoreException("subagent_task_arguments_invalid");
            }
            var unowned = ParseOptionalBool(query, "unowned");
            var ready = ParseOptionalBool(query, "ready");
            if (owner is not null && unowned is not null)
                throw new HarnessStoreException("subagent_task_arguments_invalid");
            var limit = 50;
            if (query.TryGetValue("limit", out var rawLimit) && !string.IsNullOrWhiteSpace(rawLimit))
            {
                if (!int.TryParse(rawLimit, System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture, out limit) || limit is < 1 or > 100)
                    throw new HarnessStoreException("invalid_limit");
            }
            var offset = 0;
            if (query.TryGetValue("cursor", out var rawCursor) && !string.IsNullOrWhiteSpace(rawCursor))
            {
                if (!int.TryParse(rawCursor, System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture, out offset) || offset < 0)
                    throw new HarnessStoreException("invalid_cursor");
            }
            // Tombstones are only exposed through the explicit status=deleted audit filter;
            // the default chat view lists active tasks.
            var all = await board.ListForChatAsync(new(runId), status == "deleted", ct).ConfigureAwait(false);
            var filtered = all.Where(view =>
                (status is null || string.Equals(view.Status, status, StringComparison.OrdinalIgnoreCase))
                && (owner is null || view.OwnerAgentId is not null
                    && (string.Equals(view.OwnerAgentId, owner, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(view.Owner, owner, StringComparison.OrdinalIgnoreCase)))
                && (unowned is not { } wanted || (wanted ? view.OwnerAgentId is null : view.OwnerAgentId is not null))
                && (ready is not { } readyWanted || view.Ready == readyWanted)).ToArray();
            var page = filtered.Skip(offset).Take(limit).Select(MapTaskItem).ToArray();
            var next = offset + page.Length < filtered.Length
                ? (offset + page.Length).ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
            return new SubagentTaskListResponse(page, filtered.Length, next);
        }, 200);

    private static bool? ParseOptionalBool(IQueryCollection query, string name)
    {
        if (!query.TryGetValue(name, out var raw) || string.IsNullOrWhiteSpace(raw)) return null;
        if (bool.TryParse(raw, out var value)) return value;
        throw new HarnessStoreException("subagent_task_arguments_invalid");
    }

    private const int MaxSubagentMessageBodyBytes = 1024 * 1024;

    private static SubagentTaskItem MapTaskItem(SubagentTaskView view) => new(view.TaskId, view.Revision, view.Subject,
        view.Description, view.Status, view.Owner, view.OwnerAgentId, view.BlockedBy, view.WriteScopes,
        view.RequiredAccess, view.Ready, view.WriteScopeWarnings, view.CreatedAt, view.UpdatedAt, view.CompletedAt);

    /// <summary>
    /// The user's model and effort for the child's next attempt (ADR 0022 amendment). The
    /// answer is the child's row, with the pending choice the next attempt will use.
    /// </summary>
    private static Task<IResult> PutSubagentModelAsync(string runId, string agentId, HttpContext context,
        SqliteSubagentStore agents, SubagentModelOverrideService overrides, SubagentPublicService service, CancellationToken ct) => SubagentResponseAsync(async () =>
        {
            var text = await ReadBoundedBodyTextAsync(context.Request, ct).ConfigureAwait(false) ?? throw new FormatException();
            var request = JsonSerializer.Deserialize<SubagentModelRequest>(text) ?? throw new FormatException();
            var target = await agents.FindVisibleAsync(new(runId), agentId, ct).ConfigureAwait(false)
                ?? throw new HarnessStoreException("subagent_not_found");
            await overrides.SetAsync(target.RootRunId, target.AgentId, request, ct).ConfigureAwait(false);
            return await service.DetailAsync(target.RootRunId, target.AgentId, null, 0, 32768, ct).ConfigureAwait(false);
        }, 200);

    private static Task<IResult> DeleteSubagentModelAsync(string runId, string agentId,
        SqliteSubagentStore agents, SubagentModelOverrideService overrides, SubagentPublicService service, CancellationToken ct) => SubagentResponseAsync(async () =>
        {
            var target = await agents.FindVisibleAsync(new(runId), agentId, ct).ConfigureAwait(false)
                ?? throw new HarnessStoreException("subagent_not_found");
            await overrides.ClearAsync(target.RootRunId, target.AgentId, ct).ConfigureAwait(false);
            return await service.DetailAsync(target.RootRunId, target.AgentId, null, 0, 32768, ct).ConfigureAwait(false);
        }, 200);

    private static Task<IResult> ListSubagentsAsync(string runId, SubagentPublicService service, CancellationToken ct) =>
        SubagentResponseAsync(async () => await service.ListAsync(new(runId), ct), 200);

    private static Task<IResult> GetSubagentAsync(string runId, string agentId, HttpContext context,
        SubagentPublicService service, CancellationToken ct) => SubagentResponseAsync(async () =>
        {
            var query = context.Request.Query;
            long? version = query.ContainsKey("result_version") ? long.Parse(query["result_version"]!, System.Globalization.CultureInfo.InvariantCulture) : null;
            var offset = query.ContainsKey("offset") ? int.Parse(query["offset"]!, System.Globalization.CultureInfo.InvariantCulture) : 0;
            var limit = query.ContainsKey("limit") ? int.Parse(query["limit"]!, System.Globalization.CultureInfo.InvariantCulture) : 32768;
            if (version is null && (offset != 0 || query.ContainsKey("limit"))) throw new FormatException();
            return await service.DetailAsync(new(runId), agentId, version, offset, limit, ct);
        }, 200);

    private static Task<IResult> GetSubagentChangesAsync(string runId, string agentId, HttpContext context,
        SubagentPublicService service, CancellationToken ct) => SubagentResponseAsync(async () =>
        {
            if (!context.Request.Query.TryGetValue("result_version", out var raw)
                || !long.TryParse(raw, System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out var version)
                || version is < 1 or > SubagentLimits.MaxAttempts)
                throw new FormatException();
            return await service.ChangesAsync(new(runId), agentId, version, ct);
        }, 200);

    /// <summary>
    /// One read-only page of a child attempt's own run replay. Addressed through the creating
    /// root and attempt, the same way the list names its children, so client observation never
    /// needs the generic run routes that refuse internal runs. Supports the run activities
    /// route's <c>before_sequence</c>/<c>limit</c> paging.
    /// </summary>
    private static Task<IResult> GetSubagentAttemptActivityAsync(string runId, string agentId, string attempt,
        HttpContext context, SubagentPublicService service, CancellationToken ct) => SubagentResultAsync(async () =>
        {
            var number = ParseAttempt(attempt);
            var query = context.Request.Query;
            long? before = null;
            if (query.TryGetValue("before_sequence", out var beforeRaw) && !string.IsNullOrWhiteSpace(beforeRaw))
            {
                if (!long.TryParse(beforeRaw, System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture, out var parsedBefore))
                    throw new FormatException();
                before = parsedBefore;
            }
            int? limit = null;
            if (query.TryGetValue("limit", out var limitRaw) && !string.IsNullOrWhiteSpace(limitRaw))
            {
                if (!int.TryParse(limitRaw, System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture, out var parsedLimit))
                    throw new FormatException();
                limit = parsedLimit;
            }
            return await service.AttemptActivityAsync(new(runId), agentId, number, before, limit, ct).ConfigureAwait(false);
        });

    /// <summary>
    /// A child attempt's own run row and newest context-usage report, read-only through its
    /// creating root. The response carries only what the context meter reads (pinned window and
    /// usage counts) — never provider credentials or request options.
    /// </summary>
    private static Task<IResult> GetSubagentAttemptContextAsync(string runId, string agentId, string attempt,
        SubagentPublicService service, CancellationToken ct) => SubagentResponseAsync(async () =>
        {
            var number = ParseAttempt(attempt);
            return await service.AttemptContextAsync(new(runId), agentId, number, ct).ConfigureAwait(false);
        }, 200);

    private static int ParseAttempt(string raw) =>
        int.TryParse(raw, System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var attempt)
        && attempt is >= 1 and <= SubagentLimits.MaxAttempts
            ? attempt
            : throw new HarnessStoreException("invalid_subagent_arguments");

    private static async Task<IResult> SubagentResponseAsync(Func<Task<object>> action, int success)
        => await SubagentResultAsync(async () => new AgentServiceResult(success, await action().ConfigureAwait(false))).ConfigureAwait(false);

    private static async Task<IResult> SubagentResultAsync(Func<Task<AgentServiceResult>> action)
    {
        try
        {
            var result = await action().ConfigureAwait(false);
            return Results.Json(result.Body, statusCode: result.StatusCode);
        }
        catch (HarnessStoreException e)
        {
            var status = e.Code is "subagent_root_not_found" or "subagent_not_found" or "subagent_result_not_found" or "subagent_changes_not_found" or "subagent_attempt_not_found" or "subagent_task_root_inactive" ? 404
                : e.Code is "provider_selection_invalid" ? 400
                : e.Code is "invalid_subagent_arguments" or "subagent_arguments_invalid" or "subagent_message_invalid"
                    or "subagent_task_arguments_invalid" or "subagent_page_invalid" or "invalid_cursor" or "invalid_limit" ? 400 : 409;
            return Results.Json(new { error_code = e.Code }, statusCode: status);
        }
        catch (InvalidOperationException e) when (e.Message == "subagent_cancel_incomplete")
        { return Results.Json(new { error_code = e.Message }, statusCode: 409); }
        catch (RequestBodyTooLargeException) { return Results.Json(new { error_code = "request_too_large" }, statusCode: 413); }
        catch (Exception e) when (e is JsonException or FormatException or OverflowException or ArgumentException)
        { return Results.Json(new { error_code = "invalid_request" }, statusCode: 400); }
    }
}
