using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using RuAgent.Broker.Tools.Files;
using RuAgent.Harness.Core;
using RuAgent.Harness.Persistence;
using RuAgent.Harness.Persistence.FileCheckpoints;

namespace RuBackend.Harness.FileCheckpoints;

/// <summary>
/// Persists what the Broker observed a root run's file tools change (ADR 0059): the first
/// pre-image per file, encrypted with the workspace journal key and bound to the run and path.
/// A failure never fails the tool call; it marks the run so a rewind reports the gap.
/// </summary>
public sealed class FileCheckpointRecorder : IFileCheckpointSink
{
    /// <summary>Encrypted pre-image bytes one run may keep; later pre-images keep their hash only.</summary>
    public const long MaxRunContentBytes = 64L * 1024 * 1024;

    private readonly SqliteFileCheckpointStore _store;
    private readonly IWorkspaceJournalProtector _protector;
    private readonly TimeProvider _clock;
    private readonly ILogger _logger;

    public FileCheckpointRecorder(
        SqliteFileCheckpointStore store,
        IWorkspaceJournalProtector protector,
        TimeProvider clock,
        ILogger<FileCheckpointRecorder> logger)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _protector = protector ?? throw new ArgumentNullException(nameof(protector));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task RecordAsync(
        string runId,
        IReadOnlyList<FileCheckpointObservation> observations,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(runId) || observations is not { Count: > 0 }) return;
        try
        {
            var workspace = await _store.GetRootRunWorkspaceAsync(runId, cancellationToken).ConfigureAwait(false);
            // Internal runs write their own worktrees; their changes reach the workspace through
            // the root run's apply, which is recorded under the root run.
            if (workspace is null) return;
            var recordedFirstOrders = await _store.GetRecordedFirstOrdersAsync(runId, cancellationToken)
                .ConfigureAwait(false);
            var batchCaptured = new HashSet<string>(StringComparer.Ordinal);
            var writes = new List<FileCheckpointWrite>(observations.Count);
            foreach (var observation in observations.OrderBy(item => item.Order))
            {
                writes.Add(await ToWriteAsync(new WorkspaceId(workspace), runId, observation,
                    recordedFirstOrders, batchCaptured, cancellationToken)
                    .ConfigureAwait(false));
            }

            await _store.RecordAsync(runId, writes, _clock.GetUtcNow(), MaxRunContentBytes, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            _logger.LogError(error, "File checkpoints for run {RunId} could not be recorded", runId);
            try
            {
                await _store.RecordGapAsync(runId, "checkpoint_record_failed", _clock.GetUtcNow(), CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (Exception gapError) when (gapError is not OutOfMemoryException)
            {
                _logger.LogError(gapError, "The checkpoint gap for run {RunId} could not be recorded", runId);
            }
        }
    }

    private async Task<FileCheckpointWrite> ToWriteAsync(
        WorkspaceId workspace,
        string runId,
        FileCheckpointObservation observation,
        IReadOnlyDictionary<string, long> recordedFirstOrders,
        HashSet<string> batchCaptured,
        CancellationToken cancellationToken)
    {
        var before = ToStoredHash(observation.BeforeSha256);
        var after = ToStoredHash(observation.AfterSha256);
        if (observation.RelativePath is not { } relative)
        {
            return new(PathKey(observation.CanonicalPath), null, observation.Order, before, after,
                FileCheckpointContentStates.OutsideWorkspace, 0, null);
        }

        var key = PathKey(relative);
        // Only the earliest change of a file in a run needs its pre-image; later ones extend
        // the chain. An observation flushed after a later one but carrying an earlier order
        // becomes that earliest change, so it still needs its content.
        var first = batchCaptured.Add(key)
            && (!recordedFirstOrders.TryGetValue(key, out var knownFirst) || observation.Order < knownFirst);
        if (FileHashService.IsMissing(observation.BeforeSha256))
            return new(key, relative, observation.Order, before, after, FileCheckpointContentStates.Absent, 0, null);
        if (!first || observation.BeforeContent is null)
            return new(key, relative, observation.Order, before, after, FileCheckpointContentStates.Unavailable, 0, null);

        var encrypted = await _protector.EncryptAsync(workspace, runId, relative, observation.BeforeContent, cancellationToken)
            .ConfigureAwait(false);
        return new(key, relative, observation.Order, before, after, FileCheckpointContentStates.Stored,
            encrypted.Ciphertext.Length, encrypted);
    }

    internal static string ToStoredHash(string brokerHash) =>
        FileHashService.IsMissing(brokerHash) ? SqliteFileCheckpointStore.MissingSha256 : brokerHash;

    internal static string ToBrokerHash(string storedHash) =>
        storedHash == SqliteFileCheckpointStore.MissingSha256 ? FileHashService.Missing : storedHash;

    private static string PathKey(string path) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path.Replace('\\', '/').ToUpperInvariant())))
            .ToLowerInvariant();
}
