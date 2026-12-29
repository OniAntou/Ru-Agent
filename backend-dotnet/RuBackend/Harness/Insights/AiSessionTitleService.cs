using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Persistence;
using RuBackend.Business.Sessions;
using RuBackend.Providers;

namespace RuBackend.Harness.Insights;

/// <summary>
/// Post-turn worker for one-time AI session titles (ADR 0076). A title job is
/// deduplicated per session in SQLite before entering the queue, claimed once, and
/// never retried on another model or re-sent after a crash. Failures end with a named
/// code and leave the prompt-derived title untouched.
/// </summary>
public sealed class AiSessionTitleService(
    AgentAiTitleStore store,
    ISessionStore sessions,
    ISessionTitleGenerator? generator,
    SqliteAgentRunProviderSelectionStore selections,
    AgentV1SubagentGuard subagentGuard,
    IHarnessEventStore eventStore,
    IIdGenerator ids,
    ILogger<AiSessionTitleService>? logger = null) : Microsoft.Extensions.Hosting.BackgroundService
{
    private readonly Channel<TitleJobKey> _queue = Channel.CreateUnbounded<TitleJobKey>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });

    internal TimeSpan PendingMaxAge { get; set; } = TimeSpan.FromMinutes(5);

    private readonly ILogger<AiSessionTitleService>? _logger = logger;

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
            if (!AiSessionTitlesPolicy.IsPinned(selection?.Selection)) return;

            var key = await store.EnsureTitleJobAsync(
                run.RunId.Value, run.SessionId.Value, cancellationToken).ConfigureAwait(false);
            if (key is { } job)
                await _queue.Writer.WriteAsync(job, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Host/run teardown cancelled scheduling; nothing was dispatched to a provider.
        }
        catch (Exception error)
        {
            _logger?.LogWarning("AI session title scheduling failed ({ErrorType})", error.GetType().Name);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!Enabled)
        {
            // Disabled host instances (e.g. scripted model) never call providers.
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
            _logger?.LogWarning("AI session title startup recovery failed ({ErrorType})", error.GetType().Name);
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
                _logger?.LogWarning("AI session title job failed unexpectedly ({ErrorType})", error.GetType().Name);
                try
                {
                    await store.CompleteAsync(key, null, "ai_title_internal", CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception cleanupError)
                {
                    _logger?.LogWarning("AI session title failure state could not be saved ({ErrorType})",
                        cleanupError.GetType().Name);
                }
            }
        }
    }

    private async Task ProcessAsync(TitleJobKey key, CancellationToken ct)
    {
        if (!await store.TryClaimAsync(key, ct).ConfigureAwait(false)) return;
        var generatorService = generator;
        if (generatorService is null)
        {
            await store.CompleteAsync(key, null, "ai_title_disabled", ct).ConfigureAwait(false);
            return;
        }

        var run = await eventStore.GetRunAsync(new RunId(key.RunId), ct).ConfigureAwait(false);
        if (run is null || run.State != HarnessRunState.Completed)
        {
            await store.CompleteAsync(key, null, "ai_title_run_not_completed", ct).ConfigureAwait(false);
            return;
        }

        var selection = await selections.GetAsync(run.RunId, ct).ConfigureAwait(false);
        if (!AiSessionTitlesPolicy.IsPinned(selection?.Selection)
            || await subagentGuard.IsInternalRunAsync(run.RunId, ct).ConfigureAwait(false))
        {
            await store.CompleteAsync(key, null, "ai_title_disabled", ct).ConfigureAwait(false);
            return;
        }

        var session = await sessions.GetAsync(key.SessionId, ct).ConfigureAwait(false);
        if (session is null)
        {
            await store.CompleteAsync(key, null, "ai_title_session_missing", ct).ConfigureAwait(false);
            return;
        }

        await ProcessTitleAsync(key, run, session, generatorService, ct).ConfigureAwait(false);
    }

    private async Task ProcessTitleAsync(
        TitleJobKey key, AgentRun run, SessionDocument session, ISessionTitleGenerator generatorService, CancellationToken ct)
    {
        var firstUser = session.Messages.FirstOrDefault(message => message.Role == "user");
        var userRequest = SessionTitleText.TypedPrompt(firstUser?.Content ?? string.Empty);
        if (userRequest.Length == 0 && firstUser is not null)
            userRequest = SessionTitleText.Excerpt(firstUser.Content, 800);
        if (userRequest.Length == 0)
        {
            await store.CompleteAsync(key, null, "ai_title_input_invalid", ct).ConfigureAwait(false);
            return;
        }

        var reply = session.Messages.LastOrDefault(message => (message.Role == "ai" || message.Role == "assistant")
            && string.Equals(message.SourceRunId, run.RunId.Value, StringComparison.Ordinal))?.Content
            ?? session.Messages.LastOrDefault(message => message.Role == "ai")?.Content;
        var outcome = SessionTitleText.Excerpt(reply);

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
    /// safe code ai_title_usage (no model.step_started/completed). The run is already
    /// terminal; version reload retries cover a concurrent history write.
    /// </summary>
    private async Task RecordUsageAsync(AgentRun run, SessionTitleCallResult result, CancellationToken ct)
    {
        if (result.Usage is not { } usage) return;
        try
        {
            for (var attempt = 0; attempt < 3; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                var current = await eventStore.GetRunAsync(run.RunId, ct).ConfigureAwait(false);
                if (current is null || !current.State.IsTerminal()) return;
                var payloadBytes = SessionTitleGenerator.SerializeUsage(usage);
                var payloadId = ids.NewPayloadId();
                var payload = new HarnessPayloadIntent(
                    payloadId, HarnessPayloadKind.ModelUsage,
                    HarnessPayloadAudience.AuthenticatedClient | HarnessPayloadAudience.ModelContext,
                    HarnessPayloadEncoding.Json, payloadBytes.Length, payloadBytes);
                var evt = new HarnessEventIntent(
                    ids.NewEventId(), HarnessEventKind.ModelUsageRecorded,
                    modelStepId: ids.NewModelStepId(), payloadId: payloadId,
                    safeCode: AiSessionTitlesPolicy.UsageSafeCode);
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

            _logger?.LogWarning("AI session title usage for run hit commit contention");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            // A usage write failure never discards a title that was already produced.
            _logger?.LogWarning("AI session title usage recording failed ({ErrorType})", error.GetType().Name);
        }
    }
}
