using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Persistence;
using RuBackend.Business.Sessions;
using RuBackend.Providers;

namespace RuBackend.Harness.Insights;

/// <summary>
/// Post-turn worker for AI session titles and turn process summaries (ADR 0076).
/// Jobs are deduplicated in SQLite before entering the bounded-work queue, claimed
/// once, and never retried on another model or re-sent after a crash. Failures end
/// with a named code and leave deterministic titles/headers untouched.
/// </summary>
public sealed class AiSessionInsightService(
    AgentAiSummaryStore store,
    ISessionStore sessions,
    AgentActivitiesService activities,
    ISessionInsightGenerator? generator,
    SqliteAgentRunProviderSelectionStore selections,
    AgentV1SubagentGuard subagentGuard,
    IHarnessEventStore eventStore,
    IIdGenerator ids,
    ILogger<AiSessionInsightService>? logger = null) : Microsoft.Extensions.Hosting.BackgroundService
{
    private readonly Channel<InsightJobKey> _queue = Channel.CreateUnbounded<InsightJobKey>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });

    internal TimeSpan PendingMaxAge { get; set; } = TimeSpan.FromMinutes(5);

    private readonly ILogger<AiSessionInsightService>? _logger = logger;

    public bool Enabled => generator is not null;

    /// <summary>
    /// Fast, non-model enqueue called when a root run reaches terminal completion.
    /// Never blocks on a provider call and never throws into run cleanup.
    /// </summary>
    public async Task ScheduleRunCompletedAsync(AgentRun run, CancellationToken cancellationToken)
    {
        if (!Enabled || run.State != HarnessRunState.Completed) return;
        try
        {
            if (await subagentGuard.IsInternalRunAsync(run.RunId, cancellationToken).ConfigureAwait(false)) return;
            var selection = await selections.GetAsync(run.RunId, cancellationToken).ConfigureAwait(false);
            if (!AiTitlesAndSummariesPolicy.IsPinned(selection?.Selection)) return;

            var created = await store.EnsureJobsForCompletedRunAsync(
                run.RunId.Value, run.SessionId.Value, cancellationToken).ConfigureAwait(false);
            foreach (var key in created)
                await _queue.Writer.WriteAsync(key, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Host/run teardown cancelled scheduling; nothing was dispatched to a provider.
        }
        catch (Exception error)
        {
            _logger?.LogWarning("AI session insight scheduling failed ({ErrorType})", error.GetType().Name);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!Enabled)
        {
            // Still drain nothing: disabled host instances (e.g. scripted model) never call providers.
            return;
        }

        try
        {
            var recovered = await store.RecoverOnStartupAsync(PendingMaxAge, stoppingToken).ConfigureAwait(false);
            foreach (var key in recovered) await _queue.Writer.WriteAsync(key, stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            // Cosmetic background work must never fault ExecuteTask: .NET's default
            // BackgroundServiceExceptionBehavior.StopHost would otherwise stop the Host.
            _logger?.LogWarning("AI session insight startup recovery failed ({ErrorType})", error.GetType().Name);
        }

        await foreach (var key in _queue.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                await ProcessAsync(key, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception error)
            {
                _logger?.LogWarning("AI session insight {Kind} job failed unexpectedly ({ErrorType})",
                    key.Kind, error.GetType().Name);
                try
                {
                    await store.CompleteAsync(key, null, "ai_summary_internal", CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception cleanupError)
                {
                    _logger?.LogWarning("AI session insight failure state could not be saved ({ErrorType})",
                        cleanupError.GetType().Name);
                }
            }
        }
    }

    private async Task ProcessAsync(InsightJobKey key, CancellationToken ct)
    {
        if (!await store.TryClaimAsync(key, ct).ConfigureAwait(false)) return;
        var generatorService = generator;
        if (generatorService is null)
        {
            await store.CompleteAsync(key, null, "ai_summary_disabled", ct).ConfigureAwait(false);
            return;
        }

        var run = await eventStore.GetRunAsync(new RunId(key.RunId), ct).ConfigureAwait(false);
        if (run is null || run.State != HarnessRunState.Completed)
        {
            await store.CompleteAsync(key, null, "ai_summary_run_not_completed", ct).ConfigureAwait(false);
            return;
        }

        var selection = await selections.GetAsync(run.RunId, ct).ConfigureAwait(false);
        if (!AiTitlesAndSummariesPolicy.IsPinned(selection?.Selection)
            || await subagentGuard.IsInternalRunAsync(run.RunId, ct).ConfigureAwait(false))
        {
            await store.CompleteAsync(key, null, "ai_summary_disabled", ct).ConfigureAwait(false);
            return;
        }

        var session = await sessions.GetAsync(key.SessionId, ct).ConfigureAwait(false);
        if (session is null)
        {
            await store.CompleteAsync(key, null, "ai_summary_session_missing", ct).ConfigureAwait(false);
            return;
        }

        if (key.Kind == InsightJobKey.TurnKind)
            await ProcessTurnAsync(key, run, session, generatorService, ct).ConfigureAwait(false);
        else
            await ProcessTitleAsync(key, run, session, generatorService, ct).ConfigureAwait(false);
    }

    private async Task ProcessTurnAsync(
        InsightJobKey key, AgentRun run, SessionDocument session, ISessionInsightGenerator generatorService, CancellationToken ct)
    {
        var userMessage = session.Messages.FirstOrDefault(message => message.Role == "user"
            && string.Equals(message.SourceRunId, run.RunId.Value, StringComparison.Ordinal))
            ?? session.Messages.FirstOrDefault(message => message.Role == "user");
        var userRequest = SessionInsightText.TypedPrompt(userMessage?.Content ?? string.Empty);
        if (userRequest.Length == 0)
        {
            await store.CompleteAsync(key, null, "ai_summary_input_invalid", ct).ConfigureAwait(false);
            return;
        }

        var replay = await activities.ListRunActivitiesAsync(key.RunId, beforeSequence: null, limit: 60, cancellationToken: ct)
            .ConfigureAwait(false);
        var digest = replay.StatusCode == 200 && replay.Body is not null
            ? SessionInsightText.BuildActivityDigest(JsonSerializer.SerializeToElement(replay.Body))
            : string.Empty;
        var reply = session.Messages.LastOrDefault(message => (message.Role == "ai" || message.Role == "assistant")
            && string.Equals(message.SourceRunId, run.RunId.Value, StringComparison.Ordinal))?.Content
            ?? session.Messages.LastOrDefault(message => message.Role == "ai")?.Content;
        var replyExcerpt = SessionInsightText.Excerpt(reply);

        var result = await generatorService.GenerateTurnSummaryAsync(run, userRequest, digest, replyExcerpt, ct)
            .ConfigureAwait(false);
        await RecordUsageAsync(run, result, ct).ConfigureAwait(false);
        await store.CompleteAsync(key, result.Text, result.FailureCode, ct).ConfigureAwait(false);
    }

    private async Task ProcessTitleAsync(
        InsightJobKey key, AgentRun run, SessionDocument session, ISessionInsightGenerator generatorService, CancellationToken ct)
    {
        var firstUser = session.Messages.FirstOrDefault(message => message.Role == "user");
        var userRequest = SessionInsightText.TypedPrompt(firstUser?.Content ?? string.Empty);
        if (userRequest.Length == 0 && firstUser is not null)
            userRequest = SessionInsightText.Excerpt(firstUser.Content, 800);
        if (userRequest.Length == 0)
        {
            await store.CompleteAsync(key, null, "ai_summary_input_invalid", ct).ConfigureAwait(false);
            return;
        }

        // Reuse this turn's fresh summary when ready so the title names the work done, not just the raw request.
        var turnSummary = await store.GetTurnSummaryAsync(run.RunId.Value, ct).ConfigureAwait(false);
        var outcome = turnSummary is { Status: "succeeded", Text: { Length: > 0 } text }
            ? text
            : SessionInsightText.Excerpt(session.Messages.LastOrDefault(message => message.Role == "ai")?.Content);

        var expectedTitle = session.Title;
        var result = await generatorService.GenerateTitleAsync(run, userRequest, outcome, ct).ConfigureAwait(false);
        await RecordUsageAsync(run, result, ct).ConfigureAwait(false);
        if (result.Text is { Length: > 0 } title)
        {
            var applied = await sessions.TrySetAiTitleAsync(session.Id, expectedTitle, title, ct).ConfigureAwait(false);
            await store.CompleteAsync(key, applied ? title : null, applied ? null : "ai_title_superseded", ct)
                .ConfigureAwait(false);
            return;
        }

        await store.CompleteAsync(key, null, result.FailureCode, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Records paid tokens on the originating run with a fresh auxiliary model_step_id and
    /// safe code ai_summary_usage (no model.step_started/completed). The run is already
    /// terminal; version reload retries cover a concurrent history write.
    /// </summary>
    private async Task RecordUsageAsync(AgentRun run, SessionInsightCallResult result, CancellationToken ct)
    {
        if (result.Usage is not { } usage) return;
        try
        {
            for (var attempt = 0; attempt < 3; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                var current = await eventStore.GetRunAsync(run.RunId, ct).ConfigureAwait(false);
                if (current is null || !current.State.IsTerminal()) return;
                var payloadBytes = SessionInsightGenerator.SerializeUsage(usage);
                var payloadId = ids.NewPayloadId();
                var payload = new HarnessPayloadIntent(
                    payloadId, HarnessPayloadKind.ModelUsage,
                    HarnessPayloadAudience.AuthenticatedClient | HarnessPayloadAudience.ModelContext,
                    HarnessPayloadEncoding.Json, payloadBytes.Length, payloadBytes);
                var evt = new HarnessEventIntent(
                    ids.NewEventId(), HarnessEventKind.ModelUsageRecorded,
                    modelStepId: ids.NewModelStepId(), payloadId: payloadId,
                    safeCode: AiTitlesAndSummariesPolicy.UsageSafeCode);
                var now = DateTimeOffset.UtcNow;
                var updatedAt = current.TerminalAt is { } terminal && terminal > now ? terminal : now;
                var next = new AgentRun(
                    current.RunId, current.SessionId, current.WorkspaceId, current.Status,
                    checked(current.Version + 1), checked(current.LastSequence + 1),
                    current.BudgetWindow, current.ModelStepsInWindow, current.ToolCallsInWindow,
                    current.Preset, current.PolicySnapshotVersion, current.PolicySnapshotSha256,
                    current.CreatedAt, updatedAt, current.TerminalAt, current.TerminalErrorCode,
                    current.PermissionProfileVersion, current.TerminalFailure);
                var committed = await eventStore.CommitAsync(
                    new HarnessCommit(current.RunId, current.Version, next, [evt], [payload], []), ct).ConfigureAwait(false);
                if (committed.Outcome == HarnessCommitOutcome.Committed) return;
            }

            _logger?.LogWarning("AI session insight usage for run hit commit contention");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            // Summary was already produced; a usage write failure never discards display text.
            _logger?.LogWarning("AI session insight usage recording failed ({ErrorType})", error.GetType().Name);
        }
    }
}
