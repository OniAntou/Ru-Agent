using Microsoft.Data.Sqlite;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Subagents;
using RuAgent.Protocol.Subagents;

namespace RuAgent.Harness.Persistence.Subagents;

public sealed partial class SqliteSubagentSnapshotReader(HarnessSqliteOptions options, HarnessPayloadStore payloads)
{
    private HarnessSqliteOptions Options => options;
    private HarnessPayloadStore Payloads => payloads;

    public async Task<SubagentSnapshot> ReadAsync(RunId root, CancellationToken ct)
    {
        await using var connection = await Options.OpenConnectionAsync(ct).ConfigureAwait(false);
        using var transaction = connection.BeginTransaction(deferred: true);
        var parent = await RequireRootAsync(connection, transaction, root, ct).ConfigureAwait(false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$root", root.Value);
        command.CommandText = """
            SELECT s.agent_id,s.internal_session_id,s.role,s.canceled,s.invocation_id,
                EXISTS(SELECT 1 FROM agent_subagent_detached d WHERE d.agent_id=s.agent_id),
                (SELECT n.name FROM agent_subagent_names n WHERE n.agent_id=s.agent_id),
                EXISTS(SELECT 1 FROM agent_subagent_shared w WHERE w.agent_id=s.agent_id)
            FROM agent_subagents s WHERE s.root_run_id=$root ORDER BY s.agent_id
            """;
        var identities = new List<(SubagentRecord Agent, string Invocation)>();
        using (var rows = await command.ExecuteReaderAsync(ct).ConfigureAwait(false))
        {
            while (await rows.ReadAsync(ct).ConfigureAwait(false))
            {
                var role = (SubagentRole)rows.GetInt32(2);
                if (!Enum.IsDefined(role) || !SubagentContractValidator.IsValidId(rows.GetString(0))) Invalid();
                identities.Add((new(rows.GetString(0), root, new(rows.GetString(1)), role, rows.GetInt32(3) != 0, rows.GetInt64(5) != 0,
                    rows.IsDBNull(6) ? null : rows.GetString(6), rows.GetInt64(7) != 0), rows.GetString(4)));
            }
        }
        var agents = new List<SubagentSnapshotEntry>();
        foreach (var (identity, invocation) in identities)
        {
            var attempts = await ReadAttemptsAsync(connection, transaction, identity, ct).ConfigureAwait(false);
            var spawn = await ReadSpawnAsync(connection, transaction, identity, invocation, ct).ConfigureAwait(false);
            var pending = await SqliteSubagentStore.ReadModelOverrideAsync(connection, transaction, identity.AgentId, ct).ConfigureAwait(false);
            var messages = await SqliteSubagentStore.ReadMessageStatusAsync(connection, transaction, root, identity.AgentId, ct).ConfigureAwait(false);
            agents.Add(new(identity, spawn.Task,
                attempts, await ReadResultsAsync(connection, transaction, identity, ct).ConfigureAwait(false), spawn.Profile,
                pending is null ? null : new(pending.Selection.Backend, pending.Selection.Alias, pending.Selection.Model,
                    pending.Selection.Protocol, pending.ReasoningEffort, pending.RequestedAt),
                messages.IsEmpty ? null : messages));
        }
        command.CommandText = "SELECT agent_id,stage FROM agent_subagent_workspace_allocations WHERE root_run_id=$root ORDER BY agent_id";
        var preparations = new List<SubagentPreparationSnapshot>();
        var allIds = identities.Select(i => i.Agent.AgentId).ToHashSet(StringComparer.Ordinal);
        using (var rows = await command.ExecuteReaderAsync(ct).ConfigureAwait(false))
        {
            while (await rows.ReadAsync(ct).ConfigureAwait(false))
            {
                var id = rows.GetString(0);
                var stage = (SubagentWorkspaceAllocationStage)rows.GetInt32(1);
                if (!SubagentContractValidator.IsValidId(id) || !Enum.IsDefined(stage)) Invalid();
                if (allIds.Add(id)) preparations.Add(new(id, stage));
            }
        }
        command.CommandText = """
            SELECT count(*) FROM agent_internal_runs i LEFT JOIN agent_subagent_attempts a ON a.run_id=i.run_id
            LEFT JOIN agent_subagents s ON s.agent_id=a.agent_id
            WHERE i.root_run_id=$root AND (s.agent_id IS NULL OR s.root_run_id<>$root)
            """;
        var unavailable = checked((int)(long)(await command.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L));
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM agent_subagent_families WHERE root_run_id=$root AND canceled=1)";
        var canceled = (long)(await command.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L) != 0;
        return new(parent, canceled, agents.AsReadOnly(), preparations.AsReadOnly(), unavailable);
    }

    /// <summary>
    /// Detached children created by earlier roots of this chat, in the same order the run-state
    /// note lists them, with the full per-agent state (name, task, attempts, results, follow-ups).
    /// Read-only; the root remains the visibility authority through <c>agent_runs</c>.
    /// </summary>
    public async Task<IReadOnlyList<SubagentSnapshotEntry>> ReadInheritedDetachedAsync(RunId root, int offset, int limit, CancellationToken ct)
    {
        if (offset < 0 || limit is < 1 or > 100) throw new HarnessStoreException("subagent_arguments_invalid");
        await using var connection = await Options.OpenConnectionAsync(ct).ConfigureAwait(false);
        using var transaction = connection.BeginTransaction(deferred: true);
        _ = await RequireRootAsync(connection, transaction, root, ct).ConfigureAwait(false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$root", root.Value);
        command.Parameters.AddWithValue("$limit", limit);
        command.Parameters.AddWithValue("$offset", offset);
        command.CommandText = $"""
            SELECT {SqliteSubagentStore.RecordColumns},s.invocation_id FROM agent_subagents s
            JOIN agent_subagent_detached d ON d.agent_id=s.agent_id
            JOIN agent_runs owner ON owner.run_id=s.root_run_id
            JOIN agent_runs viewer ON viewer.run_id=$root
            WHERE owner.session_id=viewer.session_id AND s.root_run_id<>$root
            ORDER BY owner.created_at_utc DESC, s.agent_id LIMIT $limit OFFSET $offset
            """;
        var identities = new List<(SubagentRecord Agent, string Invocation)>();
        using (var rows = await command.ExecuteReaderAsync(ct).ConfigureAwait(false))
        {
            while (await rows.ReadAsync(ct).ConfigureAwait(false))
            {
                var agent = new SubagentRecord(rows.GetString(0), new RunId(rows.GetString(1)), new SessionId(rows.GetString(2)),
                    (SubagentRole)rows.GetInt32(3), rows.GetInt32(4) != 0, rows.GetInt64(5) != 0,
                    rows.IsDBNull(6) ? null : rows.GetString(6), rows.GetInt64(7) != 0);
                if (!Enum.IsDefined(agent.Role) || !SubagentContractValidator.IsValidId(agent.AgentId)
                    || !SubagentContractValidator.IsValidId(rows.GetString(8))) Invalid();
                identities.Add((agent, rows.GetString(8)));
            }
        }
        var agents = new List<SubagentSnapshotEntry>();
        foreach (var (identity, invocation) in identities)
        {
            var attempts = await ReadAttemptsAsync(connection, transaction, identity, ct).ConfigureAwait(false);
            var spawn = await ReadSpawnAsync(connection, transaction, identity, invocation, ct).ConfigureAwait(false);
            var pending = await SqliteSubagentStore.ReadModelOverrideAsync(connection, transaction, identity.AgentId, ct).ConfigureAwait(false);
            var messages = await SqliteSubagentStore.ReadMessageStatusAsync(connection, transaction, identity.RootRunId, identity.AgentId, ct).ConfigureAwait(false);
            agents.Add(new(identity, spawn.Task, attempts,
                await ReadResultsAsync(connection, transaction, identity, ct).ConfigureAwait(false), spawn.Profile,
                pending is null ? null : new(pending.Selection.Backend, pending.Selection.Alias, pending.Selection.Model,
                    pending.Selection.Protocol, pending.ReasoningEffort, pending.RequestedAt),
                messages.IsEmpty ? null : messages));
        }
        return agents.AsReadOnly();
    }

    /// <summary>Number of detached children from earlier roots of the same chat (agent_list total/paging).</summary>
    public async Task<int> CountInheritedDetachedAsync(RunId root, CancellationToken ct)
    {
        await using var connection = await Options.OpenConnectionAsync(ct).ConfigureAwait(false);
        using var transaction = connection.BeginTransaction(deferred: true);
        _ = await RequireRootAsync(connection, transaction, root, ct).ConfigureAwait(false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$root", root.Value);
        command.CommandText = """
            SELECT count(*) FROM agent_subagents s
            JOIN agent_subagent_detached d ON d.agent_id=s.agent_id
            JOIN agent_runs owner ON owner.run_id=s.root_run_id
            JOIN agent_runs viewer ON viewer.run_id=$root
            WHERE owner.session_id=viewer.session_id AND s.root_run_id<>$root
            """;
        return checked((int)(long)(await command.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L));
    }

    private static async Task<AgentRun> RequireRootAsync(SqliteConnection connection, SqliteTransaction transaction, RunId root, CancellationToken ct)
    {
        if (!SubagentContractValidator.IsValidId(root.Value)) throw new HarnessStoreException("subagent_arguments_invalid");
        var run = await HarnessSqliteQueries.GetRunAsync(connection, transaction, root, ct).ConfigureAwait(false)
            ?? throw new HarnessStoreException("subagent_root_not_found");
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT EXISTS(SELECT 1 FROM agent_internal_runs WHERE run_id=$root)
                OR EXISTS(SELECT 1 FROM agent_subagent_attempts WHERE run_id=$root)
                OR EXISTS(SELECT 1 FROM agent_subagents WHERE internal_session_id=$session)
                OR EXISTS(SELECT 1 FROM agent_internal_runs i JOIN agent_runs r ON r.run_id=i.run_id WHERE r.session_id=$session)
                OR EXISTS(SELECT 1 FROM agent_session_tombstones WHERE session_id=$session)
            """;
        command.Parameters.AddWithValue("$root", root.Value);
        command.Parameters.AddWithValue("$session", run.SessionId.Value);
        if ((long)(await command.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L) != 0)
            throw new HarnessStoreException("subagent_root_not_found");
        return run;
    }

    private static void Invalid() => throw new HarnessStoreException("subagent_snapshot_invalid");
}
