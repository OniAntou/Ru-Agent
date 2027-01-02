using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RuAgent.Harness.Core.Approval;
using RuAgent.Harness.Core.Completion;
using RuAgent.Harness.Core.Context;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Core.Prompting;

// Generic preparation payload handling: PreparedPayloads with kind RecoveryOpaque are kept byte-exact
// and encrypted as InternalOnly/Opaque via HarnessPayloadStore without file-specific branches.
// The Host gateway maps recovery references to Broker restore content without exposing bytes.

namespace RuAgent.Harness.Core;

public sealed partial class AgentRunCoordinator
{
    private readonly IHarnessEventStore _store;
    private readonly AgentContextAssembler _contextAssembler;
    private readonly IIdGenerator _ids;
    private readonly ITimeProvider _time;
    private readonly AgentToolExecutionPipeline _tools;
    private readonly AgentRunCompaction _compaction;
    private readonly AgentRunLifecycle _lifecycle;
    private readonly AgentRunStepHandlers _steps;
    private readonly AgentModelInvocation _invocation;
    private readonly IRetainedApprovalStash _retainedStash;
    private readonly Func<RunId, CancellationToken, Task>? _approvalResolutionRaceHook;
    private readonly bool _internalRun;
    private readonly bool _recommendAdvisor;
    private readonly Subagents.IAgentFamilyBudget? _familyBudget;
    private readonly Subagents.ISubagentInbox? _subagentInbox;
    private readonly Steering.IRunSteerInbox? _steerInbox;
    private readonly IAgentActivitySink? _activitySink;

    public AgentRunCoordinator(
        IModelStepRunner model,
        IToolGateway gateway,
        IHarnessEventStore store,
        AgentContextAssembler contextAssembler,
        IIdGenerator ids,
        ITimeProvider time,
        ToolCallScheduler scheduler,
        TransientFrameBuffer frames,
        ITransientContentRedactor? transientRedactor = null,
        IModelContextLimitProvider? contextLimit = null,
        IAgentActivitySink? activitySink = null,
        IAgentReplyPolicy? replyPolicy = null,
        IAgentReplyEffectSink? replyEffects = null,
        ISystemPromptContextProvider? promptContextProvider = null,
        ContextBudgetPolicy? contextBudgetPolicy = null,
        IRetainedApprovalStash? retainedStash = null,
        Func<RunId, CancellationToken, Task>? approvalResolutionRaceHook = null,
        bool internalRun = false,
        Subagents.IAgentFamilyBudget? familyBudget = null,
        Subagents.ISubagentInbox? subagentInbox = null,
        bool recommendAdvisor = false,
        Steering.IRunSteerInbox? steerInbox = null,
        ITransientContentRedactor? reasoningRedactor = null,
        bool? allowAdvisorConsultation = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _retainedStash = retainedStash ?? new InMemoryRetainedApprovalStash(time);
        _approvalResolutionRaceHook = approvalResolutionRaceHook;
        _internalRun = internalRun;
        _familyBudget = familyBudget;
        _subagentInbox = subagentInbox;
        // Steers come from the user, so only a root run receives them (ADR 0056).
        _steerInbox = internalRun ? null : steerInbox;
        _activitySink = activitySink;
        _contextAssembler = contextAssembler
            ?? throw new ArgumentNullException(nameof(contextAssembler));
        _ids = ids ?? throw new ArgumentNullException(nameof(ids));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _compaction = new AgentRunCompaction(
            _store,
            _contextAssembler,
            _ids,
            _time,
            contextLimit,
            contextBudgetPolicy ?? CreateBudgetPolicy(),
            activitySink,
            model as IContextCheckpointSummarizer,
            promptContextProvider,
            familyBudget,
            internalRun);
        _tools = new AgentToolExecutionPipeline(
            gateway ?? throw new ArgumentNullException(nameof(gateway)),
            store,
            ids,
            time,
            scheduler ?? throw new ArgumentNullException(nameof(scheduler)),
            frames,
            transientRedactor ?? PassthroughTransientContentRedactor.Instance,
            activitySink,
            _retainedStash,
            allowUserInput: !internalRun,
            allowAdvisorConsultation: allowAdvisorConsultation ?? !internalRun,
            advisor: model as IAdvisorConsultant);
        // Only a root run whose user selected an advisor is recommended to consult it (ADR 0047).
        _recommendAdvisor = recommendAdvisor && !internalRun && model is IAdvisorConsultant;
        _lifecycle = new AgentRunLifecycle(
            _store,
            _ids,
            _time,
            gateway as IToolRunCancellation);
        _steps = new AgentRunStepHandlers(
            _store,
            _ids,
            _time,
            replyPolicy ?? new PassthroughAgentReplyPolicy(),
            replyEffects ?? new NoopAgentReplyEffectSink(),
            activitySink,
            _tools,
            internalRun,
            familyBudget,
            WaitForPendingCancelAsync);
        _invocation = new AgentModelInvocation(
            model ?? throw new ArgumentNullException(nameof(model)),
            promptContextProvider ?? throw new ArgumentNullException(nameof(promptContextProvider)),
            frames ?? throw new ArgumentNullException(nameof(frames)),
            transientRedactor ?? PassthroughTransientContentRedactor.Instance,
            activitySink,
            _ids,
            _time,
            _lifecycle,
            _compaction.NormalTriggerTokens,
            reasoningRedactor);
    }

    /// <summary>
    /// Builds a <see cref="ContextBudgetPolicy"/> from settings compaction ratios,
    /// falling back to <see cref="ContextBudgetPolicyOptions"/> defaults so every
    /// call site keeps working and an invalid pair can never break the run
    /// (fail-closed to defaults). Spec: 0 &lt; target &lt; trigger &lt; 1. An optional
    /// user-set trigger in tokens is validated on its own: an out-of-range value is
    /// dropped (automatic trigger) without discarding a valid ratio pair.
    /// </summary>
    public static ContextBudgetPolicy CreateBudgetPolicy(
        double triggerRatio = ContextBudgetPolicyOptions.DefaultNormalTriggerRatio,
        double targetRatio = ContextBudgetPolicyOptions.DefaultNormalTargetRatio,
        long? triggerTokens = null)
    {
        var tokens = ContextBudgetPolicyOptions.IsValidTriggerTokens(triggerTokens) ? triggerTokens : null;
        if (!ContextBudgetPolicyOptions.IsValidRatio(triggerRatio)
            || !ContextBudgetPolicyOptions.IsValidRatio(targetRatio)
            || !(targetRatio < triggerRatio)
            || triggerRatio >= 1)
        {
            return new ContextBudgetPolicy(new ContextBudgetPolicyOptions(TriggerTokens: tokens));
        }

        try
        {
            return new ContextBudgetPolicy(new ContextBudgetPolicyOptions(
                NormalTriggerRatio: triggerRatio,
                NormalTargetRatio: targetRatio,
                TriggerTokens: tokens));
        }
        catch (ArgumentOutOfRangeException)
        {
            return new ContextBudgetPolicy(new ContextBudgetPolicyOptions(TriggerTokens: tokens));
        }
    }

    public async Task<AgentRunStepResult> RunOneStepAsync(
        RunId runId,
        CancellationToken cancellationToken)
    {
        // Both a child's follow-up inbox and a root's child-to-lead inbox deliver here, at
        // the step boundary before context assembly. The store decides which applies; a
        // root inbox never auto-starts a run and only a live root consumes its mail.
        if (_subagentInbox is not null)
            await _subagentInbox.DeliverMessagesAsync(runId, _time.UtcNow, cancellationToken).ConfigureAwait(false);
        if (_steerInbox is not null)
        {
            // One instant for the durable delivery and its live row, so both name the same time.
            var deliveredAt = _time.UtcNow;
            var steers = await _steerInbox.DeliverAsync(runId, deliveredAt, cancellationToken).ConfigureAwait(false);
            foreach (var steer in steers)
                AgentActivityProjector.PublishSafe(_activitySink, runId,
                    AgentActivityProjector.ProjectSteer(steer.SteerId, steer.DeliveredText, deliveredAt));
        }
        var run = await RequireRunAsync(runId, cancellationToken).ConfigureAwait(false);
        if (run.State != HarnessRunState.Running)
        {
            return AgentRunStepResult.Blocked(run, "run_not_runnable");
        }

        var context = await _contextAssembler
            .AssembleAsync(runId, cancellationToken)
            .ConfigureAwait(false);
        var modelStepId = _ids.NewModelStepId();
        AgentRunCompaction.ContextPreflightResult preflight;
        try
        {
            preflight = await _compaction.PreflightContextAsync(
                    run,
                    context,
                    cancellationToken,
                    (currentRun, currentContext, token) => _invocation.PrepareForBudgetAsync(
                        currentRun, currentContext, modelStepId, token))
                .ConfigureAwait(false);
        }
        catch (ModelStepPreparationException error)
        {
            var failed = await _lifecycle.FailAsync(run.RunId, error.Code, cancellationToken)
                .ConfigureAwait(false);
            return AgentRunStepResult.Blocked(failed, error.Code);
        }
        catch (ModelContextLimitResolutionException error)
        {
            var failed = await _lifecycle.FailAsync(
                    run.RunId,
                    error.StepErrorCode,
                    cancellationToken)
                .ConfigureAwait(false);
            return AgentRunStepResult.Blocked(failed, error.StepErrorCode);
        }
        run = preflight.Run ?? run;
        if (preflight.ErrorCode is not null)
        {
            // Compaction could not make the context fit. The run ends with the named code;
            // a new message starts a fresh run that carries the session's handoff (ADR 0023).
            if (preflight.ErrorCode == "context_limit_reached" && run.State == HarnessRunState.Running)
            {
                var failed = await _lifecycle.FailAsync(run.RunId, "context_limit_reached", cancellationToken)
                    .ConfigureAwait(false);
                return AgentRunStepResult.Blocked(failed, "context_limit_reached");
            }

            return AgentRunStepResult.Blocked(
                run.State == HarnessRunState.Running && preflight.ErrorCode.StartsWith("checkpoint_", StringComparison.Ordinal)
                    ? await _lifecycle.FailAsync(run.RunId, preflight.ErrorCode, cancellationToken).ConfigureAwait(false)
                    : preflight.Run ?? run,
                preflight.ErrorCode);
        }

        context = preflight.Context ?? context;

        var reservation = _internalRun ? Subagents.SubagentBudgetPolicy.ReserveModelStep(run, _time.UtcNow)
            : AgentBudgetPolicy.ReserveModelStep(run, _time.UtcNow, allowAutomaticWindow: true);
        if (reservation.Granted && _familyBudget is not null
            && !await _familyBudget.ReserveModelAsync(run, modelStepId, cancellationToken).ConfigureAwait(false))
        {
            // A client cancel marks the family cancelled before it commits the run, so an
            // in-flight step can lose its reservation to that cancel. Wait for the cancel and
            // return its terminal state instead of turning it into a budget failure.
            await WaitForPendingCancelAsync(run.RunId, cancellationToken).ConfigureAwait(false);
            var current = await RequireRunAsync(run.RunId, cancellationToken).ConfigureAwait(false);
            if (current.State != HarnessRunState.Running)
                return AgentRunStepResult.Blocked(current, current.TerminalErrorCode ?? "run_not_runnable");
            reservation = Subagents.SubagentBudgetPolicy.Reject(run, "subagent_family_budget_exhausted", _time.UtcNow);
        }
        // A refused reservation has already failed the run; there is no parked state.
        var startEvent = new HarnessEventIntent(
            _ids.NewEventId(),
            reservation.Granted ? HarnessEventKind.ModelStepStarted : HarnessEventKind.RunFailed,
            modelStepId: modelStepId,
            safeCode: reservation.ErrorCode);
        var startEvents = new List<HarnessEventIntent> { startEvent };
        var startPayloads = new List<HarnessPayloadIntent>();
        if (reservation.Granted && preflight.PreparedRequest?.Preparation?.RuntimeContextSnapshot is { } runtimeSnapshot)
        {
            var payloadId = _ids.NewPayloadId();
            startPayloads.Add(new HarnessPayloadIntent(payloadId, HarnessPayloadKind.RuntimeContextSnapshot,
                HarnessPayloadAudience.ModelContext, HarnessPayloadEncoding.Utf8Text,
                RuntimeContextSnapshot.MaximumBytes, System.Text.Encoding.UTF8.GetBytes(runtimeSnapshot)));
            startEvents.Add(new HarnessEventIntent(_ids.NewEventId(), HarnessEventKind.RunNoteAdded,
                modelStepId: modelStepId, payloadId: payloadId, safeCode: "runtime_context_snapshot"));
        }
        var startedRun = run.Advance(reservation.NextRun.Status, reservation.NextRun.BudgetWindow,
            reservation.NextRun.ModelStepsInWindow, reservation.NextRun.ToolCallsInWindow,
            startEvents.Count, reservation.NextRun.UpdatedAt, reservation.NextRun.TerminalErrorCode);
        using (Diagnostics.HarnessPerformance.Measure(Diagnostics.HarnessPhase.AdmissionCommit))
        {
            try
            {
                run = await CommitAsync(
                    run,
                    startedRun,
                    startEvents,
                    startPayloads,
                    Array.Empty<ConversationOutboxIntent>(),
                    cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (AgentRunStateException conflict) when (conflict.Code == "run_version_conflict")
            {
                // Nothing was dispatched: the model step start lost an optimistic race
                // with a writer that advanced the run (/compact, /skill, recovery). Let the
                // next pass step the run that actually won instead of failing it for an
                // internal conflict; a terminal winner is published by the drive loop. A
                // reservation made above is not released (the family-budget interface has
                // no rollback); for an internal run that only over-counts the fail-closed
                // pool.
                var current = await RequireRunAsync(runId, cancellationToken).ConfigureAwait(false);
                return AgentRunStepResult.Blocked(current, "run_changed_during_generation");
            }
        }
        if (!reservation.Granted)
        {
            return AgentRunStepResult.Blocked(run, reservation.ErrorCode!);
        }

        AgentModelInvocation.ModelInvocationResult invocation;
        try
        {
            invocation = await _invocation.InvokeAsync(
                    run,
                    context,
                    modelStepId,
                    cancellationToken,
                    preflight.PreparedRequest)
                .ConfigureAwait(false);
        }
        catch (ContextOverflowStepException)
        {
            return await RecoverContextOverflowAsync(run, context, modelStepId, cancellationToken).ConfigureAwait(false);
        }
        catch (ModelRepairableStepException error)
        {
            try
            {
                if (AgentRecoveryNotes.CanAdvise(context, AgentRecoveryKind.ModelRepairable))
                {
                    return await _steps.HandleModelRepairableFailureStepAsync(
                            run,
                            modelStepId,
                            error.Code,
                            AgentRecoveryNotes.NoteCount(context, AgentRecoveryKind.ModelRepairable),
                            cancellationToken)
                        .ConfigureAwait(false);
                }

                // The notes are spent: keep the original terminal path and code so an
                // unrepairable model ends the run exactly like it did before recovery.
                await _invocation.FailStepAsync(run, modelStepId, error.Code)
                    .ConfigureAwait(false);
                throw;
            }
            catch (AgentRunStateException conflict) when (conflict.Code == "run_version_conflict")
            {
                // The recovery note (or the terminal transition after spent notes) lost the run
                // version race to a concurrent compaction, skill or recovery writer. The model
                // invocation already reset its streamed prose before raising this exception, so
                // close the started step and let the next pass decide again.
                return await RecoverFromVersionConflictAsync(run, modelStepId, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        catch (ProviderTransientPauseException error)
        {
            try
            {
                if (_internalRun)
                {
                    await _invocation.FailStepAsync(run, modelStepId, error.Code).ConfigureAwait(false);
                    return AgentRunStepResult.Blocked(
                        await RequireRunAsync(run.RunId, cancellationToken).ConfigureAwait(false), error.Code);
                }
                // The runner's bounded retries are spent and the provider is still
                // transiently unavailable. Do not ask the user to Continue: a run that
                // cannot obtain another model step ends with the provider's named code.
                var failed = await _lifecycle.FailAsync(run.RunId, error.Code, cancellationToken)
                    .ConfigureAwait(false);
                return AgentRunStepResult.Blocked(failed, error.Code);
            }
            catch (AgentRunStateException conflict) when (conflict.Code == "run_version_conflict")
            {
                // FailAsync already re-reads and retries once per concurrent advance; only
                // sustained contention exhausts its bound. Keep the run runnable and close the
                // started step so a later pass can record the provider's terminal code.
                return await RecoverFromVersionConflictAsync(run, modelStepId, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        var step = invocation.Step;

        // Pre-refresh decisions use the pinned step: R1 unusable finish, R2 tool calls (Proceed
        // dispatches them through the same switch) and R3 commentary-only.
        var preRefresh = CompletionPolicy.DecideBeforeRefresh(step, context);
        if (preRefresh is not null)
        {
            try
            {
                var decided = await ExecuteStepDecisionAsync(preRefresh, run, modelStepId, invocation, context, cancellationToken)
                    .ConfigureAwait(false);
                if (decided.ErrorCode == "run_changed_during_generation")
                {
                    // The step was not recorded: its streamed prose is still provisional, and
                    // the next pass may write a different reply for the same run.
                    invocation.RetractAssistantText();
                }

                return decided;
            }
            catch (AgentRunStateException conflict) when (conflict.Code == "run_version_conflict")
            {
                // A compaction, skill or recovery writer advanced the run while the model
                // generated. The pre-refresh commit lost the same race the post-refresh path
                // already recovers from: redrive the run instead of failing it.
                return await RecoverFromVersionConflictAsync(run, modelStepId, invocation, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        // Workspace journal state may change while the provider is generating a
        // final answer. Refresh only host-derived verification evidence; the
        // accepted model input and its context entries remain pinned to this step.
        var beforeFreshness = await RequireRunAsync(run.RunId, cancellationToken).ConfigureAwait(false);
        if (beforeFreshness.Version != run.Version || beforeFreshness.State != HarnessRunState.Running)
        {
            // The step was suppressed, so its streamed prose is still provisional:
            // retract it before returning, exactly like every other suppressed path
            // (harness.md "streamed text remains provisional until the Harness accepts
            // the step"). Otherwise the client appends the discarded text to the next
            // accepted step.
            if (beforeFreshness.State == HarnessRunState.Running)
                await SuppressedModelStep.CloseAsync(_store, _ids, _time, run.RunId, modelStepId, cancellationToken)
                    .ConfigureAwait(false);
            invocation.RetractAssistantText();
            return AgentRunStepResult.Blocked(beforeFreshness, "run_changed_during_generation");
        }
        var freshContext = await _contextAssembler.AssembleAsync(run.RunId, cancellationToken).ConfigureAwait(false);
        var afterFreshness = await RequireRunAsync(run.RunId, cancellationToken).ConfigureAwait(false);
        if (afterFreshness.Version != beforeFreshness.Version || afterFreshness.State != HarnessRunState.Running)
        {
            if (afterFreshness.State == HarnessRunState.Running)
                await SuppressedModelStep.CloseAsync(_store, _ids, _time, run.RunId, modelStepId, cancellationToken)
                    .ConfigureAwait(false);
            invocation.RetractAssistantText();
            return AgentRunStepResult.Blocked(afterFreshness, "run_changed_during_generation");
        }
        context = new ModelContextSnapshot(context.Entries, context.CanonicalUtf8,
            context.ObservedFilePaths, freshContext.VerificationEvidence,
            context.NewestRunLocalSequence ?? freshContext.NewestRunLocalSequence);

        try
        {
            var decision = CompletionPolicy.DecideAfterRefresh(step, context);
            return await ExecuteStepDecisionAsync(decision, run, modelStepId, invocation, context, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (AgentRunStateException conflict) when (conflict.Code == "run_version_conflict")
        {
            return await RecoverFromVersionConflictAsync(run, modelStepId, invocation, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Recovers a step whose commit lost the run version race (a concurrent compaction, skill
    /// or recovery advanced the run while the model generated). Nothing was recorded, so the
    /// started step is closed as suppressed and its streamed prose is retracted; the run stays
    /// runnable and the next pass decides again.
    /// </summary>
    private async Task<AgentRunStepResult> RecoverFromVersionConflictAsync(
        AgentRun run,
        ModelStepId modelStepId,
        AgentModelInvocation.ModelInvocationResult invocation,
        CancellationToken cancellationToken)
    {
        var result = await RecoverFromVersionConflictAsync(run, modelStepId, cancellationToken).ConfigureAwait(false);
        invocation.RetractAssistantText();
        return result;
    }

    /// <summary>
    /// Same recovery for a failure branch whose streamed prose was already reset by the model
    /// invocation (a repairable rejection, a context rejection or an exhausted provider):
    /// close the started step and leave the run runnable so the next pass decides again.
    /// </summary>
    private async Task<AgentRunStepResult> RecoverFromVersionConflictAsync(
        AgentRun run,
        ModelStepId modelStepId,
        CancellationToken cancellationToken)
    {
        var current = await RequireRunAsync(run.RunId, cancellationToken).ConfigureAwait(false);
        if (current.State == HarnessRunState.Running)
            await SuppressedModelStep.CloseAsync(_store, _ids, _time, run.RunId, modelStepId, cancellationToken)
                .ConfigureAwait(false);
        return AgentRunStepResult.Blocked(current, "run_changed_during_generation");
    }

    public Task<AgentRun> AcknowledgeHistoryAsync(
        RunId runId,
        HistoryWaitKind historyWaitKind,
        CancellationToken cancellationToken) =>
        _lifecycle.AcknowledgeHistoryAsync(runId, historyWaitKind, cancellationToken);

    public Task<AgentRun> FailAsync(
        RunId runId,
        string errorCode,
        CancellationToken cancellationToken,
        RunFailureFingerprint? fingerprint = null) =>
        _lifecycle.FailAsync(runId, errorCode, cancellationToken, fingerprint);

    public Task<ContextCompactionResult> CompactAsync(
        RunId runId,
        ContextCompactionStrategy strategy,
        ContextCompactionReason reason,
        CancellationToken cancellationToken) =>
        _compaction.CompactAsync(runId, strategy, reason, cancellationToken);

    /// <summary>
    /// Moves a Running run to WaitingApproval without consuming any budget counter.
    /// </summary>
    public Task<AgentRun> EnterApprovalWaitAsync(
        RunId runId,
        ApprovalId approvalId,
        CancellationToken cancellationToken) =>
        _lifecycle.EnterApprovalWaitAsync(runId, approvalId, cancellationToken);

    /// <summary>
    /// Returns a WaitingApproval run to Running after an approve/deny/typed-expiry
    /// decision. Budget counters remain untouched: waits never consume budget.
    /// </summary>
    public Task<AgentRun> ResumeAfterApprovalAsync(
        RunId runId,
        CancellationToken cancellationToken) =>
        _lifecycle.ResumeAfterApprovalAsync(runId, cancellationToken);

    /// <summary>
    /// Makes every tool of this coordinator wait for <paramref name="barrier"/> before it is
    /// prepared, so the model step can run while the Host finishes drive-start work (the
    /// workspace baseline) that only tools depend on.
    /// </summary>
    public void SetToolDispatchBarrier(Func<CancellationToken, Task>? barrier) => _tools.SetDispatchBarrier(barrier);

    public void RestoreRetainedApproval(RunId runId, RetainedApprovalStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        if (step.Proposals.Count == 0
            || step.Proposals.Any(proposal => proposal.RunId != runId))
        {
            throw new InvalidOperationException("retained_approval_run_mismatch");
        }

        // The durable record may be a subset of the stash once a denied ask has its
        // receipt; that narrower set is the authority. Any other difference is a mismatch.
        if (_retainedStash.TryPeek(runId, out var existing)
            && !SameRetainedApproval(existing!, step)
            && !IsSettledSubset(existing!, step))
        {
            throw new InvalidOperationException("retained_approval_stash_mismatch");
        }

        _retainedStash.Stash(runId, step);
    }

    public async Task<AgentRunStepResult?> TryResumeRetainedApprovalAsync(
        RunId runId,
        CancellationToken cancellationToken)
    {
        AgentRun? activeRun = null;
        try
        {
            activeRun = await RequireRunAsync(runId, cancellationToken).ConfigureAwait(false);
            if (activeRun.State != HarnessRunState.Running)
            {
                _retainedStash.Drop(runId);
                return null;
            }

            if (!_retainedStash.TryPeek(runId, out var retained) || retained is null)
            {
                return null;
            }

            var resolution = await GetApprovalResolutionAsync(
                    runId,
                    retained.ApprovalId,
                    cancellationToken)
                .ConfigureAwait(false);
            if (resolution == ApprovalResolutionState.Expired)
            {
                _retainedStash.Drop(runId);
                try
                {
                    var failed = await _lifecycle
                        .FailAsync(runId, "approval_expired", CancellationToken.None)
                        .ConfigureAwait(false);
                    return AgentRunStepResult.Blocked(failed, "approval_expired");
                }
                catch
                {
                    return AgentRunStepResult.Blocked(
                        activeRun,
                        "approval_expired");
                }
            }

            if (resolution != ApprovalResolutionState.Resolved)
            {
                _retainedStash.Drop(runId);
                return null;
            }

            if (!_retainedStash.TryTake(runId, retained.ApprovalId, out var claimed) || claimed is null)
            {
                return null;
            }

            // A denied ask was settled by the approval route with its own receipt; only the
            // calls still without one resume. With none left the next model step reads it.
            var settled = await ReadSettledToolCallsAsync(runId, claimed.ModelStepId, cancellationToken)
                .ConfigureAwait(false);
            var remaining = claimed.Proposals.Where(proposal => !settled.Contains(proposal.ToolCallId)).ToArray();
            if (remaining.Length == 0)
            {
                return null;
            }

            if (remaining.Length != claimed.Proposals.Count)
            {
                claimed = claimed with { Proposals = remaining };
            }

            var result = await _tools.ResumeRetainedAsync(activeRun, claimed, cancellationToken)
                .ConfigureAwait(false);
            return new AgentRunStepResult(result.Run, result.Receipts, result.ErrorCode);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            _retainedStash.Drop(runId);
            if (activeRun is { State: HarnessRunState.Running })
            {
                try
                {
                    // A client cancel stopping the resumed call is not a resume failure:
                    // let it commit first, and the run keeps the cancel's terminal state.
                    await WaitForPendingCancelAsync(runId, CancellationToken.None).ConfigureAwait(false);
                    var failed = await _lifecycle
                        .FailAsync(runId, "retained_approval_resume_failed", CancellationToken.None)
                        .ConfigureAwait(false);
                    return AgentRunStepResult.Blocked(
                        failed,
                        failed.TerminalErrorCode ?? "retained_approval_resume_failed");
                }
                catch
                {
                    return AgentRunStepResult.Blocked(
                        activeRun,
                        "retained_approval_resume_failed");
                }
            }

            return null;
        }
    }

    /// <summary>
    /// Resumes a step parked by an <c>ask_user</c> wait once the answer route has
    /// committed the resolution. The retained proposals come from the durable
    /// rehydrator, so this works on a host that restarted while the run waited.
    /// </summary>
    public async Task<AgentRunStepResult?> TryResumeRetainedInputAsync(
        RunId runId,
        RetainedInputStep retained,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(retained);
        AgentRun? activeRun = null;
        try
        {
            activeRun = await RequireRunAsync(runId, cancellationToken).ConfigureAwait(false);
            if (activeRun.State != HarnessRunState.Running)
            {
                return null;
            }

            var result = await _tools.ResumeRetainedInputAsync(activeRun, retained, cancellationToken)
                .ConfigureAwait(false);
            return new AgentRunStepResult(result.Run, result.Receipts, result.ErrorCode);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            if (activeRun is { State: HarnessRunState.Running })
            {
                try
                {
                    await WaitForPendingCancelAsync(runId, CancellationToken.None).ConfigureAwait(false);
                    var failed = await _lifecycle
                        .FailAsync(runId, "retained_input_resume_failed", CancellationToken.None)
                        .ConfigureAwait(false);
                    return AgentRunStepResult.Blocked(failed, failed.TerminalErrorCode ?? "retained_input_resume_failed");
                }
                catch
                {
                    return AgentRunStepResult.Blocked(activeRun, "retained_input_resume_failed");
                }
            }

            return null;
        }
    }

    public async Task<AgentRunStepResult?> TryRefreshRetainedApprovalAsync(
        RunId runId,
        CancellationToken cancellationToken)
    {
        AgentRun? activeRun = null;
        try
        {
            activeRun = await RequireRunAsync(runId, cancellationToken).ConfigureAwait(false);
            if (activeRun.State != HarnessRunState.WaitingApproval)
            {
                return null;
            }

            if (_approvalResolutionRaceHook is { } raceHook)
            {
                await raceHook(runId, cancellationToken).ConfigureAwait(false);
                activeRun = await RequireRunAsync(runId, cancellationToken).ConfigureAwait(false);
                if (activeRun.State != HarnessRunState.WaitingApproval)
                {
                    return null;
                }
            }

            if (!_retainedStash.TryPeek(runId, out var retained) || retained is null)
            {
                return null;
            }

            var resolution = await GetApprovalResolutionAsync(
                    runId,
                    retained.ApprovalId,
                    cancellationToken)
                .ConfigureAwait(false);
            activeRun = await RequireRunAsync(runId, cancellationToken).ConfigureAwait(false);
            if (activeRun.State != HarnessRunState.WaitingApproval)
            {
                return null;
            }

            if (resolution != ApprovalResolutionState.Pending)
            {
                if (resolution == ApprovalResolutionState.Expired)
                {
                    _retainedStash.Drop(runId);
                    try
                    {
                        var failed = await _lifecycle
                            .FailAsync(runId, "approval_expired", CancellationToken.None)
                            .ConfigureAwait(false);
                        return AgentRunStepResult.Blocked(failed, "approval_expired");
                    }
                    catch
                    {
                        return AgentRunStepResult.Blocked(activeRun, "approval_expired");
                    }
                }

                return null;
            }

            if (!_retainedStash.TryTake(runId, retained.ApprovalId, out var claimed)
                || claimed is null)
            {
                return null;
            }

            var result = await _tools
                .RefreshRetainedApprovalAsync(activeRun, claimed, cancellationToken)
                .ConfigureAwait(false);
            return new AgentRunStepResult(result.Run, result.Receipts, result.ErrorCode);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            var current = await _store.GetRunAsync(runId, CancellationToken.None).ConfigureAwait(false);
            if (current?.State == HarnessRunState.Running)
            {
                return null;
            }

            _retainedStash.Drop(runId);
            if (activeRun is { State: HarnessRunState.WaitingApproval })
            {
                try
                {
                    var failed = await _lifecycle
                        .FailAsync(runId, "retained_approval_recovery_failed", CancellationToken.None)
                        .ConfigureAwait(false);
                    return AgentRunStepResult.Blocked(
                        failed,
                        "retained_approval_recovery_failed");
                }
                catch
                {
                    return AgentRunStepResult.Blocked(
                        activeRun,
                        "retained_approval_recovery_failed");
                }
            }

            return null;
        }
    }

    /// <summary>
    /// Forwards run-scoped cancellation to the gateway so in-flight terminal processes
    /// are killed through their Job Object. Safe to call when nothing is running.
    /// </summary>
    public Task CancelRunningToolsAsync(RunId runId, CancellationToken cancellationToken) =>
        _lifecycle.CancelRunningToolsAsync(runId, cancellationToken);

    private async Task<AgentRun> RequireRunAsync(
        RunId runId,
        CancellationToken cancellationToken) =>
        await _store.GetRunAsync(runId, cancellationToken).ConfigureAwait(false)
        ?? throw new KeyNotFoundException("run_not_found");

    private async Task<HashSet<ToolCallId>> ReadSettledToolCallsAsync(
        RunId runId,
        ModelStepId modelStepId,
        CancellationToken cancellationToken)
    {
        var settled = new HashSet<ToolCallId>();
        await foreach (var envelope in _store.ReadEventsAsync(runId, 0, cancellationToken).ConfigureAwait(false))
        {
            var item = envelope.Event;
            if (string.Equals(item.Kind, "tool.execution_completed", StringComparison.Ordinal)
                && item.ModelStepId == modelStepId
                && item.ToolCallId is { } toolCallId)
            {
                settled.Add(toolCallId);
            }
        }

        return settled;
    }

    private async Task<ApprovalResolutionState> GetApprovalResolutionAsync(
        RunId runId,
        ApprovalId approvalId,
        CancellationToken cancellationToken)
    {
        HarnessEvent? request = null;
        var resolved = false;
        await foreach (var envelope in _store
            .ReadEventsAsync(runId, 0, cancellationToken)
            .ConfigureAwait(false))
        {
            var item = envelope.Event;
            if (request is null)
            {
                if (string.Equals(item.Kind, "approval.requested", StringComparison.Ordinal)
                    && item.ApprovalId is { } found
                    && string.Equals(found.Value, approvalId.Value, StringComparison.Ordinal))
                {
                    request = item;
                }

                continue;
            }

            // Past the request only two events can change the verdict: another
            // approval request (everything after it belongs to that batch, so a
            // resolution can no longer apply to ours) or the resolution record
            // itself. Either one ends the scan instead of walking the remaining
            // history.
            if (string.Equals(item.Kind, "approval.requested", StringComparison.Ordinal))
            {
                if (item.ApprovalId is { } duplicate
                    && string.Equals(duplicate.Value, approvalId.Value, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("approval_request_duplicate");
                }

                break;
            }

            if (item.Sequence > request.Sequence
                && string.Equals(item.Kind, "run.state_changed", StringComparison.Ordinal)
                && string.Equals(item.SafeCode, "approval_resolved", StringComparison.Ordinal))
            {
                resolved = true;
                break;
            }
        }

        if (request is null)
        {
            return ApprovalResolutionState.Missing;
        }

        // A committed resolution wins over the wall-clock expiry: the user did
        // decide before (or around) the deadline, and the durable approval_resolved
        // event is the authority. Expiry only applies while no resolution exists —
        // otherwise approving late in the approval window could fail the run
        // after the decision was already recorded.
        if (resolved)
        {
            return ApprovalResolutionState.Resolved;
        }

        return ApprovalState.IsExpired(request.OccurredAt, _time.UtcNow)
            ? ApprovalResolutionState.Expired
            : ApprovalResolutionState.Pending;
    }

    private static bool IsSettledSubset(RetainedApprovalStep stashed, RetainedApprovalStep durable) =>
        stashed.ApprovalId == durable.ApprovalId
        && stashed.ModelStepId == durable.ModelStepId
        && durable.Proposals.Count < stashed.Proposals.Count
        && SameRetainedApproval(
            stashed with
            {
                Proposals = stashed.Proposals
                    .Where(proposal => durable.Proposals.Any(kept => kept.ToolCallId == proposal.ToolCallId))
                    .ToArray(),
            },
            durable);

    private static bool SameRetainedApproval(
        RetainedApprovalStep left,
        RetainedApprovalStep right)
    {
        if (left.ApprovalId != right.ApprovalId
            || left.ModelStepId != right.ModelStepId
            || left.Proposals.Count != right.Proposals.Count)
        {
            return false;
        }

        return left.Proposals
            .OrderBy(item => item.ModelOrder)
            .Zip(
                right.Proposals.OrderBy(item => item.ModelOrder),
                (first, second) =>
                    first.RunId == second.RunId
                    && first.ModelStepId == second.ModelStepId
                    && first.ToolCallId == second.ToolCallId
                    && first.ProviderCallId == second.ProviderCallId
                    && first.ModelOrder == second.ModelOrder
                    && first.ToolId == second.ToolId
                    && first.ToolVersion == second.ToolVersion
                    && SameArguments(first.Arguments, second.Arguments))
            .All(matches => matches);
    }

    private static bool SameArguments(JsonElement left, JsonElement right)
    {
        try
        {
            return JsonNode.DeepEquals(
                JsonNode.Parse(left.GetRawText()),
                JsonNode.Parse(right.GetRawText()));
        }
        catch
        {
            return false;
        }
    }

    private enum ApprovalResolutionState
    {
        Missing,
        Pending,
        Resolved,
        Expired,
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
