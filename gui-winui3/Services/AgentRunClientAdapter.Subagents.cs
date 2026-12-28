using RuAgent.Protocol.Subagents;

namespace RuApp.Services;

public sealed partial class AgentRunClientAdapter : ISubagentClient
{
    public Task<SubagentListResponse> ListSubagentsAsync(string root, CancellationToken ct) => _apiClient.ListSubagentsAsync(root, ct);
    public Task<SubagentDetailResponse> GetSubagentAsync(string root, string agent, long? version, int offset, CancellationToken ct) =>
        _apiClient.GetSubagentAsync(root, agent, version, offset, ct: ct);
    public Task<RuAgent.Client.AgentRunActivityReplay> ListChildActivityAsync(string root, string agent, int attempt, CancellationToken ct) =>
        _apiClient.GetSubagentAttemptActivityAsync(root, agent, attempt, ct: ct);
    public async Task<SubagentContextSource> GetChildContextAsync(string root, string agent, int attempt, CancellationToken ct)
    {
        var context = await _apiClient.GetSubagentAttemptContextAsync(root, agent, attempt, ct).ConfigureAwait(false);
        var usage = context.Usage is { } report ? RuApp.Models.AgentModelUsage.Parse(report.GetRawText()) : null;
        return new SubagentContextSource(AgentRunModel.FromGetResponse(context.Run), usage);
    }
    public Task<SubagentDetailResponse> SetSubagentModelAsync(string root, string agent, string backend, string model,
        string reasoningEffort, CancellationToken ct) =>
        _apiClient.SetSubagentModelAsync(root, agent, backend, model, reasoningEffort, ct);
    public Task<SubagentDetailResponse> ClearSubagentModelAsync(string root, string agent, CancellationToken ct) =>
        _apiClient.ClearSubagentModelAsync(root, agent, ct);

    public Task<SubagentDetailResponse> CancelSubagentAsync(string root, string agent, CancellationToken ct) =>
        _apiClient.CancelSubagentAsync(root, agent, ct);

    public Task<SubagentInterruptResponse> InterruptSubagentAsync(string root, string agent, CancellationToken ct) =>
        _apiClient.InterruptSubagentAsync(root, agent, ct);

    public Task<SubagentMessageResponse> SendSubagentMessageAsync(string root, string agent, string message, CancellationToken ct) =>
        _apiClient.SendSubagentMessageAsync(root, agent, message, ct);

    public Task<SubagentTaskListResponse> ListSubagentTasksAsync(string root, string? status, string? owner, bool? unowned,
        bool? ready, int limit, string? cursor, CancellationToken ct) =>
        _apiClient.ListSubagentTasksAsync(root, status, owner, unowned, ready, limit, cursor, ct);
}
