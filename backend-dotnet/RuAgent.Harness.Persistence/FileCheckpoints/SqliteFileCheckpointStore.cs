using Microsoft.Data.Sqlite;

namespace RuAgent.Harness.Persistence.FileCheckpoints;

/// <summary>What a root run's content looked like before it first changed a file.</summary>
public static class FileCheckpointContentStates
{
    /// <summary>The pre-image is stored (encrypted).</summary>
    public const string Stored = "stored";

    /// <summary>The file did not exist before the run created it; restoring deletes it.</summary>
    public const string Absent = "absent";

    /// <summary>The pre-image was too large or over the run's budget and was not kept.</summary>
    public const string Unavailable = "unavailable";

    /// <summary>The pre-image was dropped by retention.</summary>
    public const string Expired = "expired";

    /// <summary>The file lies outside the run's workspace; only its count is reported.</summary>
    public const string OutsideWorkspace = "outside_workspace";
}

/// <summary>One observed change, merged into the run's row for that file.</summary>
public sealed record FileCheckpointWrite(
    string PathKey,
    string? NormalizedPath,
    long Order,
    string BeforeSha256,
    string AfterSha256,
    string ContentState,
    int ContentLength,
    EncryptedWorkspaceJournal? Content);

public sealed record FileCheckpointRow(
    string RunId,
    string PathKey,
    string? NormalizedPath,
    long FirstOrder,
    long LastOrder,
    string BeforeSha256,
    string AfterSha256,
    string ContentState,
    bool ChainBroken,
    EncryptedWorkspaceJournal? Content);

public sealed record FileCheckpointRun(
    string RunId,
    string WorkspaceId,
    DateTimeOffset CreatedAtUtc,
    bool IsTerminal);

/// <summary>Everything a rewind needs about the root runs it would undo.</summary>
public sealed record FileCheckpointRewindSource(
    IReadOnlyList<FileCheckpointRun> UndoneRuns,
    IReadOnlyList<FileCheckpointRow> Rows,
    IReadOnlySet<string> RunsWithGaps,
    bool SessionHasActiveRun);

/// <summary>
/// Durable file checkpoints for session rewind (ADR 0059). A root run keeps one row per file it
/// changed: the earliest pre-image and the latest hash it left. Internal (delegated) runs are not
/// recorded; their changes reach the parent workspace through the root run's apply.
/// </summary>
public sealed class SqliteFileCheckpointStore
{
    public const string MissingSha256 = "0000000000000000000000000000000000000000000000000000000000000000";

    private readonly HarnessSqliteOptions _options;

    public SqliteFileCheckpointStore(HarnessSqliteOptions options) =>
        _options = options ?? throw new ArgumentNullException(nameof(options));

    /// <summary>The workspace of a root run, or null for an unknown or internal run.</summary>
    public async Task<string?> GetRootRunWorkspaceAsync(string runId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);
        try
        {
            await using var connection = await _options.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT r.workspace_id FROM agent_runs r
                WHERE r.run_id = $run
                  AND NOT EXISTS(SELECT 1 FROM agent_internal_runs i WHERE i.run_id = r.run_id)
                """;
            command.Parameters.AddWithValue("$run", runId);
            return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
        }
        catch (SqliteException error)
        {
            throw new HarnessStoreException("file_checkpoint_store_failed", error);
        }
    }

    /// <summary>
    /// First recorded order per path key for the run, so callers can skip encrypting a
    /// pre-image the row already holds. An observation earlier than this order replaces
    /// the stored pre-image and must still carry its content.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, long>> GetRecordedFirstOrdersAsync(
        string runId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);
        try
        {
            await using var connection = await _options.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT path_key, first_order FROM agent_file_checkpoints WHERE run_id = $run";
            command.Parameters.AddWithValue("$run", runId);
            var firstOrders = new Dictionary<string, long>(StringComparer.Ordinal);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                firstOrders[reader.GetString(0)] = reader.GetInt64(1);
            return firstOrders;
        }
        catch (SqliteException error)
        {
            throw new HarnessStoreException("file_checkpoint_store_failed", error);
        }
    }

    /// <summary>
    /// Merges observed changes into the run's rows in one transaction. A later change extends the
    /// row's after-hash; an earlier one (flushed late) replaces its pre-image. A change whose
    /// hashes do not continue the row's chain marks it broken, because something else changed the
    /// file between the run's own writes. Pre-images past <paramref name="maxRunContentBytes"/>
    /// are not kept.
    /// </summary>
    public async Task RecordAsync(
        string runId,
        IReadOnlyList<FileCheckpointWrite> writes,
        DateTimeOffset nowUtc,
        long maxRunContentBytes,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);
        ArgumentNullException.ThrowIfNull(writes);
        if (writes.Count == 0) return;
        foreach (var write in writes) Validate(write);
        try
        {
            await using var connection = await _options.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var transaction = connection.BeginTransaction(deferred: false);
            long budgetUsed;
            await using (var budget = connection.CreateCommand())
            {
                budget.Transaction = transaction;
                budget.CommandText = "SELECT COALESCE(SUM(content_length), 0) FROM agent_file_checkpoints WHERE run_id = $run";
                budget.Parameters.AddWithValue("$run", runId);
                budgetUsed = Convert.ToInt64(await budget.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
            }

            foreach (var incoming in writes.OrderBy(write => write.Order))
            {
                var existing = await ReadRowAsync(connection, transaction, runId, incoming.PathKey, cancellationToken)
                    .ConfigureAwait(false);
                if (existing is null)
                {
                    var admitted = Admit(incoming, ref budgetUsed, maxRunContentBytes);
                    await InsertAsync(connection, transaction, runId, admitted, nowUtc, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                var merged = existing;
                if (incoming.Order > existing.LastOrder)
                {
                    merged = existing with
                    {
                        LastOrder = incoming.Order,
                        AfterSha256 = incoming.AfterSha256,
                        ChainBroken = existing.ChainBroken
                            || !string.Equals(incoming.BeforeSha256, existing.AfterSha256, StringComparison.Ordinal),
                    };
                }
                else if (incoming.Order < existing.FirstOrder)
                {
                    budgetUsed -= existing.Content?.Ciphertext.Length ?? 0;
                    var admitted = Admit(incoming, ref budgetUsed, maxRunContentBytes);
                    merged = existing with
                    {
                        FirstOrder = incoming.Order,
                        BeforeSha256 = incoming.BeforeSha256,
                        ContentState = admitted.ContentState,
                        Content = admitted.Content,
                        ChainBroken = existing.ChainBroken
                            || !string.Equals(incoming.AfterSha256, existing.BeforeSha256, StringComparison.Ordinal),
                    };
                }
                else
                {
                    // A change between the row's first and last cannot be placed in its chain.
                    merged = existing with { ChainBroken = true };
                }

                await UpdateAsync(connection, transaction, merged, nowUtc, cancellationToken).ConfigureAwait(false);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (SqliteException error)
        {
            throw new HarnessStoreException("file_checkpoint_store_failed", error);
        }
    }

    /// <summary>Marks a run whose checkpoints could not all be recorded.</summary>
    public async Task RecordGapAsync(string runId, string reason, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        try
        {
            await using var connection = await _options.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO agent_file_checkpoint_gaps(run_id, reason, created_at_utc)
                SELECT $run, $reason, $now WHERE EXISTS(SELECT 1 FROM agent_runs WHERE run_id = $run)
                ON CONFLICT(run_id) DO NOTHING
                """;
            command.Parameters.AddWithValue("$run", runId);
            command.Parameters.AddWithValue("$reason", reason.Length > 128 ? reason[..128] : reason);
            command.Parameters.AddWithValue("$now", HarnessSqliteMapper.Utc(nowUtc));
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (SqliteException error)
        {
            throw new HarnessStoreException("file_checkpoint_store_failed", error);
        }
    }

    /// <summary>
    /// Reads the root runs a rewind would undo: every root run of the session created at or after
    /// the earliest of <paramref name="affectedRunIds"/> (the runs of the removed messages), so a
    /// run that left no message of its own is undone with the turn after it.
    /// </summary>
    public async Task<FileCheckpointRewindSource> ReadRewindSourceAsync(
        string sessionId,
        IReadOnlyCollection<string> affectedRunIds,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        ArgumentNullException.ThrowIfNull(affectedRunIds);
        try
        {
            await using var connection = await _options.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var transaction = connection.BeginTransaction(deferred: true);
            bool active;
            await using (var activeCommand = connection.CreateCommand())
            {
                activeCommand.Transaction = transaction;
                activeCommand.CommandText = """
                    SELECT EXISTS(SELECT 1 FROM agent_runs r WHERE r.session_id = $session AND r.terminal_at_utc IS NULL
                        AND NOT EXISTS(SELECT 1 FROM agent_internal_runs i WHERE i.run_id = r.run_id))
                    """;
                activeCommand.Parameters.AddWithValue("$session", sessionId);
                active = Convert.ToInt64(await activeCommand.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)) != 0;
            }

            string? cutoff = null;
            foreach (var runId in affectedRunIds.Distinct(StringComparer.Ordinal))
            {
                await using var created = connection.CreateCommand();
                created.Transaction = transaction;
                created.CommandText = "SELECT created_at_utc FROM agent_runs WHERE run_id = $run AND session_id = $session";
                created.Parameters.AddWithValue("$run", runId);
                created.Parameters.AddWithValue("$session", sessionId);
                if (await created.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is string value
                    && (cutoff is null || HarnessSqliteMapper.ParseUtc(value) < HarnessSqliteMapper.ParseUtc(cutoff)))
                {
                    cutoff = value;
                }
            }

            if (cutoff is null)
            {
                return new FileCheckpointRewindSource([], [], new HashSet<string>(StringComparer.Ordinal), active);
            }

            var cutoffUtc = HarnessSqliteMapper.ParseUtc(cutoff);
            var runs = new List<FileCheckpointRun>();
            await using (var runCommand = connection.CreateCommand())
            {
                runCommand.Transaction = transaction;
                runCommand.CommandText = """
                    SELECT r.run_id, r.workspace_id, r.created_at_utc, r.terminal_at_utc IS NOT NULL
                    FROM agent_runs r
                    WHERE r.session_id = $session
                      AND NOT EXISTS(SELECT 1 FROM agent_internal_runs i WHERE i.run_id = r.run_id)
                    """;
                runCommand.Parameters.AddWithValue("$session", sessionId);
                await using var reader = await runCommand.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    var createdAt = HarnessSqliteMapper.ParseUtc(reader.GetString(2));
                    if (createdAt >= cutoffUtc)
                        runs.Add(new(reader.GetString(0), reader.GetString(1), createdAt, reader.GetBoolean(3)));
                }
            }

            runs.Sort((left, right) => left.CreatedAtUtc != right.CreatedAtUtc
                ? left.CreatedAtUtc.CompareTo(right.CreatedAtUtc)
                : string.CompareOrdinal(left.RunId, right.RunId));
            var rows = new List<FileCheckpointRow>();
            var gaps = new HashSet<string>(StringComparer.Ordinal);
            foreach (var run in runs)
            {
                await using (var rowCommand = connection.CreateCommand())
                {
                    rowCommand.Transaction = transaction;
                    rowCommand.CommandText = RowSelect + " WHERE run_id = $run ORDER BY first_order, path_key";
                    rowCommand.Parameters.AddWithValue("$run", run.RunId);
                    await using var reader = await rowCommand.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) rows.Add(ReadRow(reader));
                }

                await using var gapCommand = connection.CreateCommand();
                gapCommand.Transaction = transaction;
                gapCommand.CommandText = "SELECT 1 FROM agent_file_checkpoint_gaps WHERE run_id = $run";
                gapCommand.Parameters.AddWithValue("$run", run.RunId);
                if (await gapCommand.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not null)
                    gaps.Add(run.RunId);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new FileCheckpointRewindSource(runs, rows, gaps, active);
        }
        catch (SqliteException error)
        {
            throw new HarnessStoreException("file_checkpoint_store_failed", error);
        }
    }

    /// <summary>Drops the checkpoints of runs a committed rewind removed from the session.</summary>
    public async Task<int> DeleteForRunsAsync(IReadOnlyCollection<string> runIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(runIds);
        if (runIds.Count == 0) return 0;
        try
        {
            await using var connection = await _options.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var transaction = connection.BeginTransaction(deferred: false);
            var removed = 0;
            foreach (var runId in runIds.Distinct(StringComparer.Ordinal))
            {
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    DELETE FROM agent_file_checkpoints WHERE run_id = $run;
                    DELETE FROM agent_file_checkpoint_gaps WHERE run_id = $run;
                    """;
                command.Parameters.AddWithValue("$run", runId);
                removed += await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return removed;
        }
        catch (SqliteException error)
        {
            throw new HarnessStoreException("file_checkpoint_store_failed", error);
        }
    }

    /// <summary>Drops pre-images recorded before <paramref name="olderThanUtc"/>; the rows stay so a rewind reports them.</summary>
    public async Task<int> ExpireContentAsync(DateTimeOffset olderThanUtc, CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = await _options.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                UPDATE agent_file_checkpoints
                SET content_state = 'expired', content_length = 0, protection_version = NULL,
                    nonce = NULL, ciphertext = NULL, authentication_tag = NULL
                WHERE content_state = 'stored' AND created_at_utc < $cutoff
                """;
            command.Parameters.AddWithValue("$cutoff", HarnessSqliteMapper.Utc(olderThanUtc));
            return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (SqliteException error)
        {
            throw new HarnessStoreException("file_checkpoint_store_failed", error);
        }
    }

    private const string RowSelect = """
        SELECT run_id, path_key, normalized_path, first_order, last_order, before_sha256, after_sha256,
               content_state, chain_broken, protection_version, nonce, ciphertext, authentication_tag
        FROM agent_file_checkpoints
        """;

    private static FileCheckpointRow ReadRow(SqliteDataReader reader) => new(
        reader.GetString(0),
        reader.GetString(1),
        reader.IsDBNull(2) ? null : reader.GetString(2),
        reader.GetInt64(3),
        reader.GetInt64(4),
        reader.GetString(5),
        reader.GetString(6),
        reader.GetString(7),
        reader.GetInt64(8) != 0,
        reader.IsDBNull(11)
            ? null
            : new EncryptedWorkspaceJournal(reader.GetInt32(9), (byte[])reader[10], (byte[])reader[11], (byte[])reader[12]));

    private static async Task<FileCheckpointRow?> ReadRowAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string runId,
        string pathKey,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = RowSelect + " WHERE run_id = $run AND path_key = $key";
        command.Parameters.AddWithValue("$run", runId);
        command.Parameters.AddWithValue("$key", pathKey);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadRow(reader) : null;
    }

    private static FileCheckpointWrite Admit(FileCheckpointWrite write, ref long budgetUsed, long maxRunContentBytes)
    {
        if (write.Content is null) return write;
        var length = write.Content.Ciphertext.Length;
        if (budgetUsed + length > maxRunContentBytes)
        {
            return write with { ContentState = FileCheckpointContentStates.Unavailable, Content = null, ContentLength = 0 };
        }

        budgetUsed += length;
        return write;
    }

    private static async Task InsertAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string runId,
        FileCheckpointWrite write,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        // Internal runs and runs that no longer exist record nothing.
        command.CommandText = """
            INSERT INTO agent_file_checkpoints(
                run_id, path_key, normalized_path, first_order, last_order, before_sha256, after_sha256,
                content_state, chain_broken, content_length, protection_version, nonce, ciphertext,
                authentication_tag, created_at_utc, updated_at_utc)
            SELECT $run, $key, $path, $order, $order, $before, $after, $state, 0, $length,
                   $version, $nonce, $ciphertext, $tag, $now, $now
            WHERE EXISTS(SELECT 1 FROM agent_runs WHERE run_id = $run)
              AND NOT EXISTS(SELECT 1 FROM agent_internal_runs WHERE run_id = $run)
            """;
        command.Parameters.AddWithValue("$run", runId);
        command.Parameters.AddWithValue("$key", write.PathKey);
        command.Parameters.AddWithValue("$path", (object?)write.NormalizedPath ?? DBNull.Value);
        command.Parameters.AddWithValue("$order", write.Order);
        command.Parameters.AddWithValue("$before", write.BeforeSha256);
        command.Parameters.AddWithValue("$after", write.AfterSha256);
        command.Parameters.AddWithValue("$state", write.ContentState);
        command.Parameters.AddWithValue("$now", HarnessSqliteMapper.Utc(nowUtc));
        AddContent(command, write.Content);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task UpdateAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        FileCheckpointRow row,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE agent_file_checkpoints
            SET first_order = $first, last_order = $last, before_sha256 = $before, after_sha256 = $after,
                content_state = $state, chain_broken = $broken, content_length = $length,
                protection_version = $version, nonce = $nonce, ciphertext = $ciphertext,
                authentication_tag = $tag, updated_at_utc = $now
            WHERE run_id = $run AND path_key = $key
            """;
        command.Parameters.AddWithValue("$run", row.RunId);
        command.Parameters.AddWithValue("$key", row.PathKey);
        command.Parameters.AddWithValue("$first", row.FirstOrder);
        command.Parameters.AddWithValue("$last", row.LastOrder);
        command.Parameters.AddWithValue("$before", row.BeforeSha256);
        command.Parameters.AddWithValue("$after", row.AfterSha256);
        command.Parameters.AddWithValue("$state", row.ContentState);
        command.Parameters.AddWithValue("$broken", row.ChainBroken ? 1 : 0);
        command.Parameters.AddWithValue("$now", HarnessSqliteMapper.Utc(nowUtc));
        AddContent(command, row.Content);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static void AddContent(SqliteCommand command, EncryptedWorkspaceJournal? content)
    {
        command.Parameters.AddWithValue("$length", content?.Ciphertext.Length ?? 0);
        command.Parameters.AddWithValue("$version", content is null ? DBNull.Value : content.ProtectionVersion);
        command.Parameters.AddWithValue("$nonce", content is null ? DBNull.Value : content.Nonce.ToArray());
        command.Parameters.AddWithValue("$ciphertext", content is null ? DBNull.Value : content.Ciphertext.ToArray());
        command.Parameters.AddWithValue("$tag", content is null ? DBNull.Value : content.AuthenticationTag.ToArray());
    }

    private static void Validate(FileCheckpointWrite write)
    {
        if (write.PathKey is not { Length: 64 } || write.BeforeSha256 is not { Length: 64 } || write.AfterSha256 is not { Length: 64 })
            throw new HarnessStoreException("file_checkpoint_invalid");
        var stored = string.Equals(write.ContentState, FileCheckpointContentStates.Stored, StringComparison.Ordinal);
        if (stored != write.Content is not null)
            throw new HarnessStoreException("file_checkpoint_invalid");
        if (write.ContentState is not (FileCheckpointContentStates.Stored or FileCheckpointContentStates.Absent
            or FileCheckpointContentStates.Unavailable or FileCheckpointContentStates.OutsideWorkspace))
            throw new HarnessStoreException("file_checkpoint_invalid");
        if ((write.NormalizedPath is null) != (write.ContentState == FileCheckpointContentStates.OutsideWorkspace))
            throw new HarnessStoreException("file_checkpoint_invalid");
    }
}
