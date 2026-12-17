using RuAgent.Protocol.Subagents;

namespace RuApp.Services;

public sealed partial class AgentRunClientAdapter : ISubagentClient
{
    public Task<SubagentListResponse> ListSubagentsAsync(string root, CancellationToken ct) => _apiClient.ListSubagentsAsync(root, ct);
    public Task<SubagentDetailResponse> GetSubagentAsync(string root, string agent, long? version, int offset, CancellationToken ct) =>
        _apiClient.GetSubagentAsync(root, agent, version, offset, ct: ct);
    public Task<RuAgent.Client.AgentRunActivityReplay> ListChildActivityAsync(string runId, CancellationToken ct) =>
        _apiClient.ListRunActivityReplayAsync(runId, ct);
    public Task<SubagentDetailResponse> SetSubagentModelAsync(string root, string agent, string backend, string model,
        string reasoningEffort, CancellationToken ct) =>
        _apiClient.SetSubagentModelAsync(root, agent, backend, model, reasoningEffort, ct);
    public Task<SubagentDetailResponse> ClearSubagentModelAsync(string root, string agent, CancellationToken ct) =>
        _apiClient.ClearSubagentModelAsync(root, agent, ct);

    public Task<SubagentDetailResponse> CancelSubagentAsync(string root, string agent, CancellationToken ct) =>
        _apiClient.CancelSubagentAsync(root, agent, ct);
}
