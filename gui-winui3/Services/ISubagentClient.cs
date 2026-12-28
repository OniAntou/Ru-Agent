using RuAgent.Protocol.Subagents;

namespace RuApp.Services;

public interface ISubagentClient
{
    Task<SubagentListResponse> ListSubagentsAsync(string root, CancellationToken ct);
    Task<SubagentDetailResponse> GetSubagentAsync(string root, string agent, long? version, int offset, CancellationToken ct);
    /// <summary>
    /// A child attempt's activity rows and narration, read through its creating root's
    /// read-only attempt route (never the generic run routes, which refuse internal runs);
    /// observation only.
    /// </summary>
    Task<RuAgent.Client.AgentRunActivityReplay> ListChildActivityAsync(string root, string agent, int attempt, CancellationToken ct);
    /// <summary>
    /// A child attempt's own run and its newest own usage report, read through its creating
    /// root, for its context meter; observation only.
    /// </summary>
    Task<SubagentContextSource> GetChildContextAsync(string root, string agent, int attempt, CancellationToken ct);
    /// <summary>
    /// The model and effort the child's next attempt starts with (ADR 0022 amendment); the
    /// running attempt keeps its pin and the child is sent nothing.
    /// </summary>
    Task<SubagentDetailResponse> SetSubagentModelAsync(string root, string agent, string backend, string model,
        string reasoningEffort, CancellationToken ct);
    /// <summary>Drops the pending choice, so the next attempt keeps the last pin.</summary>
    Task<SubagentDetailResponse> ClearSubagentModelAsync(string root, string agent, CancellationToken ct);
    /// <summary>
    /// The user's terminal Stop for one working child: sets the child's cancellation tombstone
    /// so it can never run again; the main run and siblings are untouched.
    /// </summary>
    Task<SubagentDetailResponse> CancelSubagentAsync(string root, string agent, CancellationToken ct);
    /// <summary>
    /// The user's soft Stop turn for one child: ends the current attempt as interrupted without
    /// the tombstone, so a follow-up can continue it under the same family and policy. The
    /// detail is read under the child's creating root.
    /// </summary>
    Task<SubagentInterruptResponse> InterruptSubagentAsync(string root, string agent, CancellationToken ct);
    /// <summary>
    /// Queues the user's durable follow-up for a visible child. The answer reports delivery as
    /// queued (next step boundary or continuation attempt), never as already delivered.
    /// </summary>
    Task<SubagentMessageResponse> SendSubagentMessageAsync(string root, string agent, string message, CancellationToken ct);
    /// <summary>
    /// One read-only page of the chat-scoped Shared work task board; user code never mutates tasks.
    /// </summary>
    Task<SubagentTaskListResponse> ListSubagentTasksAsync(string root, string? status, string? owner, bool? unowned,
        bool? ready, int limit, string? cursor, CancellationToken ct);
}
