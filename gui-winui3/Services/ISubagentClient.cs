using RuAgent.Protocol.Subagents;

namespace RuApp.Services;

public interface ISubagentClient
{
    Task<SubagentListResponse> ListSubagentsAsync(string root, CancellationToken ct);
    Task<SubagentDetailResponse> GetSubagentAsync(string root, string agent, long? version, int offset, CancellationToken ct);
    /// <summary>A child attempt's activity rows and narration, read like any run's replay; observation only.</summary>
    Task<RuAgent.Client.AgentRunActivityReplay> ListChildActivityAsync(string runId, CancellationToken ct);
    /// <summary>A child attempt's run and its newest own usage report, for its context meter; observation only.</summary>
    Task<SubagentContextSource> GetChildContextAsync(string runId, CancellationToken ct);
    /// <summary>
    /// The model and effort the child's next attempt starts with (ADR 0022 amendment); the
    /// running attempt keeps its pin and the child is sent nothing.
    /// </summary>
    Task<SubagentDetailResponse> SetSubagentModelAsync(string root, string agent, string backend, string model,
        string reasoningEffort, CancellationToken ct);
    /// <summary>Drops the pending choice, so the next attempt keeps the last pin.</summary>
    Task<SubagentDetailResponse> ClearSubagentModelAsync(string root, string agent, CancellationToken ct);
    /// <summary>The user's Stop for one working child; the main run and siblings are untouched.</summary>
    Task<SubagentDetailResponse> CancelSubagentAsync(string root, string agent, CancellationToken ct);
}
