using System.Globalization;
using Microsoft.Data.Sqlite;
using RuAgent.Harness.Persistence;

namespace RuBackend.Harness.Insights;

public sealed record TitleJobKey(string SessionId, string RunId);

/// <summary>
/// SQLite state for at-most-once AI session-title jobs (ADR 0076). Kept outside
/// <c>IHarnessEventStore</c> so a post-run model call never races run-version CAS or
/// creates durable step events that replay would turn into Thinking rows or prose.
/// </summary>
public sealed class AgentAiTitleStore(HarnessSqliteOptions options)
{
    public const string InterruptedCode = "ai_title_interrupted";
    public const string ExpiredCode = "ai_title_expired";

    private readonly HarnessSqliteOptions _options = options ?? throw new ArgumentNullException(nameof(options));

    private async Task<SqliteConnection> OpenAsync(CancellationToken ct)
    {
        var health = await HarnessSqliteSchema.EnsureInitializedAsync(_options, ct).ConfigureAwait(false);
        if (!health.IsAvailable)
            throw new HarnessStoreException(health.ErrorCode ?? "harness_store_unavailable");
        return await _options.OpenConnectionAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Inserts the pending title job for a completed root run in one write transaction.
    /// At most one job exists per session while its title is still prompt/default-derived;
    /// once inserted (even if it later fails) a later turn never retries the paid call.
    /// Returns the new job, or null when none was admitted.
    /// </summary>
    public async Task<TitleJobKey?> EnsureTitleJobAsync(
        string runId, string sessionId, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        using var transaction = connection.BeginTransaction(deferred: false);
        string? titleSource;
        await using (var read = connection.CreateCommand())
        {
            read.Transaction = transaction;
            read.CommandText = "SELECT title_source FROM business_sessions WHERE session_id = $session;";
            read.Parameters.AddWithValue("$session", sessionId);
            titleSource = await read.ExecuteScalarAsync(ct).ConfigureAwait(false) as string;
        }

        if (titleSource is not ("default" or "prompt"))
        {
            transaction.Commit();
            return null;
        }

        await using var insert = connection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText = """
            INSERT OR IGNORE INTO agent_ai_summaries
                (subject_kind, subject_id, run_id, session_id, status, created_at_utc, updated_at_utc)
            VALUES ('session_title', $id, $run, $session, 'pending', $now, $now);
            """;

        insert.Parameters.AddWithValue("$id", sessionId);
        insert.Parameters.AddWithValue("$run", runId);
        insert.Parameters.AddWithValue("$session", sessionId);
        insert.Parameters.AddWithValue("$now", Timestamp(DateTimeOffset.UtcNow));
        var inserted = await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false) > 0;
        transaction.Commit();
        return inserted ? new TitleJobKey(sessionId, runId) : null;
    }

    public async Task<bool> TryClaimAsync(TitleJobKey key, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE agent_ai_summaries SET status = 'running', updated_at_utc = $now
            WHERE subject_kind = 'session_title' AND subject_id = $id AND status = 'pending';
            """;
        command.Parameters.AddWithValue("$id", key.SessionId);
        command.Parameters.AddWithValue("$now", Timestamp(DateTimeOffset.UtcNow));
        return await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false) == 1;
    }

    public async Task CompleteAsync(
        TitleJobKey key, string? text, string? failureCode, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE agent_ai_summaries SET status = $status, text = $text, failure_code = $code, updated_at_utc = $now
            WHERE subject_kind = 'session_title' AND subject_id = $id;
            """;
        command.Parameters.AddWithValue("$status", text is not null ? "succeeded" : "failed");
        command.Parameters.AddWithValue("$text", text is null ? DBNull.Value : text);
        command.Parameters.AddWithValue("$code",
            text is null ? failureCode ?? "ai_title_failed" : DBNull.Value);
        command.Parameters.AddWithValue("$now", Timestamp(DateTimeOffset.UtcNow));
        command.Parameters.AddWithValue("$id", key.SessionId);
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Never re-sends a paid call left in flight by a crash (running -> interrupted).
    /// Pending rows never dispatched (never started) stay runnable if recent; stale ones
    /// expire with a named code. Returns the surviving pending title jobs to enqueue.
    /// </summary>
    public async Task<IReadOnlyList<TitleJobKey>> RecoverOnStartupAsync(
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
                WHERE subject_kind = 'session_title' AND status = 'running';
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
                WHERE subject_kind = 'session_title' AND status = 'pending' AND created_at_utc < $cutoff;
                """;
            failOldPending.Parameters.AddWithValue("$code", ExpiredCode);
            failOldPending.Parameters.AddWithValue("$now", Timestamp(now));
            failOldPending.Parameters.AddWithValue("$cutoff", Timestamp(now - pendingMaxAge));
            await failOldPending.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        var pending = new List<TitleJobKey>();
        await using (var read = connection.CreateCommand())
        {
            read.Transaction = transaction;
            read.CommandText = """
                SELECT session_id, run_id FROM agent_ai_summaries
                WHERE subject_kind = 'session_title' AND status = 'pending'
                ORDER BY created_at_utc ASC LIMIT 64;
                """;
            await using var reader = await read.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
                pending.Add(new TitleJobKey(reader.GetString(0), reader.GetString(1)));
        }

        transaction.Commit();
        return pending;
    }

    private static string Timestamp(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
}
