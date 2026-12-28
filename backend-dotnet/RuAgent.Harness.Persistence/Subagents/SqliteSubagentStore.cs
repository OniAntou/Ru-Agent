using System.Text;
using Microsoft.Data.Sqlite;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Subagents;
using RuAgent.Protocol.Subagents;
using RuAgent.Protocol.Harness;

namespace RuAgent.Harness.Persistence.Subagents;

public sealed partial class SqliteSubagentStore(
    HarnessSqliteOptions options,
    HarnessPayloadStore payloads,
    SubagentConcurrencyOptions? concurrency = null) : ISubagentStore
{
    // Null admits every queued child; a configured cap is never below one.
    private readonly int? _maxRunnable = concurrency?.MaxRunnable is { } cap
        ? Math.Max(cap, SubagentConcurrencyOptions.Minimum)
        : null;
    private HarnessSqliteOptions Options => options;
    private HarnessPayloadStore Payloads => payloads;
    public async Task<SubagentRecord> CreateAsync(SubagentCreateCommand request, CancellationToken ct)
    {
        if (!SubagentContractValidator.IsValidId(request.AgentId) || !SubagentContractValidator.IsValidId(request.InvocationId)
            || !Enum.IsDefined(request.Role)) throw new HarnessStoreException("subagent_arguments_invalid");
        if (request.Name is not null && !SubagentNames.IsValid(request.Name)) throw new HarnessStoreException("subagent_name_invalid");
        if (SubagentNames.IsReserved(request.Name)) throw new HarnessStoreException("subagent_name_reserved");
        HarnessSqliteWriteSet.ValidateNewRun(request.ChildRun);
        if (request.ChildRun.ConversationOutbox.Count != 0) throw new HarnessStoreException("subagent_outbox_denied");
        if (request.ChildRun.Run.State != HarnessRunState.Created) throw new HarnessStoreException("subagent_attempt_not_queued");
        await using var connection = await options.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var transaction = connection.BeginTransaction(deferred: false);
        var root = await HarnessSqliteQueries.GetRunAsync(connection, transaction, request.RootRunId, ct).ConfigureAwait(false)
            ?? throw new HarnessStoreException("subagent_root_not_found");
        var hash = CreationHash(request.AgentId, request.Role, request.ChildRun.CreationIdentity.NormalizedRequestSha256);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT request_hash FROM agent_subagents WHERE root_run_id=$root AND invocation_id=$invocation";
        command.Parameters.AddWithValue("$root", root.RunId.Value);
        command.Parameters.AddWithValue("$invocation", request.InvocationId);
        var existing = await command.ExecuteScalarAsync(ct).ConfigureAwait(false);
        if (existing is string previous)
        {
            if (previous != hash) throw new HarnessStoreException("idempotency_conflict");
            command.CommandText = $"SELECT {RecordColumns} FROM agent_subagents s WHERE s.root_run_id=$root AND s.invocation_id=$invocation";
            using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await reader.ReadAsync(ct).ConfigureAwait(false);
            return Read(reader);
        }
        command.CommandText = "SELECT count(*) FROM agent_subagent_families WHERE root_run_id=$root AND canceled=1";
        var canceled = (long)(await command.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L) != 0;
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM agent_subagents WHERE internal_session_id=$session) OR EXISTS(SELECT 1 FROM agent_internal_runs i JOIN agent_runs r ON r.run_id=i.run_id WHERE r.session_id=$session)";
        command.Parameters.AddWithValue("$session", root.SessionId.Value);
        var nested = (long)(await command.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L) != 0;
        if (root.Status.State.IsTerminal() || canceled || nested || root.SessionId == request.ChildRun.Run.SessionId)
            throw new HarnessStoreException("subagent_root_inactive");
        if (root.Preset == AgentPermissionPreset.Plan && request.Role == SubagentRole.Coding
            || root.Preset != request.ChildRun.Run.Preset) throw new HarnessStoreException("subagent_role_denied");
        if (request.SharedWorkspace && (request.Role != SubagentRole.Coding || root.Preset == AgentPermissionPreset.Plan))
            throw new HarnessStoreException("subagent_workspace_denied");
        command.Parameters.AddWithValue("$agent", request.AgentId);
        if (await HarnessSqliteQueries.SessionDeletedAsync(connection, transaction, root.SessionId, ct).ConfigureAwait(false)
            || await HarnessSqliteQueries.SessionDeletedAsync(connection, transaction, request.ChildRun.Run.SessionId, ct).ConfigureAwait(false))
            throw new HarnessStoreException("session_deleted");
        if (!await HarnessSqliteQueries.WorkspaceExistsAsync(connection, transaction, request.ChildRun.Run.WorkspaceId, ct).ConfigureAwait(false))
            throw new HarnessStoreException("workspace_not_found");
        // Names are unique per chat (the creating root's session), immutable, and assigned
        // inside this immediate transaction so two concurrent spawns cannot take one name.
        string name;
        if (request.Name is { } explicitName)
        {
            command.CommandText = "SELECT EXISTS(SELECT 1 FROM agent_subagent_names WHERE session_id=$session AND name=$name)";
            command.Parameters.AddWithValue("$name", explicitName);
            var taken = (long)(await command.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L) != 0L;
            command.Parameters.RemoveAt("$name");
            if (taken) throw new HarnessStoreException("subagent_name_conflict");
            name = explicitName;
        }
        else
        {
            command.CommandText = "SELECT name FROM agent_subagent_names WHERE session_id=$session";
            var used = new HashSet<string>(StringComparer.Ordinal);
            using (var names = await command.ExecuteReaderAsync(ct).ConfigureAwait(false))
                while (await names.ReadAsync(ct).ConfigureAwait(false)) used.Add(names.GetString(0));
            var ordinal = 1;
            while (used.Contains(SubagentNames.Auto(ordinal))) ordinal++;
            name = SubagentNames.Auto(ordinal);
        }
        await InitializeInternalSessionAsync(connection, transaction, root, request.ChildRun, ct).ConfigureAwait(false);
        await HarnessSqliteWriteSet.InsertRunAsync(connection, transaction, request.ChildRun, ct).ConfigureAwait(false);
        await MarkInternalRunAsync(connection, transaction, request.ChildRun.Run.RunId, request.RootRunId, ct).ConfigureAwait(false);
        await payloads.InsertAsync(connection, transaction, request.ChildRun.Run.RunId, request.ChildRun.Payloads,
            request.ChildRun.Events, 1, request.ChildRun.Run.CreatedAt, ct).ConfigureAwait(false);
        await HarnessSqliteWriteSet.InsertEventsAsync(connection, transaction, request.ChildRun.Run.RunId, 1,
            request.ChildRun.Events, request.ChildRun.Run.CreatedAt, ct).ConfigureAwait(false);
        command.CommandText = """
            INSERT INTO agent_subagent_families(root_run_id) VALUES($root) ON CONFLICT DO NOTHING;
            INSERT INTO agent_subagent_budgets(root_run_id,window,model_steps,tool_calls)
            VALUES($root,$window,$steps,$tools) ON CONFLICT DO NOTHING;
            INSERT INTO agent_subagents(agent_id,root_run_id,internal_session_id,role,invocation_id,request_hash)
            VALUES($agent,$root,$child_session,$role,$invocation,$hash);
            INSERT INTO agent_subagent_names(agent_id,session_id,name) VALUES($agent,$session,$name);
            INSERT INTO agent_subagent_attempts(agent_id,attempt_number,run_id,created_at_utc) VALUES($agent,1,$run,$created);
            """ + (request.Detached ? "INSERT INTO agent_subagent_detached(agent_id) VALUES($agent);" : "")
                + (request.SharedWorkspace ? "INSERT INTO agent_subagent_shared(agent_id) VALUES($agent);" : "");
        command.Parameters.AddWithValue("$window", root.BudgetWindow);
        command.Parameters.AddWithValue("$steps", root.ModelStepsInWindow);
        command.Parameters.AddWithValue("$tools", root.ToolCallsInWindow);
        command.Parameters.AddWithValue("$child_session", request.ChildRun.Run.SessionId.Value);
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$role", (int)request.Role);
        command.Parameters.AddWithValue("$hash", hash);
        command.Parameters.AddWithValue("$run", request.ChildRun.Run.RunId.Value);
        command.Parameters.AddWithValue("$created", request.ChildRun.Run.CreatedAt.ToString("O"));
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        await transaction.CommitAsync(ct).ConfigureAwait(false);
        return new(request.AgentId, request.RootRunId, request.ChildRun.Run.SessionId, request.Role, false, request.Detached, name, request.SharedWorkspace);
    }

    /// <summary>True when no child in this chat session holds <paramref name="name"/> yet.</summary>
    public async Task<bool> IsNameAvailableAsync(SessionId session, string name, CancellationToken ct)
    {
        await using var connection = await Options.OpenConnectionAsync(ct).ConfigureAwait(false);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT NOT EXISTS(SELECT 1 FROM agent_subagent_names WHERE session_id=$session AND name=$name)";
        command.Parameters.AddWithValue("$session", session.Value);
        command.Parameters.AddWithValue("$name", name);
        return (long)(await command.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L) != 0L;
    }

    /// <summary>The child id holding <paramref name="name"/> in this chat session, or null.</summary>
    public async Task<string?> FindAgentIdByNameAsync(SessionId session, string name, CancellationToken ct)
    {
        await using var connection = await Options.OpenConnectionAsync(ct).ConfigureAwait(false);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT agent_id FROM agent_subagent_names WHERE session_id=$session AND name=$name";
        command.Parameters.AddWithValue("$session", session.Value);
        command.Parameters.AddWithValue("$name", name);
        return await command.ExecuteScalarAsync(ct).ConfigureAwait(false) as string;
    }

    public async Task<IReadOnlyList<SubagentRecord>> ListAsync(RunId rootRunId, CancellationToken ct)
    {
        await using var connection = await options.OpenConnectionAsync(ct).ConfigureAwait(false);
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {RecordColumns} FROM agent_subagents s WHERE s.root_run_id=$root ORDER BY s.agent_id";
        command.Parameters.AddWithValue("$root", rootRunId.Value);
        var result = new List<SubagentRecord>();
        using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false)) result.Add(Read(reader));
        return result.AsReadOnly();
    }

    public async Task<bool> IsInternalSessionAsync(SessionId sessionId, CancellationToken ct)
    {
        await using var connection = await options.OpenConnectionAsync(ct).ConfigureAwait(false);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM agent_subagents WHERE internal_session_id=$session) OR EXISTS(SELECT 1 FROM agent_internal_runs i JOIN agent_runs r ON r.run_id=i.run_id WHERE r.session_id=$session)";
        command.Parameters.AddWithValue("$session", sessionId.Value);
        return (long)(await command.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L) != 0;
    }

    public async Task CancelFamilyAsync(RunId rootRunId, CancellationToken ct)
    {
        await using var connection = await options.OpenConnectionAsync(ct).ConfigureAwait(false);
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO agent_subagent_families(root_run_id,canceled) VALUES($root,1)
            ON CONFLICT(root_run_id) DO UPDATE SET canceled=1;
            UPDATE agent_subagents SET canceled=1 WHERE root_run_id=$root;
            UPDATE agent_subagent_messages SET continuation_error_code='subagent_canceled'
            WHERE consumed_run_id IS NULL AND continuation_error_code IS NULL
              AND agent_id IN (SELECT agent_id FROM agent_subagents WHERE root_run_id=$root);
            """;
        using var transaction = connection.BeginTransaction(deferred: false);
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$root", rootRunId.Value);
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        await transaction.CommitAsync(ct).ConfigureAwait(false);
    }

    // Column order Read expects; queries alias agent_subagents as s.
    internal const string RecordColumns = "s.agent_id,s.root_run_id,s.internal_session_id,s.role,s.canceled,"
        + "EXISTS(SELECT 1 FROM agent_subagent_detached d WHERE d.agent_id=s.agent_id),"
        + "(SELECT n.name FROM agent_subagent_names n WHERE n.agent_id=s.agent_id),"
        + "EXISTS(SELECT 1 FROM agent_subagent_shared w WHERE w.agent_id=s.agent_id)";

    private static SubagentRecord Read(SqliteDataReader reader) => new(reader.GetString(0), new RunId(reader.GetString(1)),
        new SessionId(reader.GetString(2)), (SubagentRole)reader.GetInt32(3), reader.GetInt32(4) != 0, reader.GetInt64(5) != 0,
        reader.IsDBNull(6) ? null : reader.GetString(6), reader.GetInt64(7) != 0);

    private static string CreationHash(string agentId, SubagentRole role, string requestHash) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(
            agentId + ":" + role + ":" + requestHash))).ToLowerInvariant();
}
