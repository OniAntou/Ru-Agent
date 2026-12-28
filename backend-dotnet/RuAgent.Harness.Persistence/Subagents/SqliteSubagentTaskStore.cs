using System.Text.Json;
using Microsoft.Data.Sqlite;
using RuAgent.Harness.Core;
using RuAgent.Protocol.Subagents;

namespace RuAgent.Harness.Persistence.Subagents;

/// <summary>
/// Durable shared task board for delegated work (schema v50). Session-scoped coordination
/// metadata with CAS revisions and a validated dependency DAG; it never grants execution
/// authority, approval, or verification evidence.
/// </summary>
public sealed class SqliteSubagentTaskStore(HarnessSqliteOptions options)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<SubagentTaskRecord> CreateAsync(string sessionId, SubagentTaskActor actor, string subject,
        string description, IReadOnlyList<string>? blockedBy, IReadOnlyList<string>? writeScopes,
        SubagentTaskAccess? requiredAccess, string? idempotencyKey, DateTimeOffset now, CancellationToken ct)
    {
        try
        {
            ValidateActor(sessionId, actor);
            if (!IsValidSessionId(sessionId)) throw new SubagentTaskException("subagent_task_arguments_invalid");
            var cleanSubject = ValidateSubject(subject);
            var cleanDescription = ValidateDescription(description);
            var dependencies = SubagentTaskRules.NormalizeDependencies(blockedBy);
            var scopes = SubagentTaskRules.NormalizeWriteScopes(writeScopes);
            var access = requiredAccess ?? (scopes.Count > 0 ? SubagentTaskAccess.WorkspaceWrite : SubagentTaskAccess.Any);
            if (!Enum.IsDefined(access)) throw new SubagentTaskException("subagent_task_arguments_invalid");
            if (idempotencyKey is { Length: > SubagentTaskLimits.MaxIdempotencyKeyChars } || idempotencyKey is { Length: 0 })
                throw new SubagentTaskException("subagent_task_arguments_invalid");
            if (idempotencyKey is not null && !idempotencyKey.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or ':'))
                throw new SubagentTaskException("subagent_task_arguments_invalid");
            if (!string.Equals(actor.SessionId, sessionId, StringComparison.Ordinal))
                throw new SubagentTaskException("subagent_task_arguments_invalid");
            var requestHash = SubagentTaskRules.RequestHash(cleanSubject, cleanDescription, dependencies, scopes, access);
            await using var connection = await options.OpenConnectionAsync(ct).ConfigureAwait(false);
            using var transaction = connection.BeginTransaction(deferred: false);
            if (idempotencyKey is not null)
            {
                using var replay = connection.CreateCommand();
                replay.Transaction = transaction;
                replay.CommandText = $"SELECT {Columns} FROM agent_subagent_tasks WHERE session_id=$session AND client_key=$key";
                replay.Parameters.AddWithValue("$session", sessionId);
                replay.Parameters.AddWithValue("$key", idempotencyKey);
                using var reader = await replay.ExecuteReaderAsync(ct).ConfigureAwait(false);
                if (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    var existing = Read(reader);
                    var existingHash = await ReadRequestHashAsync(connection, transaction, sessionId, existing.TaskId, ct).ConfigureAwait(false);
                    if (!string.Equals(existingHash, requestHash, StringComparison.Ordinal))
                        throw new SubagentTaskException("idempotency_conflict");
                    await transaction.CommitAsync(ct).ConfigureAwait(false);
                    return existing;
                }
            }
            var active = await ListActiveAsync(connection, transaction, sessionId, ct).ConfigureAwait(false);
            if (active.Count >= SubagentTaskLimits.MaxTasksPerSession)
                throw new SubagentTaskException("subagent_task_limit");
            using (var next = connection.CreateCommand())
            {
                next.Transaction = transaction;
                next.CommandText = "SELECT COALESCE(MAX(task_number),0)+1 FROM agent_subagent_tasks WHERE session_id=$session";
                next.Parameters.AddWithValue("$session", sessionId);
                var number = (long)(await next.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 1L);
                if (number <= 0 || number > int.MaxValue) throw new SubagentTaskException("subagent_task_limit");
                var taskId = "task-" + number.ToString(System.Globalization.CultureInfo.InvariantCulture);
                SubagentTaskRules.ValidateGraph(active, taskId, dependencies);
                using var insert = connection.CreateCommand();
                insert.Transaction = transaction;
                insert.CommandText = """
                    INSERT INTO agent_subagent_tasks(session_id,task_id,task_number,revision,subject,description,status,
                        blocked_by_json,write_scopes_json,required_access,created_by_agent_id,created_by_root_run_id,
                        client_key,request_hash,created_at_utc,updated_at_utc)
                    VALUES($session,$task,$number,1,$subject,$description,0,$blocked,$scopes,$access,$creator,$creatorRoot,$key,$hash,$now,$now)
                    """;
                insert.Parameters.AddWithValue("$session", sessionId);
                insert.Parameters.AddWithValue("$task", taskId);
                insert.Parameters.AddWithValue("$number", number);
                insert.Parameters.AddWithValue("$subject", cleanSubject);
                insert.Parameters.AddWithValue("$description", cleanDescription);
                insert.Parameters.AddWithValue("$blocked", JsonSerializer.Serialize(dependencies, JsonOptions));
                insert.Parameters.AddWithValue("$scopes", JsonSerializer.Serialize(scopes, JsonOptions));
                insert.Parameters.AddWithValue("$access", (int)access);
                insert.Parameters.AddWithValue("$creator", actor.AgentId);
                insert.Parameters.AddWithValue("$creatorRoot", actor.RootRunId);
                insert.Parameters.AddWithValue("$key", (object?)idempotencyKey ?? DBNull.Value);
                insert.Parameters.AddWithValue("$hash", requestHash);
                insert.Parameters.AddWithValue("$now", now.ToUniversalTime().ToString("O"));
                await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                await transaction.CommitAsync(ct).ConfigureAwait(false);
                return new SubagentTaskRecord(sessionId, taskId, number, 1, cleanSubject, cleanDescription,
                    SubagentTaskStatus.Pending, null, null, null, dependencies, scopes, access, actor.AgentId,
                    actor.RootRunId, now, now, null);
            }
        }
        catch (SubagentTaskException error)
        { throw new HarnessStoreException(error.Code); }
        catch (JsonException)
        { throw new HarnessStoreException("subagent_task_arguments_invalid"); }
    }

    public async Task<SubagentTaskRecord?> GetAsync(string sessionId, string taskId, CancellationToken ct)
    {
        if (!IsValidSessionId(sessionId) || !SubagentTaskRules.IsValidTaskId(taskId)) return null;
        await using var connection = await options.OpenConnectionAsync(ct).ConfigureAwait(false);
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM agent_subagent_tasks WHERE session_id=$session AND task_id=$task";
        command.Parameters.AddWithValue("$session", sessionId);
        command.Parameters.AddWithValue("$task", taskId);
        using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await reader.ReadAsync(ct).ConfigureAwait(false) ? Read(reader) : null;
    }

    public async Task<IReadOnlyList<SubagentTaskRecord>> ListAsync(string sessionId, CancellationToken ct)
    {
        if (!IsValidSessionId(sessionId)) throw new HarnessStoreException("subagent_task_arguments_invalid");
        await using var connection = await options.OpenConnectionAsync(ct).ConfigureAwait(false);
        return await ListActiveAsync(connection, null, sessionId, ct).ConfigureAwait(false);
    }

    /// <summary>All rows of one chat including tombstones, for the read-only audit view's deleted filter.</summary>
    public async Task<IReadOnlyList<SubagentTaskRecord>> ListIncludingDeletedAsync(string sessionId, CancellationToken ct)
    {
        if (!IsValidSessionId(sessionId)) throw new HarnessStoreException("subagent_task_arguments_invalid");
        await using var connection = await options.OpenConnectionAsync(ct).ConfigureAwait(false);
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM agent_subagent_tasks WHERE session_id=$session ORDER BY task_number";
        command.Parameters.AddWithValue("$session", sessionId);
        var items = new List<SubagentTaskRecord>();
        using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false)) items.Add(Read(reader));
        return items.AsReadOnly();
    }

    public async Task<SubagentTaskRecord> UpdateAsync(string sessionId, SubagentTaskActor actor, string taskId,
        long expectedRevision, SubagentTaskAction action, string? subject = null, string? description = null,
        IReadOnlyList<string>? blockedBy = null, IReadOnlyList<string>? writeScopes = null,
        SubagentTaskOwner? owner = null, DateTimeOffset now = default, CancellationToken ct = default)
    {
        try
        {
            ValidateActor(sessionId, actor);
            if (!SubagentTaskRules.IsValidTaskId(taskId) || expectedRevision < 1 || !Enum.IsDefined(action))
                throw new SubagentTaskException("subagent_task_arguments_invalid");
            if (now == default) now = DateTimeOffset.UtcNow;
            await using var connection = await options.OpenConnectionAsync(ct).ConfigureAwait(false);
            using var transaction = connection.BeginTransaction(deferred: false);
            var current = await ReadOneAsync(connection, transaction, sessionId, taskId, ct).ConfigureAwait(false);
            if (current is null) throw new SubagentTaskException("subagent_task_not_found");
            if (current.Revision != expectedRevision) throw new SubagentTaskException("subagent_task_stale_revision");
            if (current.Status == SubagentTaskStatus.Deleted) throw new SubagentTaskException("subagent_task_deleted");
            var active = await ListActiveAsync(connection, transaction, sessionId, ct).ConfigureAwait(false);
            var isOwner = string.Equals(current.OwnerAgentId, actor.AgentId, StringComparison.Ordinal)
                && string.Equals(current.OwnerRootRunId, actor.RootRunId, StringComparison.Ordinal);
            var isLead = actor.IsRoot;
            var status = current.Status;
            var ownerId = current.OwnerAgentId;
            var ownerRoot = current.OwnerRootRunId;
            var ownerName = current.OwnerName;
            var newSubject = current.Subject;
            var newDescription = current.Description;
            var newBlockedBy = current.BlockedBy;
            var newScopes = current.WriteScopes;
            DateTimeOffset? completedAt = current.CompletedAt;
            switch (action)
            {
                case SubagentTaskAction.Claim:
                    if (status != SubagentTaskStatus.Pending) throw new SubagentTaskException("subagent_task_blocked");
                    if (ownerId is not null) throw new SubagentTaskException("subagent_task_already_claimed");
                    EnsureReady(active, current, current.BlockedBy);
                    EnsureAccess(current.RequiredAccess, actor.CanWriteWorkspace);
                    status = SubagentTaskStatus.InProgress;
                    ownerId = actor.AgentId; ownerRoot = actor.RootRunId; ownerName = actor.Name;
                    break;
                case SubagentTaskAction.Release:
                    RequireOwnerOrLead(isOwner, isLead);
                    if (status != SubagentTaskStatus.InProgress) throw new SubagentTaskException("subagent_task_invalid_transition");
                    status = SubagentTaskStatus.Pending; ownerId = null; ownerRoot = null; ownerName = null;
                    break;
                case SubagentTaskAction.Edit:
                    RequireOwnerOrLead(isOwner, isLead);
                    if (subject is null && description is null && writeScopes is null)
                        throw new SubagentTaskException("subagent_task_arguments_invalid");
                    if (subject is not null) newSubject = ValidateSubject(subject);
                    if (description is not null) newDescription = ValidateDescription(description);
                    if (writeScopes is not null) newScopes = SubagentTaskRules.NormalizeWriteScopes(writeScopes);
                    break;
                case SubagentTaskAction.SetDependencies:
                    RequireOwnerOrLead(isOwner, isLead);
                    if (status != SubagentTaskStatus.Pending) throw new SubagentTaskException("subagent_task_invalid_transition");
                    if (blockedBy is null) throw new SubagentTaskException("subagent_task_arguments_invalid");
                    newBlockedBy = SubagentTaskRules.NormalizeDependencies(blockedBy);
                    SubagentTaskRules.ValidateGraph(active, taskId, newBlockedBy);
                    break;
                case SubagentTaskAction.Complete:
                    RequireOwnerOrLead(isOwner, isLead);
                    if (status != SubagentTaskStatus.InProgress) throw new SubagentTaskException("subagent_task_invalid_transition");
                    EnsureReady(active, current, current.BlockedBy);
                    status = SubagentTaskStatus.Completed; completedAt = now;
                    break;
                case SubagentTaskAction.Reopen:
                    RequireOwnerOrLead(isOwner, isLead);
                    if (status != SubagentTaskStatus.Completed) throw new SubagentTaskException("subagent_task_invalid_transition");
                    status = SubagentTaskStatus.Pending; ownerId = null; ownerRoot = null; ownerName = null; completedAt = null;
                    break;
                case SubagentTaskAction.Reassign:
                    if (!isLead) throw new SubagentTaskException("subagent_task_lead_required");
                    if (status is not (SubagentTaskStatus.Pending or SubagentTaskStatus.InProgress))
                        throw new SubagentTaskException("subagent_task_invalid_transition");
                    if (owner is null)
                    {
                        status = SubagentTaskStatus.Pending; ownerId = null; ownerRoot = null; ownerName = null; completedAt = null;
                    }
                    else
                    {
                        if (string.IsNullOrWhiteSpace(owner.AgentId) || string.IsNullOrWhiteSpace(owner.RootRunId))
                            throw new SubagentTaskException("subagent_task_arguments_invalid");
                        EnsureReady(active, current, current.BlockedBy);
                        EnsureAccess(current.RequiredAccess, owner.CanWriteWorkspace);
                        status = SubagentTaskStatus.InProgress; ownerId = owner.AgentId; ownerRoot = owner.RootRunId; ownerName = owner.Name;
                    }
                    break;
                case SubagentTaskAction.Delete:
                    RequireOwnerOrLead(isOwner, isLead);
                    if (active.Any(task => task.TaskId != taskId && task.BlockedBy.Contains(taskId, StringComparer.Ordinal)))
                        throw new SubagentTaskException("subagent_task_has_dependents");
                    status = SubagentTaskStatus.Deleted;
                    break;
            }
            if (newSubject.Length > SubagentTaskLimits.MaxSubjectChars || newDescription.Length > SubagentTaskLimits.MaxDescriptionChars)
                throw new SubagentTaskException("subagent_task_arguments_invalid");
            var nextRevision = checked(current.Revision + 1);
            using var update = connection.CreateCommand();
            update.Transaction = transaction;
            update.CommandText = """
                UPDATE agent_subagent_tasks SET revision=$revision,subject=$subject,description=$description,status=$status,
                    owner_agent_id=$owner,owner_root_run_id=$ownerRoot,owner_name=$ownerName,blocked_by_json=$blocked,
                    write_scopes_json=$scopes,completed_at_utc=$completed,updated_at_utc=$updated
                WHERE session_id=$session AND task_id=$task AND revision=$expected
                """;
            update.Parameters.AddWithValue("$revision", nextRevision);
            update.Parameters.AddWithValue("$subject", newSubject);
            update.Parameters.AddWithValue("$description", newDescription);
            update.Parameters.AddWithValue("$status", (int)status);
            update.Parameters.AddWithValue("$owner", (object?)ownerId ?? DBNull.Value);
            update.Parameters.AddWithValue("$ownerRoot", (object?)ownerRoot ?? DBNull.Value);
            update.Parameters.AddWithValue("$ownerName", (object?)ownerName ?? DBNull.Value);
            update.Parameters.AddWithValue("$blocked", JsonSerializer.Serialize(newBlockedBy, JsonOptions));
            update.Parameters.AddWithValue("$scopes", JsonSerializer.Serialize(newScopes, JsonOptions));
            update.Parameters.AddWithValue("$completed", (object?)completedAt?.ToUniversalTime().ToString("O") ?? DBNull.Value);
            update.Parameters.AddWithValue("$updated", now.ToUniversalTime().ToString("O"));
            update.Parameters.AddWithValue("$session", sessionId);
            update.Parameters.AddWithValue("$task", taskId);
            update.Parameters.AddWithValue("$expected", expectedRevision);
            if (await update.ExecuteNonQueryAsync(ct).ConfigureAwait(false) != 1)
                throw new SubagentTaskException("subagent_task_stale_revision");
            await transaction.CommitAsync(ct).ConfigureAwait(false);
            return new SubagentTaskRecord(sessionId, taskId, current.TaskNumber, nextRevision, newSubject, newDescription,
                status, ownerId, ownerRoot, ownerName, newBlockedBy, newScopes, current.RequiredAccess,
                current.CreatedByAgentId, current.CreatedByRootRunId, current.CreatedAt, now, completedAt);
        }
        catch (SubagentTaskException error)
        { throw new HarnessStoreException(error.Code); }
        catch (JsonException)
        { throw new HarnessStoreException("subagent_task_arguments_invalid"); }
    }

    private static void ValidateActor(string sessionId, SubagentTaskActor actor)
    {
        if (string.IsNullOrWhiteSpace(actor.AgentId) || string.IsNullOrWhiteSpace(actor.RunId)
            || string.IsNullOrWhiteSpace(actor.RootRunId) || !string.Equals(actor.SessionId, sessionId, StringComparison.Ordinal))
            throw new SubagentTaskException("subagent_task_arguments_invalid");
    }

    private static bool IsValidSessionId(string sessionId) =>
        !string.IsNullOrWhiteSpace(sessionId) && sessionId.Length <= 128 && sessionId.All(c => !char.IsControl(c) && !char.IsWhiteSpace(c));

    private static string ValidateSubject(string subject)
    {
        var value = (subject ?? string.Empty).Trim();
        if (value.Length is 0 or > SubagentTaskLimits.MaxSubjectChars)
            throw new SubagentTaskException("subagent_task_arguments_invalid");
        return value;
    }

    private static string ValidateDescription(string description)
    {
        var value = (description ?? string.Empty).Trim();
        if (value.Length > SubagentTaskLimits.MaxDescriptionChars)
            throw new SubagentTaskException("subagent_task_arguments_invalid");
        return value;
    }

    private static void RequireOwnerOrLead(bool isOwner, bool isLead)
    {
        if (!isOwner && !isLead) throw new SubagentTaskException("subagent_task_unauthorized");
    }

    private static void EnsureAccess(SubagentTaskAccess required, bool canWriteWorkspace)
    {
        if (required == SubagentTaskAccess.WorkspaceWrite && !canWriteWorkspace)
            throw new SubagentTaskException("subagent_task_access_denied");
    }

    private static void EnsureReady(IReadOnlyList<SubagentTaskRecord> active, SubagentTaskRecord current, IReadOnlyList<string> blockers)
    {
        var byId = active.Where(t => t.TaskId != current.TaskId).ToDictionary(t => t.TaskId, StringComparer.Ordinal);
        foreach (var blocker in blockers)
            if (!byId.TryGetValue(blocker, out var target) || target.Status != SubagentTaskStatus.Completed)
                throw new SubagentTaskException("subagent_task_blocked");
    }

    private const string Columns = "session_id,task_id,task_number,revision,subject,description,status,"
        + "owner_agent_id,owner_root_run_id,owner_name,blocked_by_json,write_scopes_json,required_access,"
        + "created_by_agent_id,created_by_root_run_id,created_at_utc,updated_at_utc,completed_at_utc";

    private static async Task<IReadOnlyList<SubagentTaskRecord>> ListActiveAsync(SqliteConnection connection,
        SqliteTransaction? transaction, string sessionId, CancellationToken ct)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT {Columns} FROM agent_subagent_tasks WHERE session_id=$session AND status<>3 ORDER BY task_number";
        command.Parameters.AddWithValue("$session", sessionId);
        var items = new List<SubagentTaskRecord>();
        using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false)) items.Add(Read(reader));
        return items.AsReadOnly();
    }

    private static async Task<SubagentTaskRecord?> ReadOneAsync(SqliteConnection connection, SqliteTransaction transaction,
        string sessionId, string taskId, CancellationToken ct)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT {Columns} FROM agent_subagent_tasks WHERE session_id=$session AND task_id=$task";
        command.Parameters.AddWithValue("$session", sessionId);
        command.Parameters.AddWithValue("$task", taskId);
        using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await reader.ReadAsync(ct).ConfigureAwait(false) ? Read(reader) : null;
    }

    private static async Task<string?> ReadRequestHashAsync(SqliteConnection connection, SqliteTransaction transaction,
        string sessionId, string taskId, CancellationToken ct)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT request_hash FROM agent_subagent_tasks WHERE session_id=$session AND task_id=$task";
        command.Parameters.AddWithValue("$session", sessionId);
        command.Parameters.AddWithValue("$task", taskId);
        return await command.ExecuteScalarAsync(ct).ConfigureAwait(false) as string;
    }

    private static SubagentTaskRecord Read(SqliteDataReader reader)
    {
        var blockedBy = JsonSerializer.Deserialize<string[]>(reader.GetString(10), JsonOptions) ?? [];
        var scopes = JsonSerializer.Deserialize<string[]>(reader.GetString(11), JsonOptions) ?? [];
        var status = (SubagentTaskStatus)reader.GetInt32(6);
        var access = (SubagentTaskAccess)reader.GetInt32(12);
        if (!Enum.IsDefined(status) || !Enum.IsDefined(access)) throw new HarnessStoreException("subagent_task_state_invalid");
        return new(reader.GetString(0), reader.GetString(1), reader.GetInt64(2), reader.GetInt64(3), reader.GetString(4),
            reader.GetString(5), status, reader.IsDBNull(7) ? null : reader.GetString(7),
            reader.IsDBNull(8) ? null : reader.GetString(8), reader.IsDBNull(9) ? null : reader.GetString(9),
            blockedBy, scopes, access, reader.IsDBNull(13) ? null : reader.GetString(13),
            reader.IsDBNull(14) ? null : reader.GetString(14),
            DateTimeOffset.Parse(reader.GetString(15), System.Globalization.CultureInfo.InvariantCulture),
            DateTimeOffset.Parse(reader.GetString(16), System.Globalization.CultureInfo.InvariantCulture),
            reader.IsDBNull(17) ? null : DateTimeOffset.Parse(reader.GetString(17), System.Globalization.CultureInfo.InvariantCulture));
    }
}
