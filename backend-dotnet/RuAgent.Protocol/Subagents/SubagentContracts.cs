using System.Text.Json.Serialization;

namespace RuAgent.Protocol.Subagents;

public static class SubagentLimits
{
    public const int MaxTaskCharacters = 65_536;
    /// <summary>
    /// A list snapshot carries only this much of the task; the full brief is already in the
    /// creating turn and a polled family summary must stay small. Detail and result reads do
    /// not widen it.
    /// </summary>
    public const int MaxTaskPreviewCharacters = 4_096;
    /// <summary>Bound for the verbatim user words that ask for a detached child.</summary>
    public const int MaxDetachedRequestCharacters = 256;
    public const int MaxContextBytes = 256 * 1024;
    public const int MaxInlineResultBytes = 128 * 1024;
    public const int MaxApprovalPreviewBytes = 8 * 1024;
    // A family has no ceiling on how many children it spawns or admits, and the Host
    // drives every run at once; each provider's rate limits are what push back. Attempts are
    // not capped either: a subagent is always continuable. MaxAttempts remains the positive
    // integer wire bound shared by attempt numbers and result versions (attempt = version).
    public const int MaxAttempts = int.MaxValue;
    // Ten minutes, so a root waiting on long children parks instead of spending a
    // model step on every check-in.
    public const int MaxWaitMilliseconds = 600_000;
    public const int MaxSnapshotFiles = 50_000;
    public const long MaxSnapshotBytes = 256L * 1024 * 1024;
    /// <summary>How long an attempt may wait to be admitted before it is abandoned.</summary>
    public static readonly TimeSpan AttemptTimeout = TimeSpan.FromHours(4);

    /// <summary>
    /// How long an admitted attempt keeps its row before it is reclaimed as stale. It is not a
    /// work limit: a child ends when it finishes, fails or its parent cancels it, and provider
    /// and tool calls carry their own timeouts. The deadline only bounds a row nobody is driving.
    /// </summary>
    public static readonly TimeSpan AttemptRunTimeout = TimeSpan.FromDays(30);
}

/// <summary>
/// How a general child runs, decided by the parent's preset rather than requested by the
/// model: <see cref="Coding"/> has every child tool in a private workspace copy;
/// <see cref="Review"/> (Plan preset) reads the parent workspace only. The wire names
/// <c>coding</c>/<c>review</c> are kept so persisted children and clients stay readable.
/// </summary>
[JsonConverter(typeof(SubagentRoleJsonConverter))]
public enum SubagentRole { Coding, Review }

public sealed record SubagentSpawnRequest(
    [property: JsonPropertyName("role"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Role,
    [property: JsonPropertyName("task")] string Task,
    [property: JsonPropertyName("context")] string? Context = null,
    [property: JsonPropertyName("model"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Model = null,
    [property: JsonPropertyName("provider_id"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ProviderId = null,
    [property: JsonPropertyName("profile"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Profile = null,
    // Legacy opt-in fields (ADR 0045 before its 2026-12-17 amendment): no longer advertised, still
    // read so persisted spawns stay valid, and ignored: every child is detached.
    [property: JsonPropertyName("detached"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Detached = null,
    [property: JsonPropertyName("detached_request"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DetachedRequest = null,
    // Optional level-2 workspace choice: "private" (default for coding children) or
    // "shared" (work directly in the parent workspace under the live policy). Under
    // Plan children stay read-only in the parent workspace regardless.
    [property: JsonPropertyName("workspace"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Workspace = null,
    // Optional level-2 name: short lowercase, unique per chat, immutable, never authority.
    // Omitted names are assigned deterministically (agent-1, agent-2, ...) at creation.
    [property: JsonPropertyName("name"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name = null);

public readonly record struct SubagentValidationResult(bool IsValid, string? ErrorCode)
{
    public static SubagentValidationResult Valid => new(true, null);
    public static SubagentValidationResult Invalid => new(false, "invalid_subagent_arguments");
}
