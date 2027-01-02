using System.Text;
using System.Text.Json;
using RuAgent.Protocol.Harness;
using RuAgent.Harness.Core.Completion;
using RuAgent.Harness.Core.Context;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Core.Prompting;

namespace RuAgent.Harness.Core;

/// <summary>
/// Finalizes a model step: tool-call, final-text, repeated-call and unverified-failure
/// branches. Moved verbatim from AgentRunCoordinator; the orchestrator
/// (RunOneStepAsync) keeps the branching decision and delegates here.
/// </summary>
internal sealed partial class AgentRunStepHandlers
{
    private readonly IHarnessEventStore _store;
    private readonly bool _internalRun;
    private readonly Subagents.IAgentFamilyBudget? _familyBudget;
    private readonly IIdGenerator _ids;
    private readonly ITimeProvider _time;
    private readonly IAgentReplyPolicy _replyPolicy;
    private readonly IAgentReplyEffectSink _replyEffects;
    private readonly IAgentActivitySink? _activitySink;
    private readonly AgentToolExecutionPipeline _tools;
    private readonly Func<RunId, CancellationToken, Task>? _waitForPendingCancel;

    public AgentRunStepHandlers(
        IHarnessEventStore store,
        IIdGenerator ids,
        ITimeProvider time,
        IAgentReplyPolicy replyPolicy,
        IAgentReplyEffectSink replyEffects,
        IAgentActivitySink? activitySink,
        AgentToolExecutionPipeline tools,
        bool internalRun = false,
        Subagents.IAgentFamilyBudget? familyBudget = null,
        Func<RunId, CancellationToken, Task>? waitForPendingCancel = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _ids = ids ?? throw new ArgumentNullException(nameof(ids));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _replyPolicy = replyPolicy ?? throw new ArgumentNullException(nameof(replyPolicy));
        _replyEffects = replyEffects ?? throw new ArgumentNullException(nameof(replyEffects));
        _activitySink = activitySink;
        _tools = tools ?? throw new ArgumentNullException(nameof(tools));
        _internalRun = internalRun;
        _familyBudget = familyBudget;
        _waitForPendingCancel = waitForPendingCancel;
    }

    /// <summary>
    /// Commits the terminal failure of an unverified tool result once no recovery note is left.
    /// The model step is audit-only and the run fails with <paramref name="errorCode"/>.
    /// Outstanding verification evidence completes instead (ADR 0039), so it never reaches here.
    /// </summary>
    public async Task<AgentRunStepResult> HandleUnverifiedFailStepAsync(
        AgentRun run,
        ModelStepId modelStepId,
        AssistantStep step,
        string errorCode,
        int droppedCount,
        HarnessPayloadIntent promptReceiptPayload,
        HarnessEventIntent promptComposedEvent,
        CancellationToken cancellationToken,
        string? reasoningText = null)
    {
        const string stepErrorCode = "unverified_after_tool_failure";
        var transition = AgentRunStateMachine.TryTransition(
            run.Status,
            HarnessRunTransition.Fail);
        if (!transition.Accepted)
        {
            throw new InvalidOperationException(transition.ErrorCode);
        }

        var assistantPayloadId = _ids.NewPayloadId();
        var assistantBytes = AssistantStepJsonCodec.Serialize(step);
        var assistantPayload = new HarnessPayloadIntent(
            assistantPayloadId,
            HarnessPayloadKind.AssistantStep,
            // Suppressed prose is audit-only: it must never reach the client.
            HarnessPayloadAudience.InternalOnly,
            HarnessPayloadEncoding.Json,
            Math.Max(assistantBytes.Length, 1),
            assistantBytes);
        var events = new List<HarnessEventIntent>
        {
            promptComposedEvent,
            new(
                _ids.NewEventId(),
                HarnessEventKind.ModelStepCompleted,
                modelStepId: modelStepId,
                payloadId: assistantPayloadId,
                safeCode: stepErrorCode),
        };
        var (reasoningPayload, reasoningEvent) = BuildReasoningCommit(modelStepId, reasoningText);
        var commitPayloads = new List<HarnessPayloadIntent> { promptReceiptPayload, assistantPayload };
        if (reasoningEvent is not null && reasoningPayload is not null)
        {
            events.Add(reasoningEvent);
            commitPayloads.Add(reasoningPayload);
        }
        AddStepUsage(events, commitPayloads, modelStepId, step);
        if (droppedCount > 0)
        {
            events.Add(new HarnessEventIntent(
                _ids.NewEventId(),
                HarnessEventKind.TransientFramesDropped,
                modelStepId: modelStepId,
                safeCount: droppedCount));
        }
        events.Add(new HarnessEventIntent(
            _ids.NewEventId(),
            HarnessEventKind.RunFailed,
            safeCode: errorCode));

        var next = run.Advance(
            transition.Next,
            run.BudgetWindow,
            run.ModelStepsInWindow,
            run.ToolCallsInWindow,
            events.Count,
            _time.UtcNow,
            errorCode);
        var committed = await CommitAsync(
                run,
                next,
                events,
                commitPayloads,
                Array.Empty<ConversationOutboxIntent>(),
                cancellationToken)
            .ConfigureAwait(false);
        return AgentRunStepResult.Blocked(committed, errorCode);
    }

    /// <summary>
    /// Commits a held reply as advice: the decided note is recorded and the run keeps stepping.
    /// The note's safe code is its case marker, so the commit matches the earlier per-case paths.
    /// </summary>
    public Task<AgentRunStepResult> HandleHoldStepAsync(
        AgentRun run,
        ModelStepId modelStepId,
        AssistantStep step,
        int droppedCount,
        StepDecision hold,
        HarnessPayloadIntent promptReceiptPayload,
        HarnessEventIntent promptComposedEvent,
        CancellationToken cancellationToken,
        string? reasoningText) =>
        HandleRecoveryAdviceStepAsync(
            run,
            modelStepId,
            step,
            droppedCount,
            hold.NoteText ?? throw new InvalidOperationException("hold_without_note"),
            hold.PriorNoteCount,
            AgentRecoveryNotes.KindMarker(hold.NoteKind ?? throw new InvalidOperationException("hold_without_note_kind")),
            promptReceiptPayload,
            promptComposedEvent,
            cancellationToken,
            reasoningText,
            hold.RetainAssistantContext,
            hold.KeepReplyVisible);

    /// <summary>The model-step safe code of a held reply that stays visible (ADR 0074).</summary>
    public const string HeldReplySuffix = "_held";

    /// <summary>
    /// Answers a dead-end model step (prose after a failed receipt, or an empty
    /// final step) with one durable recovery note instead of ending the run: the
    /// note lands in the model context as a system entry and the run keeps
    /// stepping. Bounded per case and per window by <see cref="AgentRecoveryNotes"/>;
    /// once the notes are spent the original fail branch takes over unchanged.
    /// A reply held for a completion check (<paramref name="keepReplyVisible"/>) is not erased:
    /// its payload is readable by clients, its step code ends in <see cref="HeldReplySuffix"/>
    /// instead of <c>_advised</c> (which clients rewind), and it settles as a narration row
    /// instead of a retry row (ADR 0074).
    /// </summary>
    private async Task<AgentRunStepResult> HandleRecoveryAdviceStepAsync(
        AgentRun run,
        ModelStepId modelStepId,
        AssistantStep step,
        int droppedCount,
        string noteText,
        int priorNoteCount,
        string noteCode,
        HarnessPayloadIntent promptReceiptPayload,
        HarnessEventIntent promptComposedEvent,
        CancellationToken cancellationToken,
        string? reasoningText,
        bool retainAssistantContext = false,
        bool keepReplyVisible = false)
    {
        var advisedCode = noteCode + (keepReplyVisible ? HeldReplySuffix : "_advised");
        var audience = retainAssistantContext ? HarnessPayloadAudience.ModelContext : HarnessPayloadAudience.InternalOnly;
        if (keepReplyVisible)
        {
            // Client-readable so the reply stays in replay, as narration does; model history
            // keeps its earlier shape, so the look-back guards see the same entries.
            audience = retainAssistantContext
                ? HarnessPayloadAudience.AuthenticatedClient | HarnessPayloadAudience.ModelContext
                : HarnessPayloadAudience.AuthenticatedClient;
        }
        var assistantPayloadId = _ids.NewPayloadId();
        var assistantBytes = AssistantStepJsonCodec.Serialize(step);
        var assistantPayload = new HarnessPayloadIntent(
            assistantPayloadId,
            HarnessPayloadKind.AssistantStep,
            // Commentary remains in model history with its original phase, but never
            // becomes a final conversation reply. Other unusable output is audit-only.
            audience,
            HarnessPayloadEncoding.Json,
            Math.Max(assistantBytes.Length, 1),
            assistantBytes);
        var notePayloadId = _ids.NewPayloadId();
        var noteBytes = Encoding.UTF8.GetBytes(noteText);
        var notePayload = new HarnessPayloadIntent(
            notePayloadId,
            HarnessPayloadKind.ModelContextNote,
            HarnessPayloadAudience.ModelContext,
            HarnessPayloadEncoding.Utf8Text,
            noteBytes.Length,
            noteBytes);
        var events = new List<HarnessEventIntent>
        {
            promptComposedEvent,
            new(
                _ids.NewEventId(),
                HarnessEventKind.ModelStepCompleted,
                modelStepId: modelStepId,
                payloadId: assistantPayloadId,
                safeCount: step.ToolCalls.Count,
                safeCode: advisedCode),
        };
        var (reasoningPayload, reasoningEvent) = BuildReasoningCommit(modelStepId, reasoningText);
        var commitPayloads = new List<HarnessPayloadIntent>
        {
            promptReceiptPayload,
            assistantPayload,
            notePayload,
        };
        if (reasoningEvent is not null && reasoningPayload is not null)
        {
            events.Add(reasoningEvent);
            commitPayloads.Add(reasoningPayload);
        }
        AddStepUsage(events, commitPayloads, modelStepId, step);
        if (droppedCount > 0)
        {
            events.Add(new HarnessEventIntent(
                _ids.NewEventId(),
                HarnessEventKind.TransientFramesDropped,
                modelStepId: modelStepId,
                safeCount: droppedCount));
        }

        events.Add(new HarnessEventIntent(
            _ids.NewEventId(),
            HarnessEventKind.RunNoteAdded,
            modelStepId: modelStepId,
            payloadId: notePayloadId,
            safeCode: noteCode));

        var next = run.Advance(
            run.Status,
            run.BudgetWindow,
            run.ModelStepsInWindow,
            run.ToolCallsInWindow,
            events.Count,
            _time.UtcNow);
        var committed = await CommitAsync(
                run,
                next,
                events,
                commitPayloads,
                Array.Empty<ConversationOutboxIntent>(),
                cancellationToken)
            .ConfigureAwait(false);
        if (keepReplyVisible)
        {
            // The reply settles where it streamed, as a steer-continued reply does. Published
            // after the commit so a lost race never shows narration replay does not store.
            if (!string.IsNullOrWhiteSpace(step.Text))
            {
                AgentActivityProjector.PublishSafe(
                    _activitySink,
                    committed.RunId,
                    AgentActivityProjector.ProjectNarration(modelStepId, step.Text));
            }
        }
        else
        {
            AgentActivityProjector.PublishSafe(
                _activitySink,
                run.RunId,
                AgentActivityProjector.ProjectRetry(modelStepId, priorNoteCount + 1, causeSafeCode: noteCode));
        }

        return new AgentRunStepResult(committed, Array.Empty<ToolExecutionReceipt>());
    }

    /// <summary>
    /// Answers a model step the runner rejected with a model-repairable code
    /// (malformed, unavailable or invalid tool call/selection) with one durable
    /// recovery note instead of ending the run. The runner threw before producing
    /// an assistant step, so the note is the whole commit; the run stays Running
    /// and the next step is the model's chance to re-issue a valid call. Bounded
    /// by <see cref="AgentRecoveryNotes"/>; once the notes are spent the
    /// coordinator's original fail path takes over.
    /// </summary>
    public async Task<AgentRunStepResult> HandleModelRepairableFailureStepAsync(
        AgentRun run,
        ModelStepId modelStepId,
        string errorCode,
        int priorNoteCount,
        CancellationToken cancellationToken)
    {
        var notePayloadId = _ids.NewPayloadId();
        var noteBytes = Encoding.UTF8.GetBytes(
            AgentRecoveryNotes.BuildModelRepairableNote(errorCode));
        var notePayload = new HarnessPayloadIntent(
            notePayloadId,
            HarnessPayloadKind.ModelContextNote,
            HarnessPayloadAudience.ModelContext,
            HarnessPayloadEncoding.Utf8Text,
            noteBytes.Length,
            noteBytes);
        var events = new List<HarnessEventIntent>
        {
            new(
                _ids.NewEventId(),
                HarnessEventKind.ModelStepCompleted,
                modelStepId: modelStepId,
                safeCode: errorCode + "_advised"),
            new(
                _ids.NewEventId(),
                HarnessEventKind.RunNoteAdded,
                modelStepId: modelStepId,
                payloadId: notePayloadId,
                safeCode: errorCode),
        };

        var next = run.Advance(
            run.Status,
            run.BudgetWindow,
            run.ModelStepsInWindow,
            run.ToolCallsInWindow,
            events.Count,
            _time.UtcNow);
        var committed = await CommitAsync(
                run,
                next,
                events,
                new[] { notePayload },
                Array.Empty<ConversationOutboxIntent>(),
                cancellationToken)
            .ConfigureAwait(false);
        AgentActivityProjector.PublishSafe(
            _activitySink,
            run.RunId,
            AgentActivityProjector.ProjectRetry(modelStepId, priorNoteCount + 1, causeSafeCode: errorCode));
        return new AgentRunStepResult(committed, Array.Empty<ToolExecutionReceipt>());
    }

    /// <summary>
    /// Answers a detected repetition with one corrective note instead of ending
    /// the run: the note lands in the model context as a system entry and the run
    /// keeps stepping, so a weak model can change its arguments. Bounded by
    /// <see cref="ConsecutiveToolCallGuard.MaximumRepairNotes"/>; once the notes
    /// are spent the stop branch takes over.
    /// </summary>
    public async Task<AgentRunStepResult> HandleRepetitionAdviceStepAsync(
        AgentRun run,
        ModelStepId modelStepId,
        AssistantStep step,
        string? receiptCode,
        int priorNoteCount,
        int droppedCount,
        HarnessPayloadIntent promptReceiptPayload,
        HarnessEventIntent promptComposedEvent,
        CancellationToken cancellationToken,
        string? reasoningText = null)
    {
        const string advisedCode = "repeated_tool_call_advised";
        var assistantPayloadId = _ids.NewPayloadId();
        var assistantBytes = AssistantStepJsonCodec.Serialize(step);
        var assistantPayload = new HarnessPayloadIntent(
            assistantPayloadId,
            HarnessPayloadKind.AssistantStep,
            // No tool was dispatched: retain the rejected calls for audit only.
            HarnessPayloadAudience.InternalOnly,
            HarnessPayloadEncoding.Json,
            Math.Max(assistantBytes.Length, 1),
            assistantBytes);
        var notePayloadId = _ids.NewPayloadId();
        var noteBytes = Encoding.UTF8.GetBytes(
            ConsecutiveToolCallGuard.BuildRepairNote(receiptCode));
        var notePayload = new HarnessPayloadIntent(
            notePayloadId,
            HarnessPayloadKind.ModelContextNote,
            HarnessPayloadAudience.ModelContext,
            HarnessPayloadEncoding.Utf8Text,
            noteBytes.Length,
            noteBytes);
        var events = new List<HarnessEventIntent>
        {
            promptComposedEvent,
            new(
                _ids.NewEventId(),
                HarnessEventKind.ModelStepCompleted,
                modelStepId: modelStepId,
                payloadId: assistantPayloadId,
                safeCount: step.ToolCalls.Count,
                safeCode: advisedCode),
        };
        var (reasoningPayload, reasoningEvent) = BuildReasoningCommit(modelStepId, reasoningText);
        var commitPayloads = new List<HarnessPayloadIntent> { promptReceiptPayload, assistantPayload, notePayload };
        if (reasoningEvent is not null && reasoningPayload is not null)
        {
            events.Add(reasoningEvent);
            commitPayloads.Add(reasoningPayload);
        }
        AddStepUsage(events, commitPayloads, modelStepId, step);
        if (droppedCount > 0)
        {
            events.Add(new HarnessEventIntent(
                _ids.NewEventId(),
                HarnessEventKind.TransientFramesDropped,
                modelStepId: modelStepId,
                safeCount: droppedCount));
        }

        events.Add(new HarnessEventIntent(
            _ids.NewEventId(),
            HarnessEventKind.RunNoteAdded,
            modelStepId: modelStepId,
            payloadId: notePayloadId,
            safeCode: "repeated_tool_call"));

        var next = run.Advance(
            run.Status,
            run.BudgetWindow,
            run.ModelStepsInWindow,
            run.ToolCallsInWindow,
            events.Count,
            _time.UtcNow);
        var committed = await CommitAsync(
                run,
                next,
                events,
                commitPayloads,
                Array.Empty<ConversationOutboxIntent>(),
                cancellationToken)
            .ConfigureAwait(false);
        AgentActivityProjector.PublishSafe(
            _activitySink,
            run.RunId,
            AgentActivityProjector.ProjectRetry(modelStepId, priorNoteCount + 1,
                causeSafeCode: "repeated_tool_call"));
        return new AgentRunStepResult(committed, Array.Empty<ToolExecutionReceipt>());
    }

    /// <summary>
    /// The repetition survived the repair notes the model was given to change course,
    /// so the run ends with <c>repeated_tool_call</c>.
    /// </summary>
    public async Task<AgentRunStepResult> HandleRepeatedToolStepAsync(
        AgentRun run,
        ModelStepId modelStepId,
        AssistantStep step,
        HarnessPayloadIntent promptReceiptPayload,
        HarnessEventIntent promptComposedEvent,
        CancellationToken cancellationToken,
        string? reasoningText = null)
    {
        const string errorCode = "repeated_tool_call";
        var transition = AgentRunStateMachine.TryTransition(
            run.Status,
            HarnessRunTransition.Fail);
        if (!transition.Accepted)
        {
            throw new InvalidOperationException(transition.ErrorCode);
        }

        var assistantPayloadId = _ids.NewPayloadId();
        var assistantBytes = AssistantStepJsonCodec.Serialize(step);
        var assistantPayload = new HarnessPayloadIntent(
            assistantPayloadId,
            HarnessPayloadKind.AssistantStep,
            // No tool was dispatched: retain the rejected calls for audit only.
            HarnessPayloadAudience.InternalOnly,
            HarnessPayloadEncoding.Json,
            Math.Max(assistantBytes.Length, 1),
            assistantBytes);
        var events = new List<HarnessEventIntent>
        {
            promptComposedEvent,
            new(
                _ids.NewEventId(),
                HarnessEventKind.ModelStepCompleted,
                modelStepId: modelStepId,
                payloadId: assistantPayloadId,
                safeCount: step.ToolCalls.Count,
                safeCode: errorCode),
            new HarnessEventIntent(
                _ids.NewEventId(),
                HarnessEventKind.RunFailed,
                safeCode: errorCode),
        };
        var (reasoningPayload, reasoningEvent) = BuildReasoningCommit(modelStepId, reasoningText);
        var commitPayloads = new List<HarnessPayloadIntent> { promptReceiptPayload, assistantPayload };
        if (reasoningEvent is not null && reasoningPayload is not null)
        {
            events.Insert(2, reasoningEvent);
            commitPayloads.Add(reasoningPayload);
        }
        AddStepUsage(events, commitPayloads, modelStepId, step);
        var next = run.Advance(
            transition.Next,
            run.BudgetWindow,
            run.ModelStepsInWindow,
            run.ToolCallsInWindow,
            events.Count,
            _time.UtcNow,
            errorCode);
        var committed = await CommitAsync(
                run,
                next,
                events,
                commitPayloads,
                Array.Empty<ConversationOutboxIntent>(),
                cancellationToken)
            .ConfigureAwait(false);
        return AgentRunStepResult.Blocked(committed, errorCode);
    }

    public async Task<AgentRunStepResult> HandleToolStepAsync(
        AgentRun run,
        ModelStepId modelStepId,
        AssistantStep step,
        int modelDroppedCount,
        HarnessPayloadIntent promptReceiptPayload,
        HarnessEventIntent promptComposedEvent,
        CancellationToken cancellationToken,
        string? reasoningText = null,
        ProviderContinuation? providerContinuation = null,
        AdvisorConsultationSource? advisorSource = null)
    {
        var reservation = _internalRun ? Subagents.SubagentBudgetPolicy.ReserveToolCalls(run, step.ToolCalls.Count, _time.UtcNow)
            : AgentBudgetPolicy.ReserveToolCalls(run, step.ToolCalls.Count, _time.UtcNow, allowAutomaticWindow: true);
        if (reservation.Granted && _familyBudget is not null
            && !await _familyBudget.ReserveToolsAsync(run, modelStepId, step.ToolCalls.Count, cancellationToken).ConfigureAwait(false))
        {
            // A pending cancel marks the family cancelled before it commits the run; wait for
            // that terminal state instead of failing the run with a budget code.
            if (_waitForPendingCancel is not null)
                await _waitForPendingCancel(run.RunId, cancellationToken).ConfigureAwait(false);
            var current = await _store.GetRunAsync(run.RunId, cancellationToken).ConfigureAwait(false)
                ?? throw new KeyNotFoundException("run_not_found");
            if (current.State != HarnessRunState.Running)
                return AgentRunStepResult.Blocked(current, current.TerminalErrorCode ?? "run_not_runnable");
            reservation = Subagents.SubagentBudgetPolicy.Reject(run, "subagent_family_budget_exhausted", _time.UtcNow);
        }
        var assistantBytes = AssistantStepJsonCodec.Serialize(step);
        var assistantPayloadId = _ids.NewPayloadId();
        var modelPayload = new HarnessPayloadIntent(
            assistantPayloadId,
            HarnessPayloadKind.AssistantStep,
            !reservation.Granted ? HarnessPayloadAudience.InternalOnly
                : HarnessPayloadAudience.AuthenticatedClient | HarnessPayloadAudience.ModelContext,
            HarnessPayloadEncoding.Json,
            Math.Max(assistantBytes.Length, 1),
            assistantBytes);

        // ReserveToolCalls computes counters for a one-event commit. The prompt
        // receipt is persisted beside the model completion, so advance the same
        // counters with the complete write set below (two events, three when the
        // step recorded reasoning).
        // A refused reservation has already failed the run: the step is audit-only and the
        // run ends with the reservation's code, as it does for a child.
        var stepCompletedEvent = new HarnessEventIntent(
            _ids.NewEventId(),
            HarnessEventKind.ModelStepCompleted,
            modelStepId: modelStepId,
            payloadId: assistantPayloadId,
            safeCount: step.ToolCalls.Count,
            safeCode: reservation.ErrorCode);
        var (reasoningPayload, reasoningEvent) = BuildReasoningCommit(modelStepId, reasoningText);
        var stepEvents = new List<HarnessEventIntent> { promptComposedEvent, stepCompletedEvent };
        if (!reservation.Granted)
            stepEvents.Add(new(_ids.NewEventId(), HarnessEventKind.RunFailed, safeCode: reservation.ErrorCode));
        var stepPayloads = new List<HarnessPayloadIntent> { promptReceiptPayload, modelPayload };
        if (reservation.Granted) AddProviderContinuation(stepEvents, stepPayloads, modelStepId, providerContinuation);
        // Tool-calling steps report usage too. Only the final reply recorded it, so a
        // long run published one reading at its end and every context meter ran on
        // byte estimates for the whole turn (and the Host's estimate anchor starved).
        if (step.Usage is not null && (reservation.Granted || !_internalRun))
        {
            var usageBytes = SerializeUsage(step.Usage);
            var usagePayloadId = _ids.NewPayloadId();
            stepPayloads.Add(new HarnessPayloadIntent(
                usagePayloadId,
                HarnessPayloadKind.ModelUsage,
                HarnessPayloadAudience.AuthenticatedClient | HarnessPayloadAudience.ModelContext,
                HarnessPayloadEncoding.Json,
                Math.Max(usageBytes.Length, 1),
                usageBytes));
            stepEvents.Add(new HarnessEventIntent(
                _ids.NewEventId(),
                HarnessEventKind.ModelUsageRecorded,
                modelStepId: modelStepId,
                payloadId: usagePayloadId,
                safeCode: "reported"));
        }
        if (reasoningEvent is not null && reasoningPayload is not null)
        {
            stepEvents.Add(reasoningEvent);
            stepPayloads.Add(reasoningPayload);
        }
        var reservationNext = run.Advance(
            reservation.NextRun.Status,
            reservation.NextRun.BudgetWindow,
            reservation.NextRun.ModelStepsInWindow,
            reservation.NextRun.ToolCallsInWindow,
            appendedEventCount: stepEvents.Count,
            updatedAt: _time.UtcNow,
            terminalErrorCode: reservation.NextRun.TerminalErrorCode);
        try
        {
            run = await CommitAsync(
                    run,
                    reservationNext,
                    stepEvents,
                    stepPayloads,
                    Array.Empty<ConversationOutboxIntent>(),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (AgentRunStateException conflict) when (conflict.Code == "run_version_conflict")
        {
            // The tool calls have not been dispatched yet: the step was recorded against a
            // version another writer advanced (/compact, /skill, recovery). Re-read the run
            // and let the next pass decide again instead of failing it for a race. The
            // family-budget reservation above is not released (the interface has no
            // rollback); for an internal run that only over-counts the fail-closed pool.
            var current = await _store.GetRunAsync(run.RunId, cancellationToken).ConfigureAwait(false)
                ?? throw new KeyNotFoundException("run_not_found");
            if (current.State == HarnessRunState.Running)
                await SuppressedModelStep.CloseAsync(_store, _ids, _time, run.RunId, modelStepId, cancellationToken)
                    .ConfigureAwait(false);
            return AgentRunStepResult.Blocked(current, "run_changed_during_generation");
        }
        if (!string.IsNullOrWhiteSpace(step.Text))
        {
            // The model said something before it reached for the tool. That sentence gets a
            // row of its own so a reader watching the run sees it as it happens, instead of
            // only finding out at the end what the run had been doing all along. Published
            // after the step commit on purpose: a commit that lost its race is swallowed
            // above and the next pass steps again, so an early row would show the same
            // narration twice while durable replay keeps none.
            AgentActivityProjector.PublishSafe(
                _activitySink,
                run.RunId,
                AgentActivityProjector.ProjectNarration(modelStepId, step.Text));
        }
        if (!reservation.Granted)
        {
            return AgentRunStepResult.Blocked(run, reservation.ErrorCode!);
        }

        var result = await _tools.ExecuteAsync(
                run,
                modelStepId,
                step.ToolCalls,
                modelDroppedCount,
                cancellationToken,
                advisorSource)
            .ConfigureAwait(false);
        return new AgentRunStepResult(result.Run, result.Receipts, result.ErrorCode);
    }

    /// <summary>
    /// Commits a would-be final reply as narration because the user steered the run while
    /// it was written (ADR 0056). The step keeps its model history (text, usage, reasoning
    /// and provider continuation, as a tool step does) and the run stays running, so the
    /// next step delivers the steer at this text-only boundary. It never reaches the
    /// conversation outbox: the reply the user keeps is the one that ends the run.
    /// </summary>
    public async Task<AgentRunStepResult> HandleSteerContinueStepAsync(
        AgentRun run,
        ModelStepId modelStepId,
        AssistantStep step,
        int droppedCount,
        HarnessPayloadIntent promptReceiptPayload,
        HarnessEventIntent promptComposedEvent,
        CancellationToken cancellationToken,
        string? reasoningText = null,
        ProviderContinuation? providerContinuation = null)
    {
        var assistantBytes = AssistantStepJsonCodec.Serialize(step);
        var assistantPayloadId = _ids.NewPayloadId();
        var payloads = new List<HarnessPayloadIntent>
        {
            promptReceiptPayload,
            new(
                assistantPayloadId,
                HarnessPayloadKind.AssistantStep,
                HarnessPayloadAudience.AuthenticatedClient | HarnessPayloadAudience.ModelContext,
                HarnessPayloadEncoding.Json,
                Math.Max(assistantBytes.Length, 1),
                assistantBytes),
        };
        var events = new List<HarnessEventIntent>
        {
            promptComposedEvent,
            new(
                _ids.NewEventId(),
                HarnessEventKind.ModelStepCompleted,
                modelStepId: modelStepId,
                payloadId: assistantPayloadId,
                safeCount: step.ToolCalls.Count),
        };
        var (reasoningPayload, reasoningEvent) = BuildReasoningCommit(modelStepId, reasoningText);
        if (reasoningEvent is not null && reasoningPayload is not null)
        {
            events.Add(reasoningEvent);
            payloads.Add(reasoningPayload);
        }

        AddStepUsage(events, payloads, modelStepId, step);
        AddProviderContinuation(events, payloads, modelStepId, providerContinuation);
        if (droppedCount > 0)
        {
            events.Add(new HarnessEventIntent(
                _ids.NewEventId(),
                HarnessEventKind.TransientFramesDropped,
                modelStepId: modelStepId,
                safeCount: droppedCount));
        }

        var next = run.Advance(
            run.Status,
            run.BudgetWindow,
            run.ModelStepsInWindow,
            run.ToolCallsInWindow,
            events.Count,
            _time.UtcNow);
        var committed = await CommitAsync(
                run,
                next,
                events,
                payloads,
                Array.Empty<ConversationOutboxIntent>(),
                cancellationToken)
            .ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(step.Text))
        {
            // Published after the step commit on purpose, as the tool-step path does: a commit
            // that lost its race is swallowed by the coordinator and the next pass steps again,
            // so an early row would show narration durable replay never stores (and could
            // repeat it on the retried pass).
            AgentActivityProjector.PublishSafe(
                _activitySink,
                committed.RunId,
                AgentActivityProjector.ProjectNarration(modelStepId, step.Text));
        }

        return new AgentRunStepResult(committed, Array.Empty<ToolExecutionReceipt>());
    }

    /// <summary>
    /// Commits an accepted non-blank final reply. Blank replies are decided earlier by the
    /// policy (empty-reply rule), so this is reached only with visible text.
    /// </summary>
    public async Task<AgentRunStepResult> HandleFinalStepAsync(
        AgentRun run,
        ModelStepId modelStepId,
        AssistantStep step,
        int droppedCount,
        HarnessPayloadIntent promptReceiptPayload,
        HarnessEventIntent promptComposedEvent,
        CancellationToken cancellationToken,
        string? reasoningText = null,
        ProviderContinuation? providerContinuation = null)
    {
        var stateChange = AgentRunStateMachine.TryTransition(
            run.Status,
            _internalRun ? HarnessRunTransition.CompleteSubagent : HarnessRunTransition.BeginFinalHistory);
        if (!stateChange.Accepted)
        {
            throw new InvalidOperationException(stateChange.ErrorCode);
        }

        // The policy routes blank text to the empty-reply rule, so an accepted final reply has text.
        var finalText = step.Text ?? throw new InvalidOperationException("final_reply_without_text");
        var reply = await _replyPolicy
            .PrepareAsync(run, finalText, cancellationToken)
            .ConfigureAwait(false);
        var payloadId = _ids.NewPayloadId();
        var bytes = Encoding.UTF8.GetBytes(reply.VisibleText);
        var payload = new HarnessPayloadIntent(
            payloadId,
            HarnessPayloadKind.AssistantText,
            HarnessPayloadAudience.AuthenticatedClient | HarnessPayloadAudience.ModelContext,
            HarnessPayloadEncoding.Utf8Text,
            Math.Max(bytes.Length, 1),
            bytes);
        var payloads = new List<HarnessPayloadIntent> { promptReceiptPayload, payload };
        var continuationEvents = new List<HarnessEventIntent>();
        AddProviderContinuation(continuationEvents, payloads, modelStepId, providerContinuation);
        PayloadId? usagePayloadId = null;
        if (step.Usage is not null)
        {
            var usageBytes = SerializeUsage(step.Usage);
            usagePayloadId = _ids.NewPayloadId();
            payloads.Add(new HarnessPayloadIntent(
                usagePayloadId.Value,
                HarnessPayloadKind.ModelUsage,
                HarnessPayloadAudience.AuthenticatedClient | HarnessPayloadAudience.ModelContext,
                HarnessPayloadEncoding.Json,
                Math.Max(usageBytes.Length, 1),
                usageBytes));
        }
        var (reasoningPayload, reasoningEvent) = BuildReasoningCommit(modelStepId, reasoningText);
        if (reasoningEvent is not null && reasoningPayload is not null)
        {
            payloads.Add(reasoningPayload);
        }
        var events = new List<HarnessEventIntent>
        {
            promptComposedEvent,
            new(
                _ids.NewEventId(),
                HarnessEventKind.ModelStepCompleted,
                modelStepId: modelStepId,
                payloadId: payloadId),
        };
        events.AddRange(continuationEvents);
        if (usagePayloadId is { } usageId)
        {
            events.Add(new HarnessEventIntent(
                _ids.NewEventId(),
                HarnessEventKind.ModelUsageRecorded,
                modelStepId: modelStepId,
                payloadId: usageId,
                safeCode: "reported"));
        }
        if (reasoningEvent is not null)
        {
            events.Add(reasoningEvent);
        }
        if (droppedCount > 0)
        {
            events.Add(new HarnessEventIntent(
                _ids.NewEventId(),
                HarnessEventKind.TransientFramesDropped,
                modelStepId: modelStepId,
                safeCount: droppedCount));
        }

        var next = run.Advance(
            stateChange.Next,
            run.BudgetWindow,
            run.ModelStepsInWindow,
            run.ToolCallsInWindow,
            events.Count,
            _time.UtcNow);
        run = await CommitAsync(
                run,
                next,
                events,
                payloads,
                _internalRun ? Array.Empty<ConversationOutboxIntent>() : new[]
                {
                    new ConversationOutboxIntent(
                        _ids.NewEventId(),
                        run.SessionId,
                        payloadId,
                        ConversationOutboxRole.Assistant,
                        HistoryWaitKind.FinalBeforeCompletion),
                },
                cancellationToken)
            .ConfigureAwait(false);
        try
        {
            await _replyEffects
                .ApplyAsync(run, reply, modelStepId, CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (Exception)
        {
            AgentActivityProjector.PublishSafe(
                _activitySink,
                run.RunId,
                AgentActivityProjector.ProjectModelStep(
                    modelStepId,
                    AgentActivityState.Failed,
                    safeCode: "reply_effect_failed"));
        }
        return new AgentRunStepResult(run, Array.Empty<ToolExecutionReceipt>());
    }

    /// <summary>
    /// Records the provider-reported usage of a step that does not reach the tool or final
    /// branch (a held, truncated, failed or repetition-guarded reply). The provider billed
    /// those tokens too; without this the run's usage, cost and context meters skipped them.
    /// </summary>
    /// <remarks>The usage event goes right after <c>model.step_completed</c>, as on the tool branch.</remarks>
    private void AddStepUsage(
        List<HarnessEventIntent> events,
        List<HarnessPayloadIntent> payloads,
        ModelStepId modelStepId,
        AssistantStep step)
    {
        if (step.Usage is null) return;
        var usageBytes = SerializeUsage(step.Usage);
        var usagePayloadId = _ids.NewPayloadId();
        payloads.Add(new HarnessPayloadIntent(
            usagePayloadId,
            HarnessPayloadKind.ModelUsage,
            HarnessPayloadAudience.AuthenticatedClient | HarnessPayloadAudience.ModelContext,
            HarnessPayloadEncoding.Json,
            Math.Max(usageBytes.Length, 1),
            usageBytes));
        var completed = events.FindIndex(item => item.Kind == HarnessEventKind.ModelStepCompleted);
        events.Insert(completed < 0 ? events.Count : completed + 1, new HarnessEventIntent(
            _ids.NewEventId(),
            HarnessEventKind.ModelUsageRecorded,
            modelStepId: modelStepId,
            payloadId: usagePayloadId,
            safeCode: "reported"));
    }

    private static byte[] SerializeUsage(ModelUsage usage)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            usage.WriteTo(writer);
        }

        return stream.ToArray();
    }

    /// <summary>
    /// Builds the durable reasoning record for a model step. Reasoning is
    /// observational only: it rides a client-visible payload the model context
    /// never binds, so reopening a session can show what the model was thinking
    /// without feeding it back into a later prompt.
    /// </summary>
    private (HarnessPayloadIntent? Payload, HarnessEventIntent? Event) BuildReasoningCommit(
        ModelStepId modelStepId,
        string? reasoningText)
    {
        var excerpt = ClipReasoning(reasoningText);
        if (excerpt is null)
        {
            return (null, null);
        }

        var bytes = Encoding.UTF8.GetBytes(excerpt);
        // Derived from the step, so the live thinking row could already name it.
        var payloadId = ModelReasoningPayloadId.For(modelStepId);
        var payload = new HarnessPayloadIntent(
            payloadId,
            HarnessPayloadKind.ModelReasoning,
            HarnessPayloadAudience.AuthenticatedClient,
            HarnessPayloadEncoding.Utf8Text,
            Math.Max(bytes.Length, 1),
            bytes);
        var evt = new HarnessEventIntent(
            _ids.NewEventId(),
            HarnessEventKind.ModelReasoningRecorded,
            modelStepId: modelStepId,
            payloadId: payloadId,
            safeCode: "recorded");
        return (payload, evt);
    }

    private void AddProviderContinuation(
        List<HarnessEventIntent> events,
        List<HarnessPayloadIntent> payloads,
        ModelStepId modelStepId,
        ProviderContinuation? continuation)
    {
        if (continuation is null) return;
        var envelope = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new
        {
            model_step_id = modelStepId.Value,
            continuation.Provider,
            continuation.Protocol,
            continuation.Model,
            continuation.Version,
            output_items = continuation.OutputItems,
        });
        if (envelope.Length > ProviderContinuation.MaximumEnvelopeBytes)
            throw new RuAgent.Protocol.AgentProtocolException("provider_continuation_too_large");
        var payloadId = _ids.NewPayloadId();
        payloads.Add(new HarnessPayloadIntent(
            payloadId,
            HarnessPayloadKind.ProviderContinuation,
            HarnessPayloadAudience.InternalOnly,
            HarnessPayloadEncoding.Opaque,
            ProviderContinuation.MaximumEnvelopeBytes,
            envelope));
        events.Add(new HarnessEventIntent(
            _ids.NewEventId(),
            HarnessEventKind.ProviderContinuationRecorded,
            modelStepId: modelStepId,
            payloadId: payloadId,
            safeCode: continuation.Protocol));
    }

    /// <summary>
    /// The reasoning a step stores: all of it up to <see cref="ModelReasoningPayloadId.MaximumBytes"/>.
    /// It used to keep only the last 8,000 characters, so a reopened chat could never show
    /// how a long deliberation began. Past the bound the head is kept and the cut is stated.
    /// </summary>
    internal static string? ClipReasoning(string? reasoningText)
    {
        if (string.IsNullOrWhiteSpace(reasoningText))
        {
            return null;
        }

        var trimmed = reasoningText.Trim();
        if (Encoding.UTF8.GetByteCount(trimmed) <= ModelReasoningPayloadId.MaximumBytes)
        {
            return trimmed;
        }

        var budget = ModelReasoningPayloadId.MaximumBytes - Encoding.UTF8.GetByteCount(ModelReasoningPayloadId.TruncationNote);
        var bytes = 0;
        var index = 0;
        while (index < trimmed.Length)
        {
            var length = char.IsSurrogatePair(trimmed, index) ? 2 : 1;
            var size = Encoding.UTF8.GetByteCount(trimmed.AsSpan(index, length));
            if (bytes + size > budget)
            {
                break;
            }

            bytes += size;
            index += length;
        }

        return trimmed[..index].TrimEnd() + ModelReasoningPayloadId.TruncationNote;
    }

    private async Task<AgentRun> CommitAsync(
        AgentRun current,
        AgentRun next,
        IReadOnlyList<HarnessEventIntent> events,
        IReadOnlyList<HarnessPayloadIntent> payloads,
        IReadOnlyList<ConversationOutboxIntent> outbox,
        CancellationToken cancellationToken)
    {
        var result = await _store.CommitAsync(
                new HarnessCommit(
                    current.RunId,
                    current.Version,
                    next,
                    events,
                    payloads,
                    outbox),
                cancellationToken)
            .ConfigureAwait(false);
        return result.Outcome switch
        {
            HarnessCommitOutcome.Committed => result.Run!,
            HarnessCommitOutcome.VersionConflict =>
                throw new AgentRunStateException("run_version_conflict"),
            HarnessCommitOutcome.RunNotFound =>
                throw new KeyNotFoundException("run_not_found"),
            _ => throw new AgentRunStateException("unknown_commit_outcome"),
        };
    }
}
