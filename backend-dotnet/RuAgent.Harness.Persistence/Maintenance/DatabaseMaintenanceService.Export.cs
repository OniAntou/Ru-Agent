using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using RuAgent.Harness.Persistence.Privacy;

namespace RuAgent.Harness.Persistence.Maintenance;

public sealed partial class DatabaseMaintenanceService
{
    private const string PlaintextColumnTable = "ru_plaintext";

    /// <summary>The tables whose rows carry an encrypted value, in visit order.</summary>
    private static readonly string[] ProtectedTables =
    [
        "agent_payloads",
        "agent_workspaces",
        "agent_session_work_states",
        "workspace_change_journal",
        "agent_subagent_scopes",
        "agent_subagent_change_sets",
        "agent_subagent_workspace_allocations",
        "agent_subagent_change_chunks",
        "agent_subagent_apply_files",
        "agent_file_checkpoints",
    ];

    /// <summary>
    /// Writes a readable copy of the database for inspection. The copy is an online snapshot
    /// like a backup, plus every protected value decrypted with this Windows user's key into
    /// <c>ru_plaintext</c> and one <c>&lt;table&gt;_plaintext</c> view per protected table.
    /// The original rows and the live database are never changed. The copy is not a backup:
    /// it has no key or manifest, so restore refuses it, and it is readable by whoever can
    /// read the file, which is created for the current user only.
    /// </summary>
    public async Task<DatabaseMaintenanceResult> ExportDecryptedAsync(
        string destinationFile,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationFile);
        if (!OperatingSystem.IsWindows())
            throw new DatabaseMaintenanceException("database_export_requires_windows");
        var destination = Path.GetFullPath(destinationFile);
        if (Directory.Exists(destination) || File.Exists(destination))
            throw new DatabaseMaintenanceException("database_export_destination_exists");
        if (!File.Exists(_options.DatabasePath))
            throw new DatabaseMaintenanceException("database_missing");
        if (!File.Exists(_keyPath))
            throw new DatabaseMaintenanceException("harness_key_missing");

        var parent = Path.GetDirectoryName(destination)!;
        Directory.CreateDirectory(parent);
        var sourceBytes = new FileInfo(_options.DatabasePath).Length
            + (File.Exists(_options.DatabasePath + "-wal") ? new FileInfo(_options.DatabasePath + "-wal").Length : 0);
        // The snapshot plus a plaintext copy of the protected values, at most the same again.
        var requiredBytes = checked(Math.Max(16L * 1024 * 1024, sourceBytes * 2));
        if (AvailableFreeSpace(parent) < requiredBytes)
            throw new DatabaseMaintenanceException("database_export_insufficient_space");

        var key = ReadOpaqueDpapiKey(_keyPath);
        // Plaintext only ever exists inside a folder only this user can open, journal and
        // WAL files included; the finished file keeps its own explicit ACL when it moves.
        var staging = Path.Combine(parent, ".ru-database-export-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            WindowsDpapiKeyStore.HardenDirectory(staging);
            var working = Path.Combine(staging, DatabaseFileName);
            await File.WriteAllBytesAsync(working, [], cancellationToken).ConfigureAwait(false);
            WindowsDpapiKeyStore.HardenFile(working);
            await CreateSqliteSnapshotAsync(_options.DatabasePath, working, cancellationToken).ConfigureAwait(false);
            await WritePlaintextAsync(working, key, cancellationToken).ConfigureAwait(false);
            File.Move(working, destination);
            return new DatabaseMaintenanceResult("export", "created", destination,
                Warnings: ["export_contains_plaintext"]);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            TryDeleteDirectory(staging);
        }
    }

    private static async Task WritePlaintextAsync(string path, byte[] key, CancellationToken cancellationToken)
    {
        await using var writer = await OpenReadWriteAsync(path, cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(writer, $"""
            PRAGMA journal_mode=WAL;
            CREATE TABLE {PlaintextColumnTable}(
                table_name TEXT NOT NULL,
                row_id INTEGER NOT NULL,
                -- No declared type: no affinity, so text stays text and bytes stay bytes.
                content,
                PRIMARY KEY(table_name, row_id)
            );
            CREATE TABLE ru_export_info(
                created_at_utc TEXT NOT NULL,
                note TEXT NOT NULL
            );
            INSERT INTO ru_export_info VALUES (
                '{DateTimeOffset.UtcNow:O}',
                'Decrypted inspection copy of a Ru database. Not a backup; Ru cannot restore it.');
            """, cancellationToken).ConfigureAwait(false);
        foreach (var table in ProtectedTables)
        {
            await ExecuteAsync(writer, $"""
                CREATE VIEW {QuoteIdentifier(table + "_plaintext")} AS
                SELECT source.*, plain.content AS plaintext
                FROM {QuoteIdentifier(table)} AS source
                LEFT JOIN {PlaintextColumnTable} AS plain
                    ON plain.table_name = '{table}' AND plain.row_id = source.rowid;
                """, cancellationToken).ConfigureAwait(false);
        }

        // WAL lets the reader walk the snapshot's rows while the writer adds plaintext.
        await using (var reader = await OpenReadOnlyAsync(path, cancellationToken).ConfigureAwait(false))
        await using (var transaction = (SqliteTransaction)await writer.BeginTransactionAsync(cancellationToken).ConfigureAwait(false))
        {
            await using var insert = writer.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = $"INSERT INTO {PlaintextColumnTable}(table_name, row_id, content) VALUES ($table, $row, $content);";
            var tableParameter = insert.Parameters.Add("$table", SqliteType.Text);
            var rowParameter = insert.Parameters.Add("$row", SqliteType.Integer);
            var contentParameter = insert.Parameters.Add("$content", SqliteType.Blob);
            await VisitProtectedRowsAsync(reader, key, async (row, ct) =>
            {
                tableParameter.Value = row.Table;
                rowParameter.Value = row.RowId;
                (contentParameter.SqliteType, contentParameter.Value) = Readable(row.Plaintext);
                await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        // One self-contained file: fold the WAL back in before the copy leaves staging.
        await ExecuteAsync(writer, "PRAGMA wal_checkpoint(TRUNCATE); PRAGMA journal_mode=DELETE;", cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>UTF-8 values become text so a SQLite browser shows them; anything else stays a blob.</summary>
    private static (SqliteType Type, object Value) Readable(ReadOnlyMemory<byte> plaintext)
    {
        try
        {
            return (SqliteType.Text, new UTF8Encoding(false, true).GetString(plaintext.Span));
        }
        catch (DecoderFallbackException)
        {
            return (SqliteType.Blob, plaintext.ToArray());
        }
    }

    private static async Task ExecuteAsync(SqliteConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
