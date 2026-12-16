using System.Text.Json.Serialization;

namespace RuAgent.Protocol.Subagents;

public sealed record SubagentListResponse(
    [property: JsonPropertyName("root_run_id")] string RootRunId,
    [property: JsonPropertyName("root_status")] string RootStatus,
    [property: JsonPropertyName("snapshot_id")] string SnapshotId,
    [property: JsonPropertyName("agents")] IReadOnlyList<SubagentSummary> Agents,
    [property: JsonPropertyName("preparations")] IReadOnlyList<SubagentPreparationSummary> Preparations,
    [property: JsonPropertyName("unavailable_attempts")] int UnavailableAttempts,
    [property: JsonPropertyName("usage")] SubagentUsageSummary Usage,
    // The admitted-child cap the user configured; 0 means no limit.
    [property: JsonPropertyName("max_runnable")] int MaxRunnable = 0,
    [property: JsonPropertyName("running")] int Running = 0,
    // Why a profile file or entry was ignored; null when the root's workspace is not live.
    [property: JsonPropertyName("profile_diagnostics")] IReadOnlyList<string>? ProfileDiagnostics = null);

public sealed record SubagentSummary(
    [property: JsonPropertyName("agent_id")] string AgentId,
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("task")] string? Task,
    [property: JsonPropertyName("canceled")] bool Canceled,
    [property: JsonPropertyName("attempts")] IReadOnlyList<SubagentAttemptSummary> Attempts,
    [property: JsonPropertyName("results")] IReadOnlyList<SubagentResultSummary> Results,
    [property: JsonPropertyName("profile")] string? Profile = null,
    // ADR 0045: keeps running after the creating root ends normally.
    [property: JsonPropertyName("detached")] bool Detached = false,
    // The user's model and effort for the next attempt; null when the next attempt keeps the last pin.
    [property: JsonPropertyName("pending_model")] SubagentPendingModelSummary? PendingModel = null);

/// <summary>
/// The model the next attempt of a child will be pinned with (ADR 0022 amendment). It is
/// not a pin yet: the running attempt keeps its own, and the choice is used only if the
/// parent sends the child a follow-up.
/// </summary>
public sealed record SubagentPendingModelSummary(
    [property: JsonPropertyName("backend")] string Backend,
    [property: JsonPropertyName("provider_id")] string ProviderId,
    [property: JsonPropertyName("model")] string Model,
    [property: JsonPropertyName("protocol")] string Protocol,
    [property: JsonPropertyName("reasoning_effort")] string ReasoningEffort,
    [property: JsonPropertyName("requested_at")] DateTimeOffset RequestedAt);

/// <summary>Body of <c>PUT /agent/v1/runs/{runId}/subagents/{agentId}/model</c>.</summary>
public sealed record SubagentModelRequest(
    [property: JsonPropertyName("backend")] string? Backend,
    [property: JsonPropertyName("model")] string? Model,
    // "default" or absent: the provider's own effort.
    [property: JsonPropertyName("reasoning_effort")] string? ReasoningEffort = null);

public sealed record SubagentAttemptSummary(
    [property: JsonPropertyName("run_id")] string RunId,
    [property: JsonPropertyName("attempt_number")] int AttemptNumber,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("version")] long Version,
    [property: JsonPropertyName("provider_id")] string? ProviderId,
    [property: JsonPropertyName("model")] string? Model,
    [property: JsonPropertyName("protocol")] string? Protocol,
    [property: JsonPropertyName("deadline_at")] DateTimeOffset? DeadlineAt,
    [property: JsonPropertyName("approval")] SubagentApprovalSummary? Approval = null,
    [property: JsonPropertyName("usage")] SubagentUsageSummary? Usage = null,
    // Fixed instants only (no ticking value), so an idle snapshot keeps its fingerprint.
    [property: JsonPropertyName("created_at")] DateTimeOffset? CreatedAt = null,
    [property: JsonPropertyName("admitted_at")] DateTimeOffset? AdmittedAt = null,
    [property: JsonPropertyName("ended_at")] DateTimeOffset? EndedAt = null,
    // The pinned provider's backend name, the value a model choice for the next attempt names.
    [property: JsonPropertyName("backend")] string? Backend = null,
    // The reasoning effort's name the attempt was pinned with; null for a pin made before it was recorded.
    [property: JsonPropertyName("reasoning_effort")] string? ReasoningEffort = null);

public sealed record SubagentApprovalSummary(
    [property: JsonPropertyName("approval_id")] string ApprovalId,
    [property: JsonPropertyName("tool_id")] string ToolId,
    [property: JsonPropertyName("arguments")] System.Text.Json.JsonElement Arguments,
    [property: JsonPropertyName("arguments_truncated")] bool ArgumentsTruncated = false);

public sealed record SubagentResultSummary(
    [property: JsonPropertyName("result_version")] long ResultVersion,
    [property: JsonPropertyName("run_id")] string RunId,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("code")] string? Code,
    [property: JsonPropertyName("apply_status")] string? ApplyStatus,
    [property: JsonPropertyName("applied_files")] int? AppliedFiles,
    [property: JsonPropertyName("acknowledged")] bool Acknowledged,
    [property: JsonPropertyName("user_action")] SubagentUserActionSummary? UserAction);

public sealed record SubagentUserActionSummary(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("revision")] long Revision,
    [property: JsonPropertyName("approval_id")] string? ApprovalId,
    [property: JsonPropertyName("code")] string? Code);

public sealed record SubagentPreparationSummary(
    [property: JsonPropertyName("agent_id")] string AgentId,
    [property: JsonPropertyName("stage")] string Stage);

public sealed record SubagentUsageSummary(
    [property: JsonPropertyName("model_steps")] long ModelSteps,
    [property: JsonPropertyName("reported_steps")] long ReportedSteps,
    [property: JsonPropertyName("input_tokens")] long? InputTokens,
    [property: JsonPropertyName("output_tokens")] long? OutputTokens,
    [property: JsonPropertyName("total_tokens")] long? TotalTokens,
    [property: JsonPropertyName("is_complete")] bool IsComplete);

public sealed record SubagentDetailResponse(
    [property: JsonPropertyName("root_run_id")] string RootRunId,
    [property: JsonPropertyName("agent")] SubagentSummary Agent,
    [property: JsonPropertyName("result")] SubagentResultPageResponse? Result);

/// <summary>Read-only preview of the files a coding child proposed for integration.</summary>
public sealed record SubagentChangesResponse(
    [property: JsonPropertyName("root_run_id")] string RootRunId,
    [property: JsonPropertyName("agent_id")] string AgentId,
    [property: JsonPropertyName("result_version")] long ResultVersion,
    [property: JsonPropertyName("files")] IReadOnlyList<SubagentChangedFileResponse> Files);

public sealed record SubagentChangedFileResponse(
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("base_hash")] string BaseHash,
    [property: JsonPropertyName("proposed_hash")] string ProposedHash,
    [property: JsonPropertyName("mode")] int Mode,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("binary")] bool Binary,
    [property: JsonPropertyName("truncated")] bool Truncated,
    [property: JsonPropertyName("base_text")] string? BaseText,
    [property: JsonPropertyName("proposed_text")] string? ProposedText);

public sealed record SubagentResultPageResponse(
    [property: JsonPropertyName("result_version")] long ResultVersion,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("offset")] int Offset,
    [property: JsonPropertyName("total_bytes")] int TotalBytes,
    [property: JsonPropertyName("next_offset")] int? NextOffset);
