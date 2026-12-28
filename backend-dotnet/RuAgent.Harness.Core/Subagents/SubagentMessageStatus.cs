namespace RuAgent.Harness.Core.Subagents;

/// <summary>
/// Bounded read model of one child's follow-up inbox: still deliverable (pending), bound to an
/// attempt that ended without reading it (unread), and permanently refused (failed). The counts
/// are additive informational facts; they grant no authority and never trigger a continuation.
/// </summary>
public sealed record SubagentMessageStatus(int Pending, int Unread, int Failed, string? LastFailureCode = null)
{
    public static SubagentMessageStatus Empty { get; } = new(0, 0, 0);
    public bool IsEmpty => Pending == 0 && Unread == 0 && Failed == 0;
}
