using System.Text.Json.Serialization;

namespace RuAgent.Protocol.Harness;

public sealed record CreateAgentRunRequest(
    [property: JsonPropertyName("session_id")] string SessionId,
    [property: JsonPropertyName("workspace_path")] string WorkspacePath,
    [property: JsonPropertyName("prompt")] string Prompt,
    [property: JsonPropertyName("preset")] string Preset,
    [property: JsonPropertyName("preset_selection_version")] long? PresetSelectionVersion,
    [property: JsonPropertyName("idempotency_key")] string IdempotencyKey,
    /// <summary>Up to 4 data:image/(png|jpeg|webp);base64,... images (decoded total &lt;= 20MB, per-image &lt;= 4MB).</summary>
    [property: JsonPropertyName("image_attachments")] System.Collections.Generic.IReadOnlyList<string>? ImageAttachments = null,
    [property: JsonPropertyName("provider_selection")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CreateRunProviderSelection? ProviderSelection = null,
    /// <summary>
    /// Asks the Host to repeat this failed run's request on the next model of its fallback chain
    /// (ADR 0066). The Host picks the model and reads the prompt and images from that run, so a
    /// fallback request names no <c>provider_selection</c> and its prompt is ignored.
    /// </summary>
    [property: JsonPropertyName("fallback_of_run_id")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? FallbackOfRunId = null);

/// <summary>
/// Marks a run the Host created as the model fallback of a failed run (ADR 0066).
/// <see cref="ReasoningEffort"/> is the effort the user's fallback chain names for the run's
/// model ("default" for the provider's own), so a client can keep the chat on it; null when
/// the failed run's chain can no longer be read.
/// </summary>
public sealed record AgentRunModelFallback(
    [property: JsonPropertyName("of_run_id")] string OfRunId,
    [property: JsonPropertyName("hop")] int Hop,
    [property: JsonPropertyName("source_code")] string SourceCode,
    [property: JsonPropertyName("reasoning_effort")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ReasoningEffort = null);

public sealed record CreateRunProviderSelection(
    [property: JsonPropertyName("backend")] string Backend,
    [property: JsonPropertyName("model")] string Model);

public sealed record CreateAgentRunResponse(
    [property: JsonPropertyName("run_id")] string RunId,
    [property: JsonPropertyName("session_id")] string SessionId,
    [property: JsonPropertyName("workspace_id")] string WorkspaceId,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("preset")] string Preset,
    [property: JsonPropertyName("created_at")] string CreatedAt,
    [property: JsonPropertyName("updated_at")] string UpdatedAt,
    [property: JsonPropertyName("history_wait_kind")] string? HistoryWaitKind = null,
    [property: JsonPropertyName("policy_snapshot_version")] long PolicySnapshotVersion = 0,
    [property: JsonPropertyName("policy_snapshot_sha256")] string PolicySnapshotSha256 = "",
    [property: JsonPropertyName("version")] long Version = 0,
    [property: JsonPropertyName("last_sequence")] long LastSequence = 0,
    [property: JsonPropertyName("terminal_at")] string? TerminalAt = null,
    [property: JsonPropertyName("terminal_error_code")] string? TerminalErrorCode = null,
    [property: JsonPropertyName("trust_request_id")] string? TrustRequestId = null,
    [property: JsonPropertyName("display_identity_hash")] string? DisplayIdentityHash = null,
    [property: JsonPropertyName("workspace_path")] string? WorkspacePath = null,
    [property: JsonPropertyName("workspace_kind")] string? WorkspaceKind = null,
    [property: JsonPropertyName("provider_backend")] string? ProviderBackend = null,
    [property: JsonPropertyName("provider_model")] string? ProviderModel = null,
    [property: JsonPropertyName("failure_kind")] string? FailureKind = null,
    [property: JsonPropertyName("failure_site")] string? FailureSite = null,
    [property: JsonPropertyName("model_fallback")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AgentRunModelFallback? ModelFallback = null);

public sealed record GetAgentRunResponse(
    [property: JsonPropertyName("run_id")] string RunId,
    [property: JsonPropertyName("session_id")] string SessionId,
    [property: JsonPropertyName("workspace_id")] string WorkspaceId,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("history_wait_kind")] string? HistoryWaitKind,
    [property: JsonPropertyName("preset")] string Preset,
    [property: JsonPropertyName("policy_snapshot_version")] long PolicySnapshotVersion,
    [property: JsonPropertyName("policy_snapshot_sha256")] string PolicySnapshotSha256,
    [property: JsonPropertyName("version")] long Version,
    [property: JsonPropertyName("last_sequence")] long LastSequence,
    [property: JsonPropertyName("created_at")] string CreatedAt,
    [property: JsonPropertyName("updated_at")] string UpdatedAt,
    [property: JsonPropertyName("terminal_at")] string? TerminalAt,
    [property: JsonPropertyName("terminal_error_code")] string? TerminalErrorCode,
    [property: JsonPropertyName("trust_request_id")] string? TrustRequestId = null,
    [property: JsonPropertyName("display_identity_hash")] string? DisplayIdentityHash = null,
    [property: JsonPropertyName("provider_backend")] string? ProviderBackend = null,
    [property: JsonPropertyName("provider_model")] string? ProviderModel = null,
    [property: JsonPropertyName("provider_protocol")] string? ProviderProtocol = null,
    [property: JsonPropertyName("provider_model_label")] string? ProviderModelLabel = null,
    [property: JsonPropertyName("provider_calling_mode")] string? ProviderCallingMode = null,
    [property: JsonPropertyName("context_window_tokens")] long? ContextWindowTokens = null,
    [property: JsonPropertyName("context_window_source")] string? ContextWindowSource = null,
    [property: JsonPropertyName("context_window_version")] string? ContextWindowVersion = null,
    [property: JsonPropertyName("output_token_reserve")] int? OutputTokenReserve = null,
    [property: JsonPropertyName("tool_profile")] string? ToolProfile = null,
    [property: JsonPropertyName("failure_kind")] string? FailureKind = null,
    [property: JsonPropertyName("failure_site")] string? FailureSite = null,
    [property: JsonPropertyName("image_payloads")] IReadOnlyList<AgentRunImagePayload>? ImagePayloads = null,
    [property: JsonPropertyName("model_fallback")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AgentRunModelFallback? ModelFallback = null,
    /// <summary>True when the run failed on a limit and its fallback chain has a model left (ADR 0066).</summary>
    [property: JsonPropertyName("model_fallback_available")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool ModelFallbackAvailable = false);

/// <summary>
/// One image a user message of the run carried, read through
/// <c>GET /agent/v1/runs/{runId}/payloads/{payloadId}</c>. <see cref="SteerId"/> names the
/// steer that brought it; null means the run's own prompt. Lets a reopened chat show the
/// images instead of only their count.
/// </summary>
public sealed record AgentRunImagePayload(
    [property: JsonPropertyName("payload_id")] string PayloadId,
    [property: JsonPropertyName("steer_id")] string? SteerId = null);

public sealed record TrustAgentRunRequest(
    [property: JsonPropertyName("trust_request_id")] string TrustRequestId,
    [property: JsonPropertyName("display_identity_hash")] string DisplayIdentityHash,
    [property: JsonPropertyName("decision")] string Decision);

public sealed record AgentRunTrustResponse(
    [property: JsonPropertyName("run_id")] string RunId,
    [property: JsonPropertyName("trust_request_id")] string TrustRequestId,
    [property: JsonPropertyName("status")] string Status);

public sealed record CompactAgentRunRequest(
    [property: JsonPropertyName("strategy")] string? Strategy = null);

public sealed record CompactAgentRunResponse(
    [property: JsonPropertyName("run_id")] string RunId,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("strategy")] string Strategy,
    [property: JsonPropertyName("compaction_id")] string? CompactionId,
    [property: JsonPropertyName("before_tokens")] long? BeforeTokens,
    [property: JsonPropertyName("after_tokens")] long? AfterTokens,
    [property: JsonPropertyName("run_version")] long RunVersion);

public sealed record DispatchAgentCommandRequest(
    [property: JsonPropertyName("text")] string Text);

public sealed record DispatchAgentCommandResponse(
    [property: JsonPropertyName("run_id")] string RunId,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("data")] object? Data,
    [property: JsonPropertyName("run_version")] long RunVersion);

public sealed record AgentErrorResponse(
    [property: JsonPropertyName("error_code")] string ErrorCode,
    [property: JsonPropertyName("message")] string? Message = null,
    /// <summary>Run that already holds the conflicting workspace/session, on a busy conflict.</summary>
    [property: JsonPropertyName("blocking_run_id")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BlockingRunId = null,
    [property: JsonPropertyName("blocking_run_status")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BlockingRunStatus = null,
    [property: JsonPropertyName("session_id")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SessionId = null,
    [property: JsonPropertyName("current_version")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? CurrentVersion = null);

public sealed record SessionRunsResponse(
    [property: JsonPropertyName("items")] IReadOnlyList<GetAgentRunResponse> Items,
    [property: JsonPropertyName("next_cursor")] string? NextCursor);

public sealed record WorkspaceActivityResponse(
    [property: JsonPropertyName("items")] IReadOnlyList<WorkspaceActivityItem> Items,
    [property: JsonPropertyName("next_cursor")] string? NextCursor);

public sealed record WorkspaceChangesResponse(
    [property: JsonPropertyName("items")] IReadOnlyList<WorkspaceChangeItem> Items,
    [property: JsonPropertyName("next_cursor")] string? NextCursor);

public sealed record WorkspaceConcurrencyUpdateRequest(
    [property: JsonPropertyName("mode")] string Mode,
    // 0 (the default) means no cap; a cap is at least two.
    [property: JsonPropertyName("max_concurrent_runs")] int MaxConcurrentRuns = 0,
    [property: JsonPropertyName("lease_ttl_seconds")] int LeaseTtlSeconds = 30,
    [property: JsonPropertyName("merge_text_conflicts")] bool MergeTextConflicts = true,
    [property: JsonPropertyName("external_writer_detection")] bool ExternalWriterDetection = true);

public sealed record WorkspaceConcurrencyResponse(
    [property: JsonPropertyName("workspace_id")] string WorkspaceId,
    [property: JsonPropertyName("policy")] WorkspaceConcurrencyPolicy Policy,
    [property: JsonPropertyName("active_claim_count")] int ActiveClaimCount,
    [property: JsonPropertyName("updated_at_utc")] string UpdatedAtUtc);
