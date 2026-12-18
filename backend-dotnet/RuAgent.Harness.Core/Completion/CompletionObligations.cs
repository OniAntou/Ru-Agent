using RuAgent.Harness.Core.Context;
using RuAgent.Harness.Core.Prompting;

namespace RuAgent.Harness.Core.Completion;

/// <summary>
/// What the completion policy would still hold a final reply for, said before the model writes
/// it (ADR 0074). Every condition is a function of context the Host already has, so a model told
/// up front can do the check first instead of writing a final reply that is then held. Each line
/// mirrors one hold rule and its unspent note budget, so the reminder disappears exactly when the
/// hold would no longer apply. Outstanding declared checks are described by
/// <see cref="RunVerificationEvidence.DescribePending"/> and are not repeated here.
/// </summary>
public static class CompletionObligations
{
    private const int MaximumListedOpenTodos = 8;
    private const int MaximumOpenTodoLength = 120;

    /// <summary>The reminder text, or null when nothing would hold a final reply.</summary>
    public static string? Describe(ModelContextSnapshot context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var evidence = context.VerificationEvidence;
        var lines = new List<string>();

        // R4c: a failed tool result that is not verification evidence (that one is the
        // verification_state reference). Same receipt reading and budget as the hold.
        if (evidence.BlockingCode is null
            && FailedToolCompletionGuard.TryGetFailure(context, out var failureCode)
            && AgentRecoveryNotes.CanAdvise(context, AgentRecoveryKind.UnverifiedAfterToolFailure))
        {
            lines.Add($"- The latest tool call failed ({failureCode}). Repair it with a tool call, or start the "
                + "final reply with [BLOCKED] and say what is incomplete; a plain final reply will not complete the run.");
        }

        // R5: source edits with no purpose=verification check since the last one.
        if (UnverifiedSourceEditGuard.ShouldAdvise(context))
        {
            lines.Add("- Source files changed since the last purpose=verification check. Run a build or test with "
                + "purpose=verification that exercises the request before the final reply, or start the final reply with "
                + "[UNVERIFIED] and the reason nothing applicable can run.");
        }

        // R6: the run's own task list still has open items.
        if (CompletionChecklistGuard.ShouldAdviseOpenTodos(context))
        {
            var open = evidence.OpenTodoItems;
            var listed = string.Join("; ", open.Take(MaximumListedOpenTodos).Select(item => "\"" + Bounded(item) + "\""));
            var more = open.Count > MaximumListedOpenTodos ? $" (and {open.Count - MaximumListedOpenTodos} more)" : string.Empty;
            lines.Add($"- Your task list has open items: {listed}{more}. Finish them and mark them completed with "
                + "todo_write, or remove one that is no longer needed, before the final reply.");
        }

        // R7: a failed declared check was repaired; confirm the requirements still hold. Asked only
        // when R5 is not already asking for the same check.
        if (!UnverifiedSourceEditGuard.ShouldAdvise(context)
            && CompletionChecklistGuard.ShouldAdviseCompletionReview(context))
        {
            lines.Add("- A declared check failed earlier in this run and was repaired. Before the final reply, re-read "
                + "the request and the changed code, confirm each explicit requirement is met and was exercised by a "
                + "check, and name any requirement left unchecked.");
        }

        return lines.Count == 0
            ? null
            : "Before your final reply:\n" + string.Join("\n", lines);
    }

    /// <summary>
    /// Flattens line breaks and bounds one model-authored item without splitting a surrogate pair.
    /// </summary>
    private static string Bounded(string item)
    {
        var flat = item.Replace('\r', ' ').Replace('\n', ' ');
        if (flat.Length <= MaximumOpenTodoLength) return flat;
        var length = char.IsHighSurrogate(flat[MaximumOpenTodoLength - 1])
            ? MaximumOpenTodoLength - 1
            : MaximumOpenTodoLength;
        return flat[..length] + "...";
    }
}
