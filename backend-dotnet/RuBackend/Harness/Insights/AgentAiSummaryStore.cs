using System.Globalization;
using Microsoft.Data.Sqlite;
using RuAgent.Harness.Persistence;

namespace RuBackend.Harness.Insights;

public sealed record InsightJobKey(string Kind, string SubjectId, string RunId, string SessionId)
{
    public const string TurnKind = "turn";
    public const string TitleKind = "session_title";
}

public sealed record TurnSummarySnapshot(string? Text, string Status);

/// <summary>
/// SQLite state for at-most-once AI insight jobs (ADR 0076). Kept outside
/// <c>IHarnessEventStore</c> so a post-run model call never races run-version CAS or
/// creates durable step events that replay would turn into Thinking rows or prose.
/// </summary>
public sealed class AgentAiSummaryStore(HarnessSqliteOptions options)
{
    public const string InterruptedCode = "ai_summary_interrupted";
    public const string ExpiredCode = "ai_summary_expired";

    private readonly HarnessSqliteOptions _options = options ?? throw new ArgumentNullException(nameof(options));

    private async Task<SqliteConnection> OpenAsync(CancellationToken ct)
    {
        var health = await HarnessSqliteSchema.EnsureInitializedAsync(_options, ct).ConfigureAwait(false);
        if (!health.IsAvailable)
            throw new HarnessStoreException(health.ErrorCode ?? "harness_store_unavailable");
        return await _options.OpenConnectionAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Inserts pending rows for a completed root run in one write transaction. A turn row
    /// is created at most once per run; a title row at most once per session while the
    /// session title is still prompt/default-derived. Returns only newly inserted jobs.
    /// </summary>
    public async Task<IReadOnlyList<InsightJobKey>> EnsureJobsForCompletedRunAsync(
        string runId, string sessionId, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        using var transaction = connection.BeginTransaction(deferred: false);
        string? titleSource = null;
        await using (var read = connection.CreateCommand())
        {
            read.Transaction = transaction;
            read.CommandText = "SELECT title_source FROM business_sessions WHERE session_id = $session;";
            read.Parameters.AddWithValue("$session", sessionId);
            titleSource = await read.ExecuteScalarAsync(ct).ConfigureAwait(false) as string;
        }

        if (titleSource is null) return Array.Empty<InsightJobKey>();

        var created = new List<InsightJobKey>(2);
        if (await InsertPendingAsync(connection, transaction,
            new InsightJobKey(InsightJobKey.TurnKind, runId, runId, sessionId), ct).ConfigureAwait(false))
        {
            created.Add(new InsightJobKey(InsightJobKey.TurnKind, runId, runId, sessionId));
        }

        if (titleSource is "default" or "prompt")
        {
            var titleJob = new InsightJobKey(InsightJobKey.TitleKind, sessionId, runId, sessionId);
            if (await InsertPendingAsync(connection, transaction, titleJob, ct).ConfigureAwait(false))
                created.Add(titleJob);
        }

        transaction.Commit();
        return created;
    }

    private async Task<bool> InsertPendingAsync(
        SqliteConnection connection, SqliteTransaction transaction, InsightJobKey key, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT OR IGNORE INTO agent_ai_summaries
                (subject_kind, subject_id, run_id, session_id, status, created_at_utc, updated_at_utc)
            VALUES ($kind, $id, $run, $session, 'pending', $now, $now);
            """;
        var now = Timestamp(DateTimeOffset.UtcNow);
        command.Parameters.AddWithValue("$kind", key.Kind);
        command.Parameters.AddWithValue("$id", key.SubjectId);
        command.Parameters.AddWithValue("$run", key.RunId);
        command.Parameters.AddWithValue("$session", key.SessionId);
        command.Parameters.AddWithValue("$now", now);
        return await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false) > 0;
    }

    public async Task<bool> TryClaimAsync(InsightJobKey key, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE agent_ai_summaries SET status = 'running', updated_at_utc = $now
            WHERE subject_kind = $kind AND subject_id = $id AND status = 'pending';
            """;
        command.Parameters.AddWithValue("$kind", key.Kind);
        command.Parameters.AddWithValue("$id", key.SubjectId);
        command.Parameters.AddWithValue("$now", Timestamp(DateTimeOffset.UtcNow));
        return await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false) == 1;
    }

    public async Task CompleteAsync(
        InsightJobKey key, string? text, string? failureCode, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE agent_ai_summaries SET status = $status, text = $text, failure_code = $code, updated_at_utc = $now
            WHERE subject_kind = $kind AND subject_id = $id;
            """;
        command.Parameters.AddWithValue("$status", text is not null ? "succeeded" : "failed");
        command.Parameters.AddWithValue("$text", text is null ? DBNull.Value : text);
        command.Parameters.AddWithValue("$code",
            text is null ? failureCode ?? "ai_summary_failed" : DBNull.Value);
        command.Parameters.AddWithValue("$now", Timestamp(DateTimeOffset.UtcNow));
        command.Parameters.AddWithValue("$kind", key.Kind);
        command.Parameters.AddWithValue("$id", key.SubjectId);
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<TurnSummarySnapshot?> GetTurnSummaryAsync(string runId, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT status, text FROM agent_ai_summaries
            WHERE subject_kind = 'turn' AND subject_id = $run;
            """;
        command.Parameters.AddWithValue("$run", runId);
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false)) return null;
        var status = reader.GetString(0);
        var text = status == "succeeded" && !reader.IsDBNull(1) ? reader.GetString(1) : null;
        return new TurnSummarySnapshot(text, status);
    }

    /// <summary>
    /// Never re-sends a paid call left in flight by a crash (running -> interrupted).
    /// Pending rows never dispatched (never started) stay runnable if recent; stale ones
    /// expire with a named code. Returns the surviving pending rows to enqueue.
    /// </summary>
    public async Task<IReadOnlyList<InsightJobKey>> RecoverOnStartupAsync(
        TimeSpan pendingMaxAge, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        using var transaction = connection.BeginTransaction(deferred: false);
        var now = DateTimeOffset.UtcNow;
        await using (var failRunning = connection.CreateCommand())
        {
            failRunning.Transaction = transaction;
            failRunning.CommandText = """
                UPDATE agent_ai_summaries
                SET status = 'failed', failure_code = $code, updated_at_utc = $now
                WHERE status = 'running';
                """;
            failRunning.Parameters.AddWithValue("$code", InterruptedCode);
            failRunning.Parameters.AddWithValue("$now", Timestamp(now));
            await failRunning.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await using (var failOldPending = connection.CreateCommand())
        {
            failOldPending.Transaction = transaction;
            failOldPending.CommandText = """
                UPDATE agent_ai_summaries
                SET status = 'failed', failure_code = $code, updated_at_utc = $now
                WHERE status = 'pending' AND created_at_utc < $cutoff;
                """;
            failOldPending.Parameters.AddWithValue("$code", ExpiredCode);
            failOldPending.Parameters.AddWithValue("$now", Timestamp(now));
            failOldPending.Parameters.AddWithValue("$cutoff", Timestamp(now - pendingMaxAge));
            await failOldPending.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        var pending = new List<InsightJobKey>();
        await using (var read = connection.CreateCommand())
        {
            read.Transaction = transaction;
            read.CommandText = """
                SELECT subject_kind, subject_id, run_id, session_id FROM agent_ai_summaries
                WHERE status = 'pending' ORDER BY created_at_utc ASC LIMIT 64;
                """;
            await using var reader = await read.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
                pending.Add(new InsightJobKey(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3)));
        }

        transaction.Commit();
        return pending;
    }

    private static string Timestamp(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
}
