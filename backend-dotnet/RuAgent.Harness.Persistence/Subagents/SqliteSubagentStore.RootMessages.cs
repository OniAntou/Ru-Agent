using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Core.Subagents;
using RuAgent.Protocol.Subagents;

namespace RuAgent.Harness.Persistence.Subagents;

public sealed partial class SqliteSubagentStore
{
    /// <summary>
    /// Queue a message from a live child to the lead/root inbox of its chat. Messages are
    /// keyed by the chat session (not one root run) so a later root in the same chat receives
    /// them at its next step boundary; nothing here ever starts a run. Durable and idempotent
    /// by message id.
    /// </summary>
    public async Task AppendRootMessageAsync(RunId senderRootRunId, string senderAgentId, string senderName,
        string messageId, string message, CancellationToken ct)
    {
        ValidateMessage(messageId, senderAgentId, senderName, message);
        var bytes = EncodeMessage(message);
        await using var connection = await Options.OpenConnectionAsync(ct).ConfigureAwait(false);
        using var transaction = connection.BeginTransaction(deferred: false);
        var sender = await ReadLatestAttemptAsync(connection, transaction, senderRootRunId, senderAgentId, ct).ConfigureAwait(false)
            ?? throw new HarnessStoreException("subagent_not_found");
        var senderRoot = await HarnessSqliteQueries.GetRunAsync(connection, transaction, senderRootRunId, ct).ConfigureAwait(false)
            ?? throw new HarnessStoreException("subagent_not_found");
        if (sender.Agent.Canceled || senderRoot.State == HarnessRunState.Cancelled
            || sender.Run.State != HarnessRunState.Running)
            throw new HarnessStoreException("subagent_root_inactive");
        if (await FamilyCanceledAsync(connection, transaction, senderRootRunId, ct).ConfigureAwait(false))
            throw new HarnessStoreException("subagent_root_inactive");
        var sessionId = senderRoot.SessionId.Value;
        var payloadId = MessagePayloadId("root:" + sessionId, messageId);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$session", sessionId);
        command.Parameters.AddWithValue("$message", messageId);
        command.CommandText = "SELECT p.run_id FROM agent_subagent_root_messages m JOIN agent_payloads p ON p.payload_id=m.payload_id WHERE m.session_id=$session AND m.message_id=$message";
        if (await command.ExecuteScalarAsync(ct).ConfigureAwait(false) is string existingRun)
        {
            var existing = await Payloads.ReadForModelAsync(connection, transaction, new RunId(existingRun), payloadId, ct).ConfigureAwait(false);
            if (!existing.Plaintext.Span.SequenceEqual(bytes)) throw new HarnessStoreException("idempotency_conflict");
            return;
        }
        command.CommandText = "SELECT count(*) FROM agent_subagent_root_messages WHERE session_id=$session AND consumed_run_id IS NULL";
        if ((long)(await command.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L) >= 64)
            throw new HarnessStoreException("subagent_message_queue_full");
        command.CommandText = "SELECT COALESCE(sum(length(p.protected_content)),0) FROM agent_subagent_root_messages m JOIN agent_payloads p ON p.payload_id=m.payload_id WHERE m.session_id=$session AND m.consumed_run_id IS NULL";
        if ((long)(await command.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L) + bytes.Length > 1024 * 1024)
            throw new HarnessStoreException("subagent_message_queue_full");
        var payload = new HarnessPayloadIntent(payloadId, HarnessPayloadKind.UserPrompt,
            HarnessPayloadAudience.AuthenticatedClient | HarnessPayloadAudience.ModelContext,
            HarnessPayloadEncoding.Utf8Text, Math.Max(bytes.Length, 1), bytes);
        await Payloads.InsertAsync(connection, transaction, sender.Run.RunId, [payload], [], 1, DateTimeOffset.UtcNow, ct).ConfigureAwait(false);
        command.CommandText = """
            INSERT INTO agent_subagent_root_messages(session_id,message_id,sender_agent_id,sender_name,payload_id,created_at_utc)
            VALUES($session,$message,$sender,$sender_name,$payload,$now)
            """;
        command.Parameters.AddWithValue("$sender", senderAgentId);
        command.Parameters.AddWithValue("$sender_name", senderName);
        command.Parameters.AddWithValue("$payload", payloadId.Value);
        command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUniversalTime().ToString("O"));
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        await transaction.CommitAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Queue a message from a live child to a sibling or detached child in the same chat.
    /// The target keeps its creating root's family and policy; a terminal target resumes via
    /// the existing continuation attempt path and an exhausted target fails fast. The sender
    /// is stored with the message so the target sees attributed untrusted data.
    /// </summary>
    public async Task AppendFromAgentAsync(RunId senderRootRunId, string senderAgentId, string senderName,
        RunId targetRootRunId, string targetAgentId, string messageId, string message, CancellationToken ct)
    {
        ValidateMessage(messageId, targetAgentId, senderName, message);
        if (!SubagentContractValidator.IsValidId(senderAgentId)) throw new HarnessStoreException("subagent_message_invalid");
        var bytes = EncodeMessage(message);
        await using var connection = await Options.OpenConnectionAsync(ct).ConfigureAwait(false);
        using var transaction = connection.BeginTransaction(deferred: false);
        var sender = await ReadLatestAttemptAsync(connection, transaction, senderRootRunId, senderAgentId, ct).ConfigureAwait(false)
            ?? throw new HarnessStoreException("subagent_not_found");
        var senderRoot = await HarnessSqliteQueries.GetRunAsync(connection, transaction, senderRootRunId, ct).ConfigureAwait(false)
            ?? throw new HarnessStoreException("subagent_not_found");
        if (sender.Agent.Canceled || senderRoot.State == HarnessRunState.Cancelled
            || sender.Run.State != HarnessRunState.Running)
            throw new HarnessStoreException("subagent_root_inactive");
        if (await FamilyCanceledAsync(connection, transaction, senderRootRunId, ct).ConfigureAwait(false))
            throw new HarnessStoreException("subagent_root_inactive");
        var target = await ReadLatestAttemptAsync(connection, transaction, targetRootRunId, targetAgentId, ct).ConfigureAwait(false)
            ?? throw new HarnessStoreException("subagent_not_found");
        var targetRoot = await HarnessSqliteQueries.GetRunAsync(connection, transaction, targetRootRunId, ct).ConfigureAwait(false)
            ?? throw new HarnessStoreException("subagent_not_found");
        // Same chat only: a child can never message across chats/families.
        if (senderRoot.SessionId != targetRoot.SessionId) throw new HarnessStoreException("subagent_not_found");
        if (target.Agent.Canceled || targetRoot.State == HarnessRunState.Cancelled)
            throw new HarnessStoreException("subagent_canceled");
        if (await FamilyCanceledAsync(connection, transaction, targetRootRunId, ct).ConfigureAwait(false))
            throw new HarnessStoreException("subagent_canceled");
        var payloadId = MessagePayloadId(targetAgentId, messageId);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$agent", targetAgentId);
        command.Parameters.AddWithValue("$message", messageId);
        command.CommandText = "SELECT p.run_id FROM agent_subagent_messages m JOIN agent_payloads p ON p.payload_id=m.payload_id WHERE m.agent_id=$agent AND m.message_id=$message";
        if (await command.ExecuteScalarAsync(ct).ConfigureAwait(false) is string existingRun)
        {
            var existing = await Payloads.ReadForModelAsync(connection, transaction, new RunId(existingRun), payloadId, ct).ConfigureAwait(false);
            if (!existing.Plaintext.Span.SequenceEqual(bytes)) throw new HarnessStoreException("idempotency_conflict");
            return;
        }
        if (IsAttemptLimitExhausted(target)) throw new HarnessStoreException("subagent_attempt_limit");
        command.CommandText = "SELECT count(*) FROM agent_subagent_messages WHERE agent_id=$agent AND consumed_run_id IS NULL";
        if ((long)(await command.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L) >= 64)
            throw new HarnessStoreException("subagent_message_queue_full");
        command.CommandText = "SELECT COALESCE(sum(length(p.protected_content)),0) FROM agent_subagent_messages m JOIN agent_payloads p ON p.payload_id=m.payload_id WHERE m.agent_id=$agent AND m.consumed_run_id IS NULL";
        if ((long)(await command.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L) + bytes.Length > 1024 * 1024)
            throw new HarnessStoreException("subagent_message_queue_full");
        var payload = new HarnessPayloadIntent(payloadId, HarnessPayloadKind.UserPrompt,
            HarnessPayloadAudience.AuthenticatedClient | HarnessPayloadAudience.ModelContext,
            HarnessPayloadEncoding.Utf8Text, Math.Max(bytes.Length, 1), bytes);
        await Payloads.InsertAsync(connection, transaction, target.Run.RunId, [payload], [], 1, DateTimeOffset.UtcNow, ct).ConfigureAwait(false);
        command.CommandText = """
            INSERT INTO agent_subagent_messages(agent_id,message_id,payload_id) VALUES($agent,$message,$payload);
            INSERT INTO agent_subagent_message_senders(agent_id,message_id,sender_agent_id,sender_name) VALUES($agent,$message,$sender,$sender_name);
            """;
        command.Parameters.AddWithValue("$payload", payloadId.Value);
        command.Parameters.AddWithValue("$sender", senderAgentId);
        command.Parameters.AddWithValue("$sender_name", senderName);
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        await transaction.CommitAsync(ct).ConfigureAwait(false);
    }

    internal static async Task<int> CountPendingRootMessagesAsync(SqliteConnection connection, SqliteTransaction? transaction,
        SessionId sessionId, CancellationToken ct)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT count(*) FROM agent_subagent_root_messages WHERE session_id=$session AND consumed_run_id IS NULL";
        command.Parameters.AddWithValue("$session", sessionId.Value);
        return checked((int)(long)(await command.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L));
    }

    /// <summary>Resolve each wait token (agent id or name) to the canonical visible agent id.</summary>
    internal static async Task<IReadOnlyList<string>> ResolveVisibleAgentIdsAsync(SqliteConnection connection,
        SqliteTransaction? transaction, RunId root, IReadOnlyList<string> tokens, CancellationToken ct)
    {
        var resolved = new List<string>(tokens.Count);
        foreach (var token in tokens)
        {
            var record = await FindVisibleAsync(connection, transaction, root, token, ct).ConfigureAwait(false)
                ?? throw new HarnessStoreException("subagent_not_found");
            if (resolved.Contains(record.AgentId, StringComparer.Ordinal))
                throw new HarnessStoreException("subagent_arguments_invalid");
            resolved.Add(record.AgentId);
        }
        return resolved.AsReadOnly();
    }

    private static async Task<bool> FamilyCanceledAsync(SqliteConnection connection, SqliteTransaction transaction, RunId root, CancellationToken ct)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT canceled FROM agent_subagent_families WHERE root_run_id=$root";
        command.Parameters.AddWithValue("$root", root.Value);
        return (long)(await command.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 1L) != 0L;
    }

    private static void ValidateMessage(string messageId, string agentId, string senderName, string message)
    {
        if (!SubagentContractValidator.IsValidId(messageId) || !SubagentContractValidator.IsValidId(agentId)
            || !SubagentNames.IsValid(senderName) || string.IsNullOrWhiteSpace(message)
            || message.Length > SubagentLimits.MaxTaskCharacters)
            throw new HarnessStoreException("subagent_message_invalid");
    }

    private static byte[] EncodeMessage(string message)
    {
        try { return new UTF8Encoding(false, true).GetBytes(message); }
        catch (EncoderFallbackException) { throw new HarnessStoreException("subagent_message_invalid"); }
    }
}
