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
        app.MapGet("/agent/v1/runs/{runId}/subagents/{agentId}", GetSubagentAsync);
        app.MapGet("/agent/v1/runs/{runId}/subagents/{agentId}/changes", GetSubagentChangesAsync);
        app.MapPut("/agent/v1/runs/{runId}/subagents/{agentId}/model", PutSubagentModelAsync);
        app.MapDelete("/agent/v1/runs/{runId}/subagents/{agentId}/model", DeleteSubagentModelAsync);
        app.MapPost("/agent/v1/runs/{runId}/subagents/{agentId}/cancel", CancelSubagentAsync);
    }

    /// <summary>
    /// The user's Stop for one child: the same cancellation the main agent's agent_cancel uses.
    /// It stops only that child (never the root or a sibling), and a stopped child cannot be
    /// continued. Stopping grants nothing, so it needs no approval.
    /// </summary>
    private static Task<IResult> CancelSubagentAsync(string runId, string agentId, SqliteSubagentStore agents,
        SubagentCancellationCoordinator cancellation, SubagentPublicService service, CancellationToken ct) => SubagentResponseAsync(async () =>
        {
            if (!SubagentContractValidator.IsValidId(agentId)) throw new FormatException();
            var target = await agents.FindVisibleAsync(new(runId), agentId, ct).ConfigureAwait(false)
                ?? throw new HarnessStoreException("subagent_not_found");
            await cancellation.CancelAsync(target.RootRunId, agentId, ct).ConfigureAwait(false);
            return await service.DetailAsync(new(runId), agentId, null, 0, 32768, ct).ConfigureAwait(false);
        }, 200);

    /// <summary>
    /// The user's model and effort for the child's next attempt (ADR 0022 amendment). The
    /// answer is the child's row, with the pending choice the next attempt will use.
    /// </summary>
    private static Task<IResult> PutSubagentModelAsync(string runId, string agentId, HttpContext context,
        SubagentModelOverrideService overrides, SubagentPublicService service, CancellationToken ct) => SubagentResponseAsync(async () =>
        {
            var text = await ReadBoundedBodyTextAsync(context.Request, ct).ConfigureAwait(false) ?? throw new FormatException();
            var request = JsonSerializer.Deserialize<SubagentModelRequest>(text) ?? throw new FormatException();
            await overrides.SetAsync(new(runId), agentId, request, ct).ConfigureAwait(false);
            return await service.DetailAsync(new(runId), agentId, null, 0, 32768, ct).ConfigureAwait(false);
        }, 200);

    private static Task<IResult> DeleteSubagentModelAsync(string runId, string agentId,
        SubagentModelOverrideService overrides, SubagentPublicService service, CancellationToken ct) => SubagentResponseAsync(async () =>
        {
            await overrides.ClearAsync(new(runId), agentId, ct).ConfigureAwait(false);
            return await service.DetailAsync(new(runId), agentId, null, 0, 32768, ct).ConfigureAwait(false);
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

    private static async Task<IResult> SubagentResponseAsync(Func<Task<object>> action, int success)
    {
        try { return Results.Json(await action(), statusCode: success); }
        catch (HarnessStoreException e)
        {
            var status = e.Code is "subagent_root_not_found" or "subagent_not_found" or "subagent_result_not_found" or "subagent_changes_not_found" ? 404
                : e.Code is "provider_selection_invalid" ? 400
                : e.Code is "invalid_subagent_arguments" or "subagent_page_invalid" ? 400 : 409;
            return Results.Json(new { error_code = e.Code }, statusCode: status);
        }
        catch (InvalidOperationException e) when (e.Message == "subagent_cancel_incomplete")
        { return Results.Json(new { error_code = e.Message }, statusCode: 409); }
        catch (RequestBodyTooLargeException) { return Results.Json(new { error_code = "request_too_large" }, statusCode: 413); }
        catch (Exception e) when (e is JsonException or FormatException or OverflowException or ArgumentException)
        { return Results.Json(new { error_code = "invalid_request" }, statusCode: 400); }
    }
}
