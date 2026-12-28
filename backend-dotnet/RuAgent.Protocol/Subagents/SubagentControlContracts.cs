using System.Text.Json.Serialization;

namespace RuAgent.Protocol.Subagents;

/// <summary>
/// Body of <c>POST /agent/v1/runs/{runId}/subagents/{agentId}/interrupt</c>: a soft stop of the
/// child's current attempt. <c>interrupted</c> is false when the latest attempt was already
/// terminal (an accepted no-op); the detail is read under the child's creating root, even when
/// addressed through a later root of the same chat.
/// </summary>
public sealed record SubagentInterruptResponse(
    [property: JsonPropertyName("interrupted")] bool Interrupted,
    [property: JsonPropertyName("detail")] SubagentDetailResponse Detail);

/// <summary>Body of <c>POST /agent/v1/runs/{runId}/subagents/{agentId}/message</c>.</summary>
public sealed record SubagentMessageRequest(
    [property: JsonPropertyName("message")] string? Message);

/// <summary>
/// The user's follow-up was stored durably (202). <c>delivery</c> is always <c>queued</c>: the
/// child reads it at its next step boundary, or it starts a follow-up attempt after the current
/// attempt ends. It is never reported as already delivered. <c>author</c> is <c>user</c>, and
/// <c>detail</c> is the child read under its creating root, whose <c>messages</c> counts include
/// this message while it waits.
/// </summary>
public sealed record SubagentMessageResponse(
    [property: JsonPropertyName("accepted")] bool Accepted,
    [property: JsonPropertyName("message_id")] string MessageId,
    [property: JsonPropertyName("author")] string Author,
    [property: JsonPropertyName("delivery")] string Delivery,
    [property: JsonPropertyName("detail")] SubagentDetailResponse Detail);

/// <summary>
/// One read-only page of the chat-scoped Shared work task board, keyed by any root or child run
/// in the chat. <c>next_cursor</c> is opaque and null on the last page; <c>total</c> counts the
/// tasks matching the filters before paging.
/// </summary>
public sealed record SubagentTaskListResponse(
    [property: JsonPropertyName("tasks")] IReadOnlyList<SubagentTaskItem> Tasks,
    [property: JsonPropertyName("total")] int Total,
    [property: JsonPropertyName("next_cursor")] string? NextCursor);

/// <summary>One task row on the read-only user view of the Shared work task board.</summary>
public sealed record SubagentTaskItem(
    [property: JsonPropertyName("task_id")] string TaskId,
    [property: JsonPropertyName("revision")] long Revision,
    [property: JsonPropertyName("subject")] string Subject,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("owner")] string? Owner,
    [property: JsonPropertyName("owner_agent_id")] string? OwnerAgentId,
    [property: JsonPropertyName("blocked_by")] IReadOnlyList<string> BlockedBy,
    [property: JsonPropertyName("write_scopes")] IReadOnlyList<string> WriteScopes,
    [property: JsonPropertyName("required_access")] string RequiredAccess,
    [property: JsonPropertyName("ready")] bool Ready,
    [property: JsonPropertyName("write_scope_warnings")] IReadOnlyList<string> WriteScopeWarnings,
    [property: JsonPropertyName("created_at")] string CreatedAt,
    [property: JsonPropertyName("updated_at")] string UpdatedAt,
    [property: JsonPropertyName("completed_at")] string? CompletedAt);
