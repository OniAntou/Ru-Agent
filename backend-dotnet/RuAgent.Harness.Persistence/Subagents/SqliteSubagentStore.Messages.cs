using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Core.Subagents;
using RuAgent.Protocol.Subagents;

namespace RuAgent.Harness.Persistence.Subagents;

public sealed record SubagentMessage(string MessageId, string Content, string? ContinuationErrorCode = null,
    string? SenderAgentId = null, string? SenderName = null);

public sealed partial class SqliteSubagentStore
{
    /// <summary>
    /// True when the latest attempt already ended and used the last allowed attempt, so a
    /// follow-up could never be scheduled. A still-running attempt keeps accepting messages
    /// because it may read them at a step boundary.
    /// </summary>
    public static bool IsAttemptLimitExhausted(SubagentAttempt attempt) =>
        attempt.Run.State.IsTerminal() && attempt.AttemptNumber >= SubagentLimits.MaxAttempts;

    public async Task<bool> IsAttemptLimitExhaustedAsync(RunId rootRunId, string agentId, CancellationToken ct)
    {
        var attempt = await GetLatestAttemptAsync(rootRunId, agentId, ct).ConfigureAwait(false);
        return attempt is not null && IsAttemptLimitExhausted(attempt);
    }

    public async Task<bool> HasUnscheduledMessagesAsync(RunId root, string agentId, CancellationToken ct)
    {
        await using var connection = await Options.OpenConnectionAsync(ct).ConfigureAwait(false);
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT EXISTS(SELECT 1 FROM agent_subagent_messages m JOIN agent_subagents s ON s.agent_id=m.agent_id
            WHERE s.root_run_id=$root AND s.agent_id=$agent AND m.consumed_run_id IS NULL AND m.continuation_run_id IS NULL AND m.continuation_error_code IS NULL)
            """;
        command.Parameters.AddWithValue("$root", root.Value);
        command.Parameters.AddWithValue("$agent", agentId);
        return (long)(await command.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L) != 0;
    }

    public Task AppendMessageAsync(RunId rootRunId, string agentId, string messageId, string message, CancellationToken ct) =>
        AppendMessageAsync(rootRunId, rootRunId, agentId, messageId, message, ct);

    /// <summary>
    /// Queue a follow-up from a later root of the same session to a detached child. The
    /// message is admitted under the caller, but the child keeps its creating root's
    /// family, policy and internal session; a caller cannot widen what the child may do.
    /// </summary>
    public async Task AppendMessageAsync(RunId callerRootId, RunId creatorRootId, string agentId,
        string messageId, string message, CancellationToken ct)
    {
        if (!SubagentContractValidator.IsValidId(messageId) || !SubagentContractValidator.IsValidId(agentId)
            || string.IsNullOrWhiteSpace(message)
            || message.Length > SubagentLimits.MaxTaskCharacters) throw new HarnessStoreException("subagent_message_invalid");
        byte[] bytes;
        try { bytes = new UTF8Encoding(false, true).GetBytes(message); }
        catch (EncoderFallbackException) { throw new HarnessStoreException("subagent_message_invalid"); }
        await using var connection = await Options.OpenConnectionAsync(ct).ConfigureAwait(false);
        using var transaction = connection.BeginTransaction(deferred: false);
        var attempt = await ReadLatestAttemptAsync(connection, transaction, creatorRootId, agentId, ct).ConfigureAwait(false)
            ?? throw new HarnessStoreException("subagent_not_found");
        var caller = await HarnessSqliteQueries.GetRunAsync(connection, transaction, callerRootId, ct).ConfigureAwait(false);
        var creator = await HarnessSqliteQueries.GetRunAsync(connection, transaction, creatorRootId, ct).ConfigureAwait(false);
        // A detached child keeps accepting follow-ups after its creating root ends normally;
        // an attached child, a cancelled family or a caller that already ended does not.
        // A detached child survives its creating root's normal end, so the user may follow it up
        // through that ended root (the chat's usual post-task state). A terminal later root is
        // never a valid caller, and an attached child cannot outlive its root.
        if (caller is null || attempt.Agent.Canceled
            || creator is null || creator.State == HarnessRunState.Cancelled
            || creator.State.IsTerminal() && !attempt.Agent.Detached
            || caller.State.IsTerminal() && (callerRootId != creatorRootId || !attempt.Agent.Detached))
            throw new HarnessStoreException("subagent_root_inactive");
        using (var visible = connection.CreateCommand())
        {
            visible.Transaction = transaction;
            visible.CommandText = $"SELECT EXISTS(SELECT 1 FROM agent_subagents s WHERE s.agent_id=$agent AND {VisibleToRoot})";
            visible.Parameters.AddWithValue("$root", callerRootId.Value);
            visible.Parameters.AddWithValue("$agent", agentId);
            if ((long)(await visible.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L) == 0L)
                throw new HarnessStoreException("subagent_not_found");
        }
        using (var family = connection.CreateCommand())
        {
            family.Transaction = transaction;
            family.CommandText = "SELECT canceled FROM agent_subagent_families WHERE root_run_id=$root";
            family.Parameters.AddWithValue("$root", creatorRootId.Value);
            if ((long)(await family.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 1L) != 0L)
                throw new HarnessStoreException("subagent_root_inactive");
        }
        var payloadId = MessagePayloadId(agentId, messageId);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$agent", agentId);
        command.Parameters.AddWithValue("$message", messageId);
        command.CommandText = "SELECT p.run_id FROM agent_subagent_messages m JOIN agent_payloads p ON p.payload_id=m.payload_id WHERE m.agent_id=$agent AND m.message_id=$message";
        if (await command.ExecuteScalarAsync(ct).ConfigureAwait(false) is string existingRun)
        {
            var existing = await Payloads.ReadForModelAsync(connection, transaction, new RunId(existingRun), payloadId, ct).ConfigureAwait(false);
            if (!existing.Plaintext.Span.SequenceEqual(bytes)) throw new HarnessStoreException("idempotency_conflict");
            return;
        }
        // The latest attempt was read inside this immediate transaction, so a concurrent
        // terminal transition cannot slip between the exhaustion check and the insert. A
        // message accepted while the final attempt was still running stays queued; if that
        // attempt ends before reading it, the continuation coordinator records the named
        // failure and the read model exposes it.
        if (IsAttemptLimitExhausted(attempt)) throw new HarnessStoreException("subagent_attempt_limit");
        command.CommandText = "SELECT count(*) FROM agent_subagent_messages WHERE agent_id=$agent AND consumed_run_id IS NULL";
        if ((long)(await command.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L) >= 64)
            throw new HarnessStoreException("subagent_message_queue_full");
        command.CommandText = "SELECT COALESCE(sum(length(p.protected_content)),0) FROM agent_subagent_messages m JOIN agent_payloads p ON p.payload_id=m.payload_id WHERE m.agent_id=$agent AND m.consumed_run_id IS NULL";
        if ((long)(await command.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L) + bytes.Length > 1024 * 1024)
            throw new HarnessStoreException("subagent_message_queue_full");
        var payload = new HarnessPayloadIntent(payloadId, HarnessPayloadKind.UserPrompt,
            HarnessPayloadAudience.AuthenticatedClient | HarnessPayloadAudience.ModelContext,
            HarnessPayloadEncoding.Utf8Text, Math.Max(bytes.Length, 1), bytes);
        await Payloads.InsertAsync(connection, transaction, attempt.Run.RunId, [payload], [], 1, DateTimeOffset.UtcNow, ct).ConfigureAwait(false);
        command.CommandText = "INSERT INTO agent_subagent_messages(agent_id,message_id,payload_id) VALUES($agent,$message,$payload)";
        command.Parameters.AddWithValue("$payload", payloadId.Value);
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        await transaction.CommitAsync(ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<SubagentMessage>> ReadPendingMessagesAsync(RunId rootRunId, string agentId, CancellationToken ct)
    {
        await using var connection = await Options.OpenConnectionAsync(ct).ConfigureAwait(false);
        using var transaction = connection.BeginTransaction(deferred: true);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT m.message_id,p.run_id,p.payload_id,m.continuation_error_code,ms.sender_agent_id,ms.sender_name FROM agent_subagent_messages m
            JOIN agent_subagents s ON s.agent_id=m.agent_id JOIN agent_payloads p ON p.payload_id=m.payload_id
            LEFT JOIN agent_subagent_message_senders ms ON ms.agent_id=m.agent_id AND ms.message_id=m.message_id
            WHERE s.root_run_id=$root AND m.agent_id=$agent AND m.consumed_run_id IS NULL ORDER BY p.created_at_utc,m.message_id LIMIT 64
            """;
        command.Parameters.AddWithValue("$root", rootRunId.Value);
        command.Parameters.AddWithValue("$agent", agentId);
        var references = new List<(string Message, RunId Run, PayloadId Payload, string? Error, string? SenderAgentId, string? SenderName)>();
        using (var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false))
            while (await reader.ReadAsync(ct).ConfigureAwait(false)) references.Add((reader.GetString(0), new(reader.GetString(1)), new(reader.GetString(2)), reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4), reader.IsDBNull(5) ? null : reader.GetString(5)));
        var messages = new List<SubagentMessage>();
        foreach (var reference in references)
        {
            var content = await Payloads.ReadForModelAsync(connection, transaction, reference.Run, reference.Payload, ct).ConfigureAwait(false);
            messages.Add(new(reference.Message, Encoding.UTF8.GetString(content.Plaintext.Span), reference.Error, reference.SenderAgentId, reference.SenderName));
        }
        return messages.AsReadOnly();
    }

    /// <summary>
    /// Bounded follow-up counts for one child: pending messages can still be delivered or
    /// scheduled, unread messages are bound to an attempt that ended before reading them
    /// (and are no longer pending), and failed messages carry a permanent continuation error
    /// code. The three counts are disjoint.
    /// </summary>
    public async Task<SubagentMessageStatus> GetMessageStatusAsync(RunId rootRunId, string agentId, CancellationToken ct)
    {
        await using var connection = await Options.OpenConnectionAsync(ct).ConfigureAwait(false);
        return await ReadMessageStatusAsync(connection, null, rootRunId, agentId, ct).ConfigureAwait(false);
    }

    internal static async Task<SubagentMessageStatus> ReadMessageStatusAsync(SqliteConnection connection, SqliteTransaction? transaction,
        RunId rootRunId, string agentId, CancellationToken ct)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$root", rootRunId.Value);
        command.Parameters.AddWithValue("$agent", agentId);
        command.Parameters.AddWithValue("$completed", (int)HarnessRunState.Completed);
        command.Parameters.AddWithValue("$failed", (int)HarnessRunState.Failed);
        command.Parameters.AddWithValue("$cancelled", (int)HarnessRunState.Cancelled);
        command.Parameters.AddWithValue("$interrupted", (int)HarnessRunState.Interrupted);
        command.CommandText = """
            SELECT
                COALESCE(SUM(CASE WHEN m.consumed_run_id IS NULL AND m.continuation_error_code IS NULL
                    AND NOT EXISTS(SELECT 1 FROM agent_runs r WHERE r.run_id=m.continuation_run_id
                        AND r.state IN ($completed,$failed,$cancelled,$interrupted)) THEN 1 ELSE 0 END), 0),
                COALESCE(SUM(CASE WHEN m.consumed_run_id IS NULL AND m.continuation_error_code IS NULL
                    AND m.continuation_run_id IS NOT NULL
                    AND EXISTS(SELECT 1 FROM agent_runs r WHERE r.run_id=m.continuation_run_id
                        AND r.state IN ($completed,$failed,$cancelled,$interrupted)) THEN 1 ELSE 0 END), 0),
                COALESCE(SUM(CASE WHEN m.consumed_run_id IS NULL AND m.continuation_error_code IS NOT NULL THEN 1 ELSE 0 END), 0)
            FROM agent_subagent_messages m JOIN agent_subagents s ON s.agent_id=m.agent_id
            WHERE s.root_run_id=$root AND s.agent_id=$agent
            """;
        int pending, unread, failed;
        using (var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(ct).ConfigureAwait(false)) return SubagentMessageStatus.Empty;
            pending = checked((int)reader.GetInt64(0));
            unread = checked((int)reader.GetInt64(1));
            failed = checked((int)reader.GetInt64(2));
        }
        if (failed == 0) return new(pending, unread, failed);
        using var failure = connection.CreateCommand();
        failure.Transaction = transaction;
        failure.Parameters.AddWithValue("$root", rootRunId.Value);
        failure.Parameters.AddWithValue("$agent", agentId);
        failure.CommandText = """
            SELECT m.continuation_error_code FROM agent_subagent_messages m
            JOIN agent_subagents s ON s.agent_id=m.agent_id
            JOIN agent_payloads p ON p.payload_id=m.payload_id
            WHERE s.root_run_id=$root AND s.agent_id=$agent AND m.consumed_run_id IS NULL AND m.continuation_error_code IS NOT NULL
            ORDER BY p.created_at_utc DESC, m.message_id DESC LIMIT 1
            """;
        var code = await failure.ExecuteScalarAsync(ct).ConfigureAwait(false) as string;
        return new(pending, unread, failed, code);
    }

    private static PayloadId MessagePayloadId(string agent, string message) => new("payload_" +
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(agent + ":" + message)))[..32].ToLowerInvariant());
}
