using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Approval;
using RuAgent.Harness.Core.Context;
using RuAgent.Harness.Core.Diagnostics;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Core.Policy;
using RuAgent.Harness.Core.Workspace;
using RuAgent.Harness.Persistence;
using RuAgent.Harness.Persistence.Policy;
using RuAgent.Harness.Persistence.Privacy;
using RuAgent.Harness.Persistence.Workspace;
using RuAgent.Protocol;
using RuAgent.Protocol.Harness;
using RuAgent.Runtime.Adapters.Models;
using RuBackend.Business.Sessions;
using RuBackend.Harness.Policy;
using RuBackend.Harness.Workspace;
using RuBackend.Providers;
using static RuBackend.Harness.AgentV1Shared;

namespace RuBackend.Harness;

public sealed class AgentRunCreationService
{
    public const string WorkspaceKindProject = "project";
    public const string WorkspaceKindScratch = "scratch";

    private readonly IHarnessEventStore _store;
    private readonly ISessionStore _sessions;
    private readonly AgentSessionPermissionStore _permissionStore;
    private readonly AgentRunWorkspaceAdmissionService _workspaceAdmission;
    private readonly IAgentRuntimeRootRegistry _runtimeRoots;
    private readonly IIdGenerator _ids;
    private readonly ITimeProvider _time;
    private readonly AgentV1SubagentGuard _subagentGuard;
    private readonly ILogger<AgentRunCreationService>? _logger;
    private readonly Hooks.RunLifecycleHooks? _lifecycleHooks;
    private readonly Workspace.ScratchWorkspaceStore? _scratchWorkspaces;
    private readonly ModelFallbackPlanner? _modelFallbacks;

    public AgentRunCreationService(IHarnessEventStore store, ISessionStore sessions,
        AgentSessionPermissionStore permissionStore, AgentRunWorkspaceAdmissionService workspaceAdmission,
        IAgentRuntimeRootRegistry runtimeRoots, IIdGenerator ids, ITimeProvider time,
        AgentV1SubagentGuard subagentGuard,
        ILogger<AgentRunCreationService>? logger = null,
        Hooks.RunLifecycleHooks? lifecycleHooks = null,
        Workspace.ScratchWorkspaceStore? scratchWorkspaces = null,
        ModelFallbackPlanner? modelFallbacks = null)
    {
        _lifecycleHooks = lifecycleHooks;
        _modelFallbacks = modelFallbacks;
        _scratchWorkspaces = scratchWorkspaces;
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _permissionStore = permissionStore ?? throw new ArgumentNullException(nameof(permissionStore));
        _workspaceAdmission = workspaceAdmission ?? throw new ArgumentNullException(nameof(workspaceAdmission));
        _runtimeRoots = runtimeRoots ?? throw new ArgumentNullException(nameof(runtimeRoots));
        _ids = ids ?? throw new ArgumentNullException(nameof(ids));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _subagentGuard = subagentGuard ?? throw new ArgumentNullException(nameof(subagentGuard));
        _logger = logger;
    }

    // Run creation
    public async Task<AgentServiceResult> CreateRunAsync(CreateAgentRunRequest request, CancellationToken cancellationToken)
    {
        using var timing = HarnessPerformance.Measure(HarnessPhase.RunAccept);
        if (request is null)
        {
            return BoundedError(400, "invalid_request", "Request body required.");
        }

        // A model fallback (ADR 0066) repeats a failed run's own request on the model the Host
        // picks from that run's pinned chain; the client names only the failed run.
        ModelFallbackPlan? fallbackPlan = null;
        if (request.FallbackOfRunId is { } fallbackOf)
        {
            if (request.ProviderSelection is not null)
                return BoundedError(400, "invalid_request", "fallback_of_run_id cannot name a provider_selection.");
            if (_modelFallbacks is null)
                return BoundedError(409, Providers.ModelFallbackPolicy.UnavailableCode, "Model fallback is unavailable.");
            var (plan, fallbackRefusal) = await _modelFallbacks
                .PlanAsync(request.SessionId?.Trim() ?? string.Empty, fallbackOf.Trim(), cancellationToken)
                .ConfigureAwait(false);
            if (fallbackRefusal is not null) return BoundedError(fallbackRefusal.StatusCode, fallbackRefusal.Code, fallbackRefusal.Message);
            fallbackPlan = plan!;
            request = request with
            {
                Prompt = fallbackPlan.Prompt,
                ImageAttachments = fallbackPlan.Images.Count == 0 ? null : fallbackPlan.Images.ToArray(),
                ProviderSelection = new CreateRunProviderSelection(fallbackPlan.Target.Backend, fallbackPlan.Target.Model),
                // Derived from the failed run, so two clients asking at once replay one run.
                IdempotencyKey = "model-fallback:" + fallbackPlan.Fallback.FallbackOf.Value,
            };
        }

        RunProviderIntent? providerIntent = null;
        if (request.ProviderSelection is { } requestedProvider)
        {
            try { providerIntent = new RunProviderIntent(requestedProvider.Backend, requestedProvider.Model); }
            catch (ArgumentException) { return BoundedError(400, "invalid_provider_intent", "Provider and model must be bounded nonempty values."); }
        }
        var hasImages = request.ImageAttachments is { Count: > 0 };
        if (UserImageDataUrls.Validate(request.ImageAttachments) is { } imageError)
        {
            return imageError;
        }

        var sessionIdRaw = request.SessionId?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(sessionIdRaw) || sessionIdRaw.Length > 64)
        {
            return BoundedError(400, "invalid_session_id", "session_id invalid.");
        }

        if (!IsSessionId(sessionIdRaw))
        {
            return BoundedError(400, "invalid_session_id", "session_id invalid.");
        }

        if (await _subagentGuard.IsInternalSessionAsync(sessionIdRaw, cancellationToken).ConfigureAwait(false))
        {
            return BoundedError(409, "subagent_session_internal", "Internal sessions cannot create root runs.");
        }

        var workspacePath = request.WorkspacePath?.Trim() ?? string.Empty;
        var allocateScratchWorkspace = workspacePath.Length == 0;
        if (!allocateScratchWorkspace && workspacePath.Length > 4096)
        {
            return BoundedError(400, "invalid_workspace", "workspace_path invalid.");
        }

        // A client echoes the Host-owned scratch path it was given, either from the
        // previous run or from the pre-run scratch endpoint. Resolve that path
        // through this session's own allocation: a marker the agent's tools damaged
        // is repaired there instead of the folder looking like a user project, and a
        // folder allocated before ownership records existed gains its record there.
        if (!allocateScratchWorkspace
            && _scratchWorkspaces is not null
            && _scratchWorkspaces.IsOwnedScratchPathFor(workspacePath, sessionIdRaw))
        {
            allocateScratchWorkspace = true;
        }

        var prompt = request.Prompt ?? string.Empty;
        if (string.IsNullOrWhiteSpace(prompt))
        {
            if (hasImages)
            {
                prompt = string.Empty;
            }
            else
            {
                return BoundedError(400, "invalid_prompt", "prompt invalid.");
            }
        }
        else if (prompt.Length > AgentRunLimits.MaxPromptChars
            || Encoding.UTF8.GetByteCount(prompt) > AgentRunLimits.MaxPromptBytes)
        {
            // The prompt is stored as a UTF-8 UserPrompt payload, so the character bound alone
            // let a non-ASCII prompt overflow the payload and surface as a storage error. Refuse
            // it here, before workspace admission can leave state behind.
            return BoundedError(400, "invalid_prompt",
                $"prompt exceeds {AgentRunLimits.MaxPromptBytes:N0} UTF-8 bytes or {AgentRunLimits.MaxPromptChars:N0} characters.");
        }

        // Session-backed preset ladder: plan / standard / full_access. Empty
        // means standard; the request string validates only and never elevates
        // a run — the stored session selection (see below) decides the preset.
        AgentPermissionPreset preset = AgentPermissionPreset.Standard;
        string requestedPresetWire = string.Empty;
        if (!string.IsNullOrWhiteSpace(request.Preset)
            && !AgentPolicyProfileCatalog.TryNormalizePresetInput(request.Preset, out requestedPresetWire))
        {
            return BoundedError(400, "invalid_preset", "preset must be plan, standard, or full_access.");
        }

        var idempotencyKey = request.IdempotencyKey?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > 256)
        {
            return BoundedError(400, "invalid_idempotency_key", "idempotency_key invalid.");
        }

        long? clientVersion = request.PresetSelectionVersion;
        if (clientVersion is not null && clientVersion <= 0)
        {
            return BoundedError(400, "invalid_preset_version", "preset_selection_version must be positive.");
        }

        var sessionDoc = await _sessions.GetAsync(sessionIdRaw, cancellationToken).ConfigureAwait(false);
        if (sessionDoc is null)
        {
            return BoundedError(404, "session_not_found", "Session not found.");
        }

        if (allocateScratchWorkspace)
        {
            // Allocate only after the conversation is known to exist. Scratch provenance
            // comes from the Host-created marker, not from the eventual display path.
            if (_scratchWorkspaces is null)
            {
                return BoundedError(400, "invalid_workspace", "workspace_path invalid.");
            }

            try
            {
                workspacePath = _scratchWorkspaces.Ensure(sessionIdRaw);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
            {
                _logger?.LogWarning(error, "scratch workspace could not be created");
                return BoundedError(503, Workspace.ScratchWorkspaceFailure.Code, Workspace.ScratchWorkspaceFailure.CopyFor(error));
            }
        }

        var workspaceResolution = await _workspaceAdmission.ResolveAndRegisterAsync(workspacePath, cancellationToken)
            .ConfigureAwait(false);
        if (workspaceResolution.Error is not null)
        {
            return workspaceResolution.Error;
        }

        var workspaceRegistration = workspaceResolution.Admission!;

        var now = _time.UtcNow;
        long effectiveVersion;
        var existingSelection = await _permissionStore.GetAsync(new SessionId(sessionIdRaw), cancellationToken).ConfigureAwait(false);
        // Single preset: keep the permission row as compatibility metadata.
        // Any mismatch resolves to the stored version; no preset upgrade path.
        if (existingSelection is null)
        {
            if (clientVersion is null || clientVersion == 1)
            {
                effectiveVersion = 1;
            }
            else
            {
                return BoundedError(409, "preset_mismatch", "preset_selection_version mismatch.");
            }
        }
        else
        {
            if (clientVersion is null)
            {
                effectiveVersion = existingSelection.Version;
            }
            else
            {
                if (existingSelection.Version != clientVersion.Value)
                {
                    return BoundedError(409, "preset_mismatch", "preset/version mismatch.");
                }

                effectiveVersion = existingSelection.Version;
            }
        }

        // The stored session selection is authoritative: a run keeps the
        // stored preset. The request preset string alone never elevates
        // or restricts a run.
        if (existingSelection is not null)
        {
            preset = existingSelection.Preset;
        }

        // A caller that pins a selection version also expects the run to carry
        // that preset. If the stored selection changed underneath it, creating a
        // run under a different preset would leave the caller with a live run it
        // cannot bind (and likely cannot cancel). Fail before anything is created;
        // legacy callers that do not pin a version keep the stored-selection rule.
        if (clientVersion is not null
            && requestedPresetWire.Length != 0
            && !string.Equals(requestedPresetWire, AgentPermissionPresetMapper.ToWireValue(preset), StringComparison.Ordinal))
        {
            return BoundedError(409, "preset_mismatch",
                "The session preset changed. Refresh the session preset and try again.");
        }

        var workspaceAdmission = await _workspaceAdmission
            .AdmitRunAsync(workspaceRegistration, preset, cancellationToken)
            .ConfigureAwait(false);
        if (workspaceAdmission.Error is not null)
        {
            return workspaceAdmission.Error;
        }

        var admittedWorkspace = workspaceAdmission.Admission!;
        if (fallbackPlan is not null && admittedWorkspace.Identity.WorkspaceId != fallbackPlan.WorkspaceId)
        {
            return BoundedError(409, Providers.ModelFallbackPolicy.WorkspaceMismatchCode,
                "A model fallback runs in the failed run's workspace.");
        }

        now = admittedWorkspace.CreatedAt;
        var runId = admittedWorkspace.RunId;
        var workspaceIdentity = admittedWorkspace.Identity;
        var canonicalWorkspacePath = admittedWorkspace.CanonicalRoot;
        var workspaceKind = _scratchWorkspaces?.OwnsCanonicalWorkspace(canonicalWorkspacePath, sessionIdRaw) == true
            ? WorkspaceKindScratch
            : WorkspaceKindProject;
        var pendingTrustRequest = admittedWorkspace.PendingTrustRequest;
        var isTrusted = admittedWorkspace.IsTrusted;
        var policySnapshot = admittedWorkspace.PolicySnapshot;

        var skillInvocation = await SkillInvocation.ResolveAsync(canonicalWorkspacePath, prompt,
            static () => PythonAvailability.IsAvailable, cancellationToken).ConfigureAwait(false);
        if (skillInvocation.Code is not null)
            return BoundedError(400, skillInvocation.Code, skillInvocation.Message ?? "Skill invocation failed.");

        // Sessions the user named with @session:<id> (ADR 0071). A fallback run repeats the
        // snapshots its failed run took, so it answers the same request over the same background.
        IReadOnlyList<string> sessionReferences;
        if (fallbackPlan is not null)
        {
            sessionReferences = fallbackPlan.SessionReferences ?? [];
        }
        else
        {
            var references = await SessionReferences.ResolveAsync(prompt, sessionIdRaw, _sessions,
                _subagentGuard.IsInternalSessionAsync, now, cancellationToken).ConfigureAwait(false);
            if (references.Code is not null)
                return BoundedError(references.Code == "session_reference_not_found" ? 404 : 400, references.Code,
                    references.Message ?? "Session reference failed.");
            sessionReferences = references.Snapshots;
        }

        // Before anything of the run is written, so a refused prompt leaves no run behind.
        if (_lifecycleHooks is not null
            && await _lifecycleHooks.SubmitPromptAsync(prompt, sessionIdRaw, canonicalWorkspacePath, isTrusted, policySnapshot.Preset, cancellationToken)
                .ConfigureAwait(false) is { } refusal)
        {
            return BoundedError(422, "prompt_blocked_by_hook", refusal);
        }

        var initialState = isTrusted
            ? new HarnessRunStatus(HarnessRunState.WaitingHistory, HistoryWaitKind.UserBeforeFirstStep)
            : new HarnessRunStatus(HarnessRunState.WaitingWorkspaceTrust);

        var sessionHarnessId = new SessionId(sessionIdRaw);
        var snapshotSha = policySnapshot.Sha256;

        var promptBytes = Encoding.UTF8.GetBytes(prompt);
        var promptPayloadId = _ids.NewPayloadId();
        var promptPayload = new HarnessPayloadIntent(
            promptPayloadId,
            HarnessPayloadKind.UserPrompt,
            HarnessPayloadAudience.AuthenticatedClient | HarnessPayloadAudience.ModelContext,
            HarnessPayloadEncoding.Utf8Text,
            Math.Max(promptBytes.Length, 1),
            promptBytes);

        var promptEventId = _ids.NewEventId();
        var events = new List<HarnessEventIntent>
        {
            new(promptEventId, HarnessEventKind.RunStateChanged, payloadId: promptPayloadId, safeCode: isTrusted ? "waiting_history" : "waiting_workspace_trust"),
        };
        HarnessPayloadIntent? skillPayload = null;
        if (skillInvocation.EncodedSnapshot is { } skillSnapshot)
        {
            var bytes = Encoding.UTF8.GetBytes(skillSnapshot);
            skillPayload = new HarnessPayloadIntent(_ids.NewPayloadId(), HarnessPayloadKind.SkillInvocation,
                HarnessPayloadAudience.ModelContext, HarnessPayloadEncoding.Utf8Text, bytes.Length, bytes);
            events.Add(new HarnessEventIntent(_ids.NewEventId(), HarnessEventKind.RunNoteAdded,
                payloadId: skillPayload.PayloadId, safeCode: "skill_invoked"));
        }
        var referencePayloads = new List<HarnessPayloadIntent>(sessionReferences.Count);
        foreach (var reference in sessionReferences)
        {
            var bytes = Encoding.UTF8.GetBytes(reference);
            var payload = new HarnessPayloadIntent(_ids.NewPayloadId(), HarnessPayloadKind.SessionReference,
                HarnessPayloadAudience.ModelContext, HarnessPayloadEncoding.Utf8Text, SessionReferences.MaximumBytes, bytes);
            referencePayloads.Add(payload);
            events.Add(new HarnessEventIntent(_ids.NewEventId(), HarnessEventKind.RunNoteAdded,
                payloadId: payload.PayloadId, safeCode: SessionReferences.NoteSafeCode));
        }
        // Tells the fallback model why it answers a request another model started (ADR 0066).
        HarnessPayloadIntent? fallbackNotePayload = null;
        if (fallbackPlan is not null)
        {
            var noteBytes = Encoding.UTF8.GetBytes(ModelFallbackNote(fallbackPlan));
            fallbackNotePayload = new HarnessPayloadIntent(_ids.NewPayloadId(), HarnessPayloadKind.ModelContextNote,
                HarnessPayloadAudience.ModelContext, HarnessPayloadEncoding.Utf8Text, noteBytes.Length, noteBytes);
            events.Add(new HarnessEventIntent(_ids.NewEventId(), HarnessEventKind.RunNoteAdded,
                payloadId: fallbackNotePayload.PayloadId, safeCode: "model_fallback"));
        }

        var run = new AgentRun(
            runId,
            sessionHarnessId,
            workspaceIdentity.WorkspaceId,
            initialState,
            version: 0,
            lastSequence: events.Count,
            budgetWindow: 1,
            modelStepsInWindow: 0,
            toolCallsInWindow: 0,
            preset,
            policySnapshotVersion: policySnapshot.Version,
            policySnapshotSha256: snapshotSha,
            createdAt: now,
            updatedAt: now);

        var payloads = new List<HarnessPayloadIntent> { promptPayload };
        if (skillPayload is not null) payloads.Add(skillPayload);
        payloads.AddRange(referencePayloads);
        if (fallbackNotePayload is not null) payloads.Add(fallbackNotePayload);

        if (hasImages)
        {
            foreach (var url in request.ImageAttachments!)
            {
                var imageBytes = Encoding.UTF8.GetBytes(url);
                var imagePayloadId = _ids.NewPayloadId();
                payloads.Add(new HarnessPayloadIntent(
                    imagePayloadId,
                    HarnessPayloadKind.UserImage,
                    HarnessPayloadAudience.AuthenticatedClient | HarnessPayloadAudience.ModelContext,
                    HarnessPayloadEncoding.Utf8Text,
                    imageBytes.Length,
                    imageBytes));
            }
        }

        IReadOnlyList<ConversationOutboxIntent> outbox = Array.Empty<ConversationOutboxIntent>();

        if (isTrusted)
        {
            var outboxIntent = new ConversationOutboxIntent(
                _ids.NewEventId(),
                run.SessionId,
                promptPayloadId,
                ConversationOutboxRole.User,
                HistoryWaitKind.UserBeforeFirstStep);
            outbox = new[] { outboxIntent };
        }
        else
        {
            outbox = Array.Empty<ConversationOutboxIntent>();
        }

        var idempotencySha = ComputeSha256(idempotencyKey);
        var imagesPart = hasImages
            ? "|" + string.Join(";", request.ImageAttachments!.Select(ComputeSha256))
            : string.Empty;
        var providerPart = providerIntent is null ? string.Empty
            : "|provider-intent-v1:" + ComputeSha256(JsonSerializer.Serialize(new[] { providerIntent.Backend, providerIntent.Model }));
        var normalizedRequestSha = ComputeSha256($"{sessionIdRaw}|{workspaceIdentity.WorkspaceId.Value}|{prompt}|{preset}|{effectiveVersion}{imagesPart}{providerPart}");
        var creationIdentity = new RunCreationIdentity(idempotencySha, normalizedRequestSha, effectiveVersion);
        var newRun = new NewAgentRun(run, events, payloads, outbox, creationIdentity, providerIntent,
            fallbackPlan?.Fallback);

        CreateRunResult storeResult;
        try
        {
            storeResult = await _store.TryCreateRunAsync(newRun, cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessStoreException ex)
        {
            _logger?.LogWarning(ex, "create run failed");
            return BoundedError(400, ex.Code ?? "harness_error", "Unable to create run.");
        }

        if (storeResult.Outcome == CreateRunOutcome.Created)
        {
            _runtimeRoots.Register(storeResult.Run.RunId, canonicalWorkspacePath, policySnapshot);
            var resp = isTrusted
                ? MapCreateRun(storeResult.Run, canonicalWorkspacePath, workspaceKind)
                : MapCreateRun(storeResult.Run, canonicalWorkspacePath, workspaceKind,
                    pendingTrustRequest?.RequestId.Value, workspaceIdentity.DisplayIdentityHash);
            return new AgentServiceResult(201, WithModelFallback(resp, fallbackPlan));
        }

        if (storeResult.Outcome == CreateRunOutcome.AlreadyExists)
        {
            if (string.Equals(storeResult.Run.PolicySnapshotSha256, policySnapshot.Sha256, StringComparison.Ordinal)
                && storeResult.Run.PolicySnapshotVersion == policySnapshot.Version)
            {
                _runtimeRoots.Register(storeResult.Run.RunId, canonicalWorkspacePath, policySnapshot);
            }
            var resp = isTrusted
                ? MapCreateRun(storeResult.Run, canonicalWorkspacePath, workspaceKind)
                : MapCreateRun(storeResult.Run, canonicalWorkspacePath, workspaceKind,
                    pendingTrustRequest?.RequestId.Value, workspaceIdentity.DisplayIdentityHash);
            return new AgentServiceResult(200, WithModelFallback(resp, fallbackPlan));
        }

        var code = storeResult.ErrorCode ?? "conflict";
        return code switch
        {
            "idempotency_conflict" => BoundedError(409, "idempotency_conflict", "Idempotency key conflict."),
            "session_busy" => BusyConflict("workspace_busy", "Session busy.", storeResult.Run),
            "preset_mismatch" => BoundedError(409, "preset_mismatch", "Preset mismatch."),
            "preset_selection_required" => BoundedError(409, "preset_mismatch", "Preset selection required."),
            "preset_version_conflict" => BoundedError(409, "preset_mismatch", "Preset version conflict."),
            "session_deleted" => BoundedError(409, "session_deleted", "Session was deleted."),
            "workspace_not_found" => BoundedError(404, "workspace_not_found", "Workspace not found."),
            _ => BoundedError(409, code, "Create conflict."),
        };
    }

    /// <summary>Names the model the Host chose, so the client can follow the fallback run.</summary>
    private static CreateAgentRunResponse WithModelFallback(CreateAgentRunResponse response, ModelFallbackPlan? plan) =>
        plan is null ? response : response with
        {
            ProviderBackend = plan.Target.Backend,
            ProviderModel = plan.Target.Model,
            ModelFallback = new AgentRunModelFallback(plan.Fallback.FallbackOf.Value, plan.Fallback.Hop,
                plan.Fallback.SourceCode, plan.ReasoningEffort),
        };

    /// <summary>The Host's fixed note to a fallback model; it names codes and models, never user text.</summary>
    internal static string ModelFallbackNote(ModelFallbackPlan plan) =>
        $"[model_fallback hop={plan.Fallback.Hop} of={Providers.ModelFallbackPolicy.MaximumFallbacks}] "
        + $"The previous run of this request ended with {plan.Fallback.SourceCode}. The user configured "
        + $"{plan.Target.Backend} / {plan.Target.Model} as its fallback model, so you answer the same request now. "
        + "The session run handoff shows what that run did; its proposed actions are unverified, so check "
        + "the current files before repeating any change.";

    private static CreateAgentRunResponse MapCreateRun(
        AgentRun run,
        string workspacePath,
        string workspaceKind,
        string? trustRequestId = null,
        string? displayIdentityHash = null) => new(
        RunId: run.RunId.Value,
        SessionId: run.SessionId.Value,
        WorkspaceId: run.WorkspaceId.Value,
        Status: MapRunState(run.Status),
        Preset: AgentPermissionPresetMapper.ToWireValue(run.Preset),
        CreatedAt: run.CreatedAt.ToUniversalTime().ToString("O"),
        UpdatedAt: run.UpdatedAt.ToUniversalTime().ToString("O"),
        HistoryWaitKind: MapHistoryWaitKind(run.HistoryWaitKind),
        PolicySnapshotVersion: run.PolicySnapshotVersion,
        PolicySnapshotSha256: run.PolicySnapshotSha256,
        Version: run.Version,
        LastSequence: run.LastSequence,
        TerminalAt: run.TerminalAt?.ToUniversalTime().ToString("O"),
        TerminalErrorCode: run.TerminalErrorCode,
        TrustRequestId: trustRequestId,
        DisplayIdentityHash: displayIdentityHash,
        FailureKind: run.TerminalFailure?.Kind,
        FailureSite: run.TerminalFailure?.Site,
        WorkspacePath: workspacePath,
        WorkspaceKind: workspaceKind);

}
