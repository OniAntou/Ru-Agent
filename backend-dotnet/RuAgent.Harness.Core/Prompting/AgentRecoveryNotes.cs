using RuAgent.Harness.Core.Context;
using RuAgent.Protocol;

namespace RuAgent.Harness.Core.Prompting;

/// <summary>
/// Which bounded recovery note a dead-end model step is answered with. The marker
/// after <see cref="AgentRecoveryNotes.NotePrefix"/> names the case for the model
/// and lets the harness count how many notes of that case the context already
/// carries.
/// </summary>
public enum AgentRecoveryKind
{
    UnverifiedAfterToolFailure,
    EmptyModelReply,
    ModelRepairable,
    OutputTruncated,
    CommentaryOnly,
    ContextOverflow,
    UnverifiedSourceEdit,
    OpenTodos,
    CompletionReview,
    AdvisorRecommended,
}

/// <summary>
/// Durable corrective notes that keep a run alive instead of failing it: the note
/// lands in the model context as a system entry and the run takes one more step.
/// Counts are read back from the assembled context, exactly like the repetition
/// guard reads its own notes, so the context stays the single source of truth for
/// "the model was already told".
/// </summary>
/// <remarks>
/// The bounds measure recent trouble, not a run's lifetime: a note counts while it lies
/// within <see cref="RecoveryWindowSequences"/> durable events of the newest context entry.
/// A run that works for days may meet the same failure many times, far apart, and each
/// time it gets the same bounded chance to recover; a run that keeps failing in place
/// still spends its bound and stops. A note is persisted with
/// <see cref="ModelContextRole.System"/> and the compaction planner protects every system
/// entry, so a note is never folded into a summary and keeps its event sequence. The
/// one-time completion nudges stay once per run.
/// </remarks>
public static class AgentRecoveryNotes
{
    // Model-visible marker shared by every recovery note, so the global cap can
    // count notes from every case, including ones added later.
    public const string NotePrefix = "[HARNESS RECOVERY]";
    public const string BlockedReplyPrefix = "[BLOCKED]";

    public static bool TryReadBlockedReply(AssistantStep step, out string report)
    {
        report = string.Empty;
        if (step.ToolCalls.Count != 0 || step.FinishReason != AssistantFinishReason.Stop
            || step.Text is not { } text || !text.StartsWith(BlockedReplyPrefix, StringComparison.Ordinal)) return false;
        report = text[BlockedReplyPrefix.Length..].Trim();
        return report.Length > 0;
    }

    // The model's own declaration that no applicable check could run for its source edits. It
    // stays in the visible reply as the user's report and waives only the one-time source-edit
    // hold: outstanding checks, open todos and the advisor recommendation still apply, and the
    // run's verification label still comes from receipts alone.
    public const string UnverifiedReplyPrefix = "[UNVERIFIED]";

    public static bool IsDeclaredUnverifiedReply(AssistantStep step) =>
        step.ToolCalls.Count == 0
        && step.FinishReason == AssistantFinishReason.Stop
        && step.Text is { } text
        && text.StartsWith(UnverifiedReplyPrefix, StringComparison.Ordinal)
        && !string.IsNullOrWhiteSpace(text[UnverifiedReplyPrefix.Length..]);

    // Bounded self-repair budgets per case: a model that ignores the note still
    // fails, but a weak model gets a real chance to answer or change course. The
    // sizing assumption is a long task: a 40-tool-call run that hits the same
    // edit or verification failure twice per case is ordinary work, not a bad
    // model, and the previous 2/2/1 spent the global cap on exactly that.
    // Shared by tool-failure and verification-evidence holds (ADR 0039). Once spent,
    // a verification failure completes unverified and a tool failure fails.
    public const int MaximumUnverifiedNotes = 3;
    public const int MaximumEmptyNotes = 3;
    public const int MaximumModelRepairableNotes = 4;
    public const int MaximumTruncatedNotes = 3;

    // One-time soft nudge after source edits with no declared check since: it never fails a run.
    public const int MaximumUnverifiedSourceEditNotes = 1;

    // One-time soft nudges from the completion checklist; like the source-edit nudge, they never fail a run.
    public const int MaximumOpenTodoNotes = 1;
    public const int MaximumCompletionReviewNotes = 1;

    // ADR 0047: one recommendation per run to consult the selected advisor before finishing.
    // It is advice; a repeated final reply completes the run.
    public const int MaximumAdvisorRecommendedNotes = 1;

    private const int MaximumListedOpenTodos = 8;
    private const int MaximumOpenTodoLength = 120;

    // Cap across every recovery case within the recovery window, including truncation.
    public const int MaximumNotesPerWindow = 24;

    // Durable events back from the newest context entry in which a note still counts.
    // A model step with its tool calls writes roughly ten events, so this is about
    // fifty steps of recent work.
    public const long RecoveryWindowSequences = 512;
    public const int MaximumCommentaryNotes = 3;
    public const int MaximumContextOverflowNotes = 2;

    public static string BuildContextOverflowNote() =>
        $"{NotePrefix} {KindMarker(AgentRecoveryKind.ContextOverflow)} - the provider rejected the previous context. "
        + "The harness reduced older history; no proposed tools from the rejected reply executed. Continue the current request using this checkpoint and retained evidence.";

    /// <summary>
    /// Names the failed receipt and gives recovery guidance for known effect codes.
    /// The code comes from the sanitized receipt code, so it is safe text.
    /// </summary>
    /// <param name="verificationBound">
    /// True when the held failure is verification evidence. Once its notes are spent a plain
    /// final reply completes the run as unverified, so the closing advice says so.
    /// </param>
    public static string BuildUnverifiedNote(string? receiptCode, bool verificationBound = false)
    {
        var code = string.IsNullOrWhiteSpace(receiptCode) ? "tool_failed" : receiptCode;
        var closing = verificationBound
            ? " Prefer a tool call that carries out this repair or a final text starting with [BLOCKED]. Once these notes are spent, a plain final reply completes the run with its verification reported as unverified; do not claim the check passed."
            : " Your next reply must be either a tool call that carries out this repair or a final text starting with [BLOCKED]; a plain final reply cannot complete the run.";
        return $"{NotePrefix} {KindMarker(AgentRecoveryKind.UnverifiedAfterToolFailure)} "
            + $"(code: {code}) - the final reply was suppressed {Reason(code)}. " + RecoveryAction(code)
            + " If no safe repair remains, start your final text with [BLOCKED] and explain the blocker or partial outcome. This ends the run as unsuccessful; do not claim the failed action succeeded."
            + closing;
    }

    /// <summary>
    /// The reason names what the receipt reports. An unconfirmed check is not
    /// a failed tool call, so the note must not say it was one.
    /// </summary>
    private static string Reason(string code) => code switch
    {
        "verification_pending" or "verification_result_missing" => "because a required check has no confirmed result",
        "expected_exit_mismatch" => "because a declared negative test returned a different exit code",
        _ => "because a tool call failed and its result is still unverified",
    };

    /// <summary>
    /// The one-time nudge held before a final reply after source edits with no declared
    /// verification since. It is advice; the run continues whatever the model does next.
    /// </summary>
    public static string BuildUnverifiedSourceEditNote() =>
        $"{NotePrefix} {KindMarker(AgentRecoveryKind.UnverifiedSourceEdit)} - the final reply was held once: "
        + "source files changed and no purpose=verification check has run since the last change. "
        + "Run a build or test with purpose=verification that exercises the request's stated requirements against the current code, and fix any failure it shows. "
        + "Then finish, naming any requirement you could not check. If nothing applicable can run, finish again and say verification was not run.";

    /// <summary>
    /// The one-time nudge held before a final reply while the run's own task list still has
    /// open items. The item text is model-authored, so each item is bounded and quoted, and
    /// line breaks are flattened so the note stays one line.
    /// </summary>
    public static string BuildOpenTodosNote(IReadOnlyList<string> openItems)
    {
        ArgumentNullException.ThrowIfNull(openItems);
        var listed = string.Join("; ", openItems.Take(MaximumListedOpenTodos)
            .Select(item => "\"" + BoundedTodoText(item) + "\""));
        var remainder = openItems.Count - MaximumListedOpenTodos;
        return $"{NotePrefix} {KindMarker(AgentRecoveryKind.OpenTodos)} - the final reply was held once: "
            + "your task list still has open items: " + listed
            + (remainder > 0 ? $" (and {remainder} more)" : string.Empty)
            + ". Finish and check each one, then mark it completed with todo_write; "
            + "remove an item only if it is no longer needed and say why in the final reply.";
    }

    /// <summary>
    /// Flattens line breaks and bounds one item. A cut never separates a surrogate pair:
    /// if the last kept character is a high surrogate, its low half is dropped with it.
    /// </summary>
    private static string BoundedTodoText(string item)
    {
        var flat = item.Replace('\r', ' ').Replace('\n', ' ');
        if (flat.Length <= MaximumOpenTodoLength) return flat;
        var length = char.IsHighSurrogate(flat[MaximumOpenTodoLength - 1])
            ? MaximumOpenTodoLength - 1
            : MaximumOpenTodoLength;
        return flat[..length] + "...";
    }

    /// <summary>
    /// The one-time review held before a final reply after source edits when the run has no
    /// completed checklist and no unverified-edit nudge. It asks for the requirement check the
    /// unverified-edit nudge already asks for, so a run pays for at most one of them.
    /// </summary>
    public static string BuildCompletionReviewNote() =>
        $"{NotePrefix} {KindMarker(AgentRecoveryKind.CompletionReview)} - the final reply was held once for a requirements check. "
        + "Re-read the original request, then the changed code. For each explicit requirement (behavior, edge and error cases, ordering, return values, allowed files, cleanup), "
        + "confirm the code meets it and a check exercised it. "
        + "Fix any gap and rerun the affected purpose=verification check; then give the final reply and name any requirement left unchecked.";

    /// <summary>
    /// The one-time recommendation held before a final reply when the user selected an advisor
    /// and it has not seen the work since the last tool call (ADR 0047). It recommends; the
    /// model decides whether to consult.
    /// </summary>
    public static string BuildAdvisorRecommendedNote() =>
        $"{NotePrefix} {KindMarker(AgentRecoveryKind.AdvisorRecommended)} - the final reply was held once: "
        + "the user selected an advisor for this run and it has not seen your work since your last tool call. "
        + "Recommended: call the advisor tool, alone, so it can check the finished work against the user's request before you finish; "
        + "weigh its advice against what you have verified and act on what holds up. "
        + "This is a recommendation, not a requirement: if you choose not to consult, give your final reply again and the run completes.";

    private static string RecoveryAction(string code) => code switch
    {
        "file_exists" => "The creation call changed nothing: this path already exists. Read that same file, then use edit_file for a partial change or write_file with overwrite=true for an intentional full replacement. Do not repeat create-only writes or change the filename to evade the error.",
        "edit_no_match" => "Re-read the same file, then correct the exact old text before retrying the edit.",
        "edit_not_unique" => "Re-read the same file and narrow old_string or set expected_occurrences to the observed match count.",
        "workspace_changed" => "Inspect the current workspace and reconcile the change; do not overwrite stale content.",
        "process_exit_nonzero" => "For a declared required check, inspect the verification diagnostics, fix the cause and rerun that check. Only the same command (same script or arguments, working directory and expected exit) clears it; a changed command is a new check and leaves the failed one outstanding. If the check itself was wrong, correct the file it runs and rerun the same command; an inline script cannot be corrected that way, so say in the final reply that the failed check was faulty. For exploratory work, repair the command or use an alternative relevant source; do not claim the failed command succeeded.",
        "expected_exit_mismatch" => "Report the observed exit code and the unmet expectation. Do not retry a deliberately failing command merely to force the expected code, or claim a different invocation cleared it. Use run_process when a native process's exact exit code matters; PowerShell wrappers can return 1 instead.",
        "verification_pending" => "The required check is still running. Read its terminal output until its real exit is known; starting it is not a pass.",
        "verification_result_missing" => "The check has no confirmed terminal exit. Inspect its retained output or rerun it; do not infer success.",
        "process_start_failed" => "Inspect the executable and invocation error, then retry only after correcting it.",
        "malformed_call" or "invalid_arguments" =>
            "The call was rejected before anything ran, so it created no check. Follow the receipt's hint to correct the arguments and run it again; when it declared purpose verification or expected_failure, keep that purpose on the corrected call so its passing result counts as that verification.",
        "side_effects_possible" => "Inspect the affected state before deciding whether any retry is safe.",
        "approval_denied" or "access_denied" or "rule_denied" or "workspace_path_outside_root" =>
            "The action was denied; report the blocker and do not route around the same restriction.",
        _ => "Inspect the failed receipt, correct its named cause, then retry only when the action is safe; otherwise report the blocker.",
    };

    public static string BuildEmptyNote() =>
        $"{NotePrefix} {KindMarker(AgentRecoveryKind.EmptyModelReply)} - the last model "
        + "reply was empty. Answer with text or a valid tool call.";

    public static string BuildCommentaryNote() =>
        $"{NotePrefix} {KindMarker(AgentRecoveryKind.CommentaryOnly)} - the provider marked its last reply as commentary, not a final answer. "
        + "Continue the requested work with advertised tools when needed, or supply the final closeout when done. Do not repeat the progress message.";

    /// <summary>Progress is retained for replay but cannot reset tool failure/repetition evidence.</summary>
    public static bool IsCommentaryProgress(ModelContextEntry entry) =>
        entry.AssistantStep?.ResponsesMessages?.IsCommentaryOnly == true
        || entry.Kind == ModelContextEntryKind.Text && entry.Role == ModelContextRole.System
            && entry.Content?.StartsWith(NotePrefix + " model_commentary_only -", StringComparison.Ordinal) == true;

    public static string BuildTruncatedNote() =>
        $"{NotePrefix} {KindMarker(AgentRecoveryKind.OutputTruncated)} - the provider "
        + "hit its output limit. The incomplete reply was not accepted and none of "
        + "its tool calls executed. Use a shorter valid tool call or a concise reply; "
        + "split large edits into smaller steps. Keep reasoning brief and call a tool "
        + "early: write a minimal first version, then refine it with separate edits. "
        + "Do not repeat the unfinished output.";

    /// <summary>
    /// Names the runner's model-repairable rejection and asks the model to redo
    /// it. The code is a bounded runner code, so it is safe text.
    /// </summary>
    /// <summary>A tool batch larger than one budget window; the model repairs it by splitting.</summary>
    public const string ToolBatchTooLargeCode = "model_tool_batch_too_large";

    // A call rejected for size may be over the encoded argument bound (heavy JSON escaping
    // or a multi-field edit batch) or over a text field's schema cap. Name both limits and
    // the repair so the model shortens or splits instead of resending the same call.
    private static readonly string OversizedCallGuidance =
        "If the call was rejected for size, shorten the value or split the content or edit batch across several smaller calls: "
        + $"one call's arguments, including JSON escaping, must fit {AgentToolArgumentLimits.MaximumArgumentBytes / (1024 * 1024)} MiB, "
        + $"and one text field holds at most {AgentToolArgumentLimits.MaximumContentChars} characters.";

    public static string BuildModelRepairableNote(string? code)
    {
        var stable = string.IsNullOrWhiteSpace(code) ? "invalid_selection" : code;
        var guidance = stable switch
        {
            "model_tool_call_invalid" =>
                "Re-issue the call with complete JSON arguments that match the tool's schema. " + OversizedCallGuidance,
            "model_tool_call_unavailable" =>
                "Choose a tool id and version from the advertised tool list, then re-issue the call with complete JSON arguments.",
            "invalid_selection" =>
                "A tool call written out as text could not be read. Call the tool through the native tool-calling interface, or answer in plain text. "
                + OversizedCallGuidance,
            ToolBatchTooLargeCode =>
                $"One step may make at most {AgentBudgetPolicy.ToolCallLimit} tool calls. Split the work into several smaller batches and send the first one.",
            _ =>
                "Re-issue a valid advertised tool call with complete JSON arguments, or answer in plain text.",
        };
        return $"{NotePrefix} {KindMarker(AgentRecoveryKind.ModelRepairable)} (code: {stable}) "
            + "- the model reply could not be used: the tool call or selection was rejected "
            + "as invalid. " + guidance;
    }

    /// <summary>
    /// The runner's stable codes a model can repair by taking another turn: a
    /// malformed, unavailable or otherwise invalid tool call or selection.
    /// Everything else (prompt, provider, history, image) stays terminal.
    /// </summary>
    public static bool IsModelRepairableCode(string? code) =>
        code is "model_tool_call_invalid" or "model_tool_call_unavailable" or "invalid_selection";

    public static string KindMarker(AgentRecoveryKind kind) => kind switch
    {
        AgentRecoveryKind.UnverifiedAfterToolFailure => "unverified_after_tool_failure",
        AgentRecoveryKind.EmptyModelReply => "empty_model_reply",
        AgentRecoveryKind.ModelRepairable => "model_repairable",
        AgentRecoveryKind.OutputTruncated => "model_output_truncated",
        AgentRecoveryKind.CommentaryOnly => "model_commentary_only",
        AgentRecoveryKind.ContextOverflow => "context_window_exceeded",
        AgentRecoveryKind.UnverifiedSourceEdit => "unverified_source_edit",
        AgentRecoveryKind.OpenTodos => "open_todos",
        AgentRecoveryKind.CompletionReview => "completion_review",
        AgentRecoveryKind.AdvisorRecommended => "advisor_recommended",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public static int MaximumNotes(AgentRecoveryKind kind) => kind switch
    {
        AgentRecoveryKind.UnverifiedAfterToolFailure => MaximumUnverifiedNotes,
        AgentRecoveryKind.EmptyModelReply => MaximumEmptyNotes,
        AgentRecoveryKind.ModelRepairable => MaximumModelRepairableNotes,
        AgentRecoveryKind.OutputTruncated => MaximumTruncatedNotes,
        AgentRecoveryKind.CommentaryOnly => MaximumCommentaryNotes,
        AgentRecoveryKind.ContextOverflow => MaximumContextOverflowNotes,
        AgentRecoveryKind.UnverifiedSourceEdit => MaximumUnverifiedSourceEditNotes,
        AgentRecoveryKind.OpenTodos => MaximumOpenTodoNotes,
        AgentRecoveryKind.CompletionReview => MaximumCompletionReviewNotes,
        AgentRecoveryKind.AdvisorRecommended => MaximumAdvisorRecommendedNotes,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>
    /// True while both the per-case bound and the global per-run cap leave room
    /// for one more note. The global cap is checked first so it bounds behavior
    /// even if a case's marker ever changes shape.
    /// </summary>
    public static bool CanAdvise(ModelContextSnapshot context, AgentRecoveryKind kind)
    {
        ArgumentNullException.ThrowIfNull(context);
        // A truncated reply says nothing about later steps: a long run that recovers and then
        // truncates again far later is still progressing, so truncation is bounded by the
        // notes issued in a row, while the global cap still bounds the whole run.
        var caseCount = kind == AgentRecoveryKind.OutputTruncated
            ? ConsecutiveNoteCount(context, kind)
            : kind is AgentRecoveryKind.UnverifiedSourceEdit or AgentRecoveryKind.OpenTodos
                or AgentRecoveryKind.CompletionReview or AgentRecoveryKind.AdvisorRecommended
                ? NoteCount(context, kind)
                : RecentNoteCount(context, kind);
        return RecentNoteCount(context, null) < MaximumNotesPerWindow && caseCount < MaximumNotes(kind);
    }

    /// <summary>
    /// Recovery notes inside the recovery window, of one case or (null) of every case.
    /// </summary>
    public static int RecentNoteCount(ModelContextSnapshot context, AgentRecoveryKind? kind)
    {
        ArgumentNullException.ThrowIfNull(context);
        var marker = kind is { } value ? $"{NotePrefix} {KindMarker(value)}" : NotePrefix;
        var oldest = WindowStart(context);
        var count = 0;
        foreach (var entry in context.Entries)
        {
            if (entry.Sequence >= oldest && IsRecoveryNote(entry)
                && entry.Content!.StartsWith(marker, StringComparison.Ordinal))
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>The oldest event sequence that still lies inside the recovery window.</summary>
    internal static long WindowStart(ModelContextSnapshot context)
    {
        if (context.NewestRunLocalSequence is { } runLocal) return runLocal - RecoveryWindowSequences;
        var newest = 0L;
        foreach (var entry in context.Entries) newest = Math.Max(newest, entry.Sequence);
        return newest - RecoveryWindowSequences;
    }

    /// <summary>
    /// Total recovery notes in the context, of every case.
    /// </summary>
    public static int NoteCount(ModelContextSnapshot context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var count = 0;
        foreach (var entry in context.Entries)
        {
            if (IsRecoveryNote(entry))
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// Recovery notes of one case, identified by the marker after the prefix.
    /// </summary>
    public static int NoteCount(ModelContextSnapshot context, AgentRecoveryKind kind)
    {
        ArgumentNullException.ThrowIfNull(context);
        var marker = $"{NotePrefix} {KindMarker(kind)}";
        var count = 0;
        foreach (var entry in context.Entries)
        {
            if (IsRecoveryNote(entry)
                && entry.Content!.StartsWith(marker, StringComparison.Ordinal))
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// Notes of one case at the end of the context with no other entry between them and the
    /// end; notes of other cases in that tail are skipped, and host references the context
    /// source rewrites on every load (active skill workflows, runtime snapshots) are ignored
    /// too. Any other entry stops the count.
    /// </summary>
    public static int ConsecutiveNoteCount(ModelContextSnapshot context, AgentRecoveryKind kind)
    {
        ArgumentNullException.ThrowIfNull(context);
        var marker = $"{NotePrefix} {KindMarker(kind)}";
        var count = 0;
        for (var index = context.Entries.Count - 1; index >= 0; index--)
        {
            var entry = context.Entries[index];
            if (IsHostReference(entry)) continue;
            if (!IsRecoveryNote(entry)) break;
            if (entry.Content!.StartsWith(marker, StringComparison.Ordinal)) count++;
        }

        return count;
    }

    // Synthetic host references are rewritten at the end of the context on every load without
    // any model or tool progress. Counting one as progress reset the truncation cap and let a
    // run retry an over-limit final reply up to the global note cap.
    private static bool IsHostReference(ModelContextEntry entry) =>
        RuntimeContextSnapshot.IsSnapshot(entry)
        || ActiveSkillSnapshots.IsReservedSourceId(entry.SourceId)
        || entry.SourceId is ActiveSkillSnapshots.WorkflowSourceId or ActiveSkillSnapshots.OmissionSourceId
            or SessionWorkState.ContextSourceId;

    private static bool IsRecoveryNote(ModelContextEntry entry) =>
        entry.Kind == ModelContextEntryKind.Text
        && entry.Content is { } content
        && content.StartsWith(NotePrefix, StringComparison.Ordinal);
}
