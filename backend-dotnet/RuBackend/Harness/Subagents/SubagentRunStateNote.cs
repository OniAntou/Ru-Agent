using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Subagents;
using RuAgent.Protocol.Subagents;

namespace RuBackend.Harness.Subagents;

/// <summary>
/// One detached child as the model-facing run-state note describes it. Activity (is the child
/// still working?) and result readiness (is there a result a later root can apply?) are separate
/// facts, so a completed child with a collected result is not reported as merely "completed".
/// </summary>
public sealed record SubagentRunStateFact(
    string AgentId,
    SubagentRole Role,
    string Activity,
    long? ResultVersion = null,
    HarnessRunState? ResultState = null,
    SubagentMessageStatus? Messages = null,
    string? Name = null);

/// <summary>
/// Bounded run-state line for detached children of earlier roots (ADR 0045). This is the Ru
/// adaptation of DSH's subagent-settled notice: detached children outlive their creator, so the
/// notice lives in the session-visible run state instead of a live parent inbox.
/// </summary>
public static class SubagentRunStateNote
{
    public const int MaxFacts = 8;

    public static string? Describe(IReadOnlyList<SubagentRunStateFact>? facts, bool more = false)
    {
        if (facts is null || facts.Count == 0) return null;
        var shown = facts.Take(MaxFacts).Select(DescribeFact);
        return "detached from earlier runs in this session: " + string.Join(", ", shown)
            + (more ? ", …" : string.Empty);
    }

    /// <summary>
    /// Bounded follow-up clause for one child, or null when it has no queued, unread or failed
    /// message. Shared with the owned-child list in the run-state note.
    /// </summary>
    public static string? DescribeFollowUps(SubagentMessageStatus? messages)
    {
        if (messages is null) return null;
        var parts = new List<string>(3);
        if (messages.Pending > 0)
            parts.Add($"{messages.Pending} pending follow-up{(messages.Pending == 1 ? string.Empty : "s")}");
        if (messages.Unread > 0)
            parts.Add($"{messages.Unread} unread follow-up{(messages.Unread == 1 ? string.Empty : "s")}");
        if (messages.Failed > 0)
        {
            var code = SafeCode(messages.LastFailureCode);
            parts.Add($"{messages.Failed} follow-up{(messages.Failed == 1 ? string.Empty : "s")} failed"
                + (code is null ? string.Empty : ": " + code));
        }
        return parts.Count == 0 ? null : string.Join(", ", parts);
    }

    private static string DescribeFact(SubagentRunStateFact fact)
    {
        var result = fact.ResultVersion is { } version
            ? $", result v{version} {(fact.ResultState is { } state ? Lower(state) : "unknown")}"
            : string.Empty;
        var followUps = DescribeFollowUps(fact.Messages);
        var name = fact.Name is null ? string.Empty : $"name={fact.Name}, ";
        return $"{fact.AgentId} ({name}{fact.Role}, {fact.Activity}{result}{(followUps is null ? string.Empty : ", " + followUps)})";
    }

    // Persisted failure codes are bounded tokens; a malformed value is omitted, never echoed.
    private static string? SafeCode(string? code) =>
        !string.IsNullOrEmpty(code) && code.Length <= 64 && code.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')
            ? code : null;

    private static string Lower(HarnessRunState state) => state.ToString().ToLowerInvariant();
}
