using System.Text;
using System.Text.Json;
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
