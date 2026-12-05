using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RuAgent.Harness.Persistence;

namespace RuBackend.Harness;

/// <summary>
/// Keeps the workspace change journal bounded: shortly after the Host starts and then every few
/// hours it removes settled entries older than <see cref="Retention"/> and trims each workspace to
/// <see cref="MaxPayloadBytesPerWorkspace"/> of retained content. A failed pass is logged and
/// retried at the next interval; it never affects a run.
/// </summary>
public sealed class WorkspaceJournalRetentionService : BackgroundService
{
    public static readonly TimeSpan Retention = TimeSpan.FromDays(14);

    /// <summary>How long a rewind can restore a file from its stored pre-image (ADR 0059).</summary>
    public static readonly TimeSpan CheckpointContentRetention = TimeSpan.FromDays(30);
    public const long MaxPayloadBytesPerWorkspace = 64L * 1024 * 1024;

    private readonly WorkspaceCoordinatorStore _store;
    private readonly TimeProvider _clock;
    private readonly ILogger<WorkspaceJournalRetentionService> _logger;
    private readonly TimeSpan _startupDelay;
    private readonly TimeSpan _interval;
    private readonly RuAgent.Harness.Persistence.FileCheckpoints.SqliteFileCheckpointStore? _checkpoints;

    public WorkspaceJournalRetentionService(
        WorkspaceCoordinatorStore store,
        TimeProvider clock,
        ILogger<WorkspaceJournalRetentionService> logger,
        TimeSpan? startupDelay = null,
        TimeSpan? interval = null,
        RuAgent.Harness.Persistence.FileCheckpoints.SqliteFileCheckpointStore? checkpoints = null)
    {
        _checkpoints = checkpoints;
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _startupDelay = startupDelay ?? TimeSpan.FromSeconds(30);
        _interval = interval ?? TimeSpan.FromHours(6);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(_startupDelay, _clock, stoppingToken).ConfigureAwait(false);
            while (!stoppingToken.IsCancellationRequested)
            {
                await PruneOnceAsync(stoppingToken).ConfigureAwait(false);
                await Task.Delay(_interval, _clock, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The Host is stopping.
        }
    }

    /// <summary>One retention pass; returns null when the store refused it.</summary>
    public async Task<WorkspaceJournalPruneResult?> PruneOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            var result = await _store.PruneChangeJournalAsync(
                _clock.GetUtcNow() - Retention,
                MaxPayloadBytesPerWorkspace,
                cancellationToken).ConfigureAwait(false);
            if (result.Total > 0)
            {
                _logger.LogInformation(
                    "Workspace change journal pruned {RemovedByAge} old and {RemovedByBudget} over-budget entries",
                    result.RemovedByAge,
                    result.RemovedByBudget);
            }

            await ExpireCheckpointContentAsync(cancellationToken).ConfigureAwait(false);
            return result;
        }
        catch (HarnessStoreException error)
        {
            _logger.LogWarning(error, "Workspace change journal retention pass failed; it will run again later");
            return null;
        }
    }

    private async Task ExpireCheckpointContentAsync(CancellationToken cancellationToken)
    {
        if (_checkpoints is null) return;
        try
        {
            var expired = await _checkpoints.ExpireContentAsync(_clock.GetUtcNow() - CheckpointContentRetention, cancellationToken)
                .ConfigureAwait(false);
            if (expired > 0) _logger.LogInformation("File checkpoint retention dropped {Expired} old pre-images", expired);
        }
        catch (HarnessStoreException error)
        {
            _logger.LogWarning(error, "File checkpoint retention pass failed; it will run again later");
        }
    }
}
