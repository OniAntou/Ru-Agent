using Microsoft.Data.Sqlite;
using RuAgent.Harness.Core;
using RuAgent.Protocol.Subagents;

namespace RuAgent.Harness.Persistence.Subagents;

/// <summary>
/// The pin the user chose for a child's next attempt and the effort it was resolved with.
/// The selection is already resolved against a signed-in provider; it carries no secret.
/// </summary>
public sealed record SubagentModelOverride(AgentRunProviderSelection Selection, string ReasoningEffort, DateTimeOffset RequestedAt);

public sealed partial class SqliteSubagentStore
{
    private const int MaxReasoningEffortLength = AgentRunProviderSelection.MaxReasoningEffortLength;

    /// <summary>
    /// Records the pin the next attempt of <paramref name="agentId"/> starts with, replacing
    /// an earlier choice. A running attempt keeps its own pin. A cancelled child, or one with
    /// no attempt left, cannot use a new model, so the choice is refused with a named code.
    /// </summary>
    public async Task SetModelOverrideAsync(RunId rootRunId, string agentId, AgentRunProviderSelection selection,
        string reasoningEffort, DateTimeOffset requestedAt, CancellationToken ct)
    {
        if (!SubagentContractValidator.IsValidId(agentId) || string.IsNullOrWhiteSpace(reasoningEffort)
            || reasoningEffort.Length > MaxReasoningEffortLength)
            throw new HarnessStoreException("invalid_subagent_arguments");
        // The effort's name travels on the selection, as on any pin (schema v47).
        selection = SqliteAgentRunProviderSelectionStore.ValidateNewPin(selection with { ReasoningEffort = reasoningEffort });
        await using var connection = await Options.OpenConnectionAsync(ct).ConfigureAwait(false);
        using var transaction = connection.BeginTransaction(deferred: false);
        await RequireOverridableAsync(connection, transaction, rootRunId, agentId, ct).ConfigureAwait(false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            INSERT INTO agent_subagent_model_overrides(agent_id,{SqliteAgentRunProviderSelectionStore.SelectionColumns},
                reasoning_effort,requested_at_utc)
            VALUES($agent,$backend,$alias,$protocol,$base_uri,$model,$account,$request_options_json,$maximum_output_tokens,
                $model_label,$calling_mode,$context_window_tokens,$context_window_source,$context_window_version,
                $output_token_reserve,$effort,$requested)
            ON CONFLICT(agent_id) DO UPDATE SET backend=excluded.backend,alias=excluded.alias,protocol=excluded.protocol,
                base_uri=excluded.base_uri,model=excluded.model,account=excluded.account,
                request_options_json=excluded.request_options_json,maximum_output_tokens=excluded.maximum_output_tokens,
                model_label=excluded.model_label,calling_mode=excluded.calling_mode,
                context_window_tokens=excluded.context_window_tokens,context_window_source=excluded.context_window_source,
                context_window_version=excluded.context_window_version,output_token_reserve=excluded.output_token_reserve,
                reasoning_effort=excluded.reasoning_effort,requested_at_utc=excluded.requested_at_utc
            """;
        command.Parameters.AddWithValue("$agent", agentId);
        command.Parameters.AddWithValue("$backend", selection.Backend);
        command.Parameters.AddWithValue("$alias", selection.Alias);
        command.Parameters.AddWithValue("$protocol", selection.Protocol);
        command.Parameters.AddWithValue("$base_uri", selection.BaseUri);
        command.Parameters.AddWithValue("$model", selection.Model);
        command.Parameters.AddWithValue("$account", (object?)selection.Account ?? DBNull.Value);
        command.Parameters.AddWithValue("$request_options_json", selection.RequestOptionsJson);
        command.Parameters.AddWithValue("$maximum_output_tokens", (object?)selection.MaximumOutputTokens ?? DBNull.Value);
        command.Parameters.AddWithValue("$model_label", selection.ModelLabel!);
        command.Parameters.AddWithValue("$calling_mode", selection.CallingMode!);
        command.Parameters.AddWithValue("$context_window_tokens", (object?)selection.ContextWindowTokens ?? DBNull.Value);
        command.Parameters.AddWithValue("$context_window_source", selection.ContextWindowSource);
        command.Parameters.AddWithValue("$context_window_version", selection.ContextWindowVersion);
        command.Parameters.AddWithValue("$output_token_reserve", selection.OutputTokenReserve);
        command.Parameters.AddWithValue("$effort", selection.ReasoningEffort);
        command.Parameters.AddWithValue("$requested", requestedAt.ToUniversalTime().ToString("O"));
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        await transaction.CommitAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Drops a pending choice, so the next attempt keeps the previous attempt's pin.</summary>
    public async Task ClearModelOverrideAsync(RunId rootRunId, string agentId, CancellationToken ct)
    {
        if (!SubagentContractValidator.IsValidId(agentId)) throw new HarnessStoreException("invalid_subagent_arguments");
        await using var connection = await Options.OpenConnectionAsync(ct).ConfigureAwait(false);
        using var transaction = connection.BeginTransaction(deferred: false);
        await RequireAgentOfRootAsync(connection, transaction, rootRunId, agentId, ct).ConfigureAwait(false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "DELETE FROM agent_subagent_model_overrides WHERE agent_id=$agent";
        command.Parameters.AddWithValue("$agent", agentId);
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        await transaction.CommitAsync(ct).ConfigureAwait(false);
    }

    /// <summary>The pending choice for one child, read inside the caller's transaction.</summary>
    internal static async Task<SubagentModelOverride?> ReadModelOverrideAsync(SqliteConnection connection,
        SqliteTransaction? transaction, string agentId, CancellationToken ct)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            SELECT {SqliteAgentRunProviderSelectionStore.SelectionColumns},reasoning_effort,requested_at_utc
            FROM agent_subagent_model_overrides WHERE agent_id=$agent
            """;
        command.Parameters.AddWithValue("$agent", agentId);
        using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false)) return null;
        var state = SqliteAgentRunProviderSelectionStore.ReadSelectionState(reader);
        if (state.Selection is not { ReasoningEffort: { } effort } || reader.IsDBNull(15))
            throw new HarnessStoreException("provider_selection_invalid");
        return new(state.Selection, effort, HarnessSqliteMapper.ParseUtc(reader.GetString(15)));
    }

    /// <summary>
    /// Pins <paramref name="target"/> with the child's pending choice and consumes it, in the
    /// transaction that creates the attempt; false when there is none.
    /// </summary>
    private static async Task<bool> ApplyModelOverrideAsync(SqliteConnection connection, SqliteTransaction transaction,
        string agentId, RunId target, CancellationToken ct)
    {
        if (await ReadModelOverrideAsync(connection, transaction, agentId, ct).ConfigureAwait(false) is null) return false;
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            UPDATE agent_run_provider_selections
            SET ({SqliteAgentRunProviderSelectionStore.SelectionColumns})
              = (SELECT {SqliteAgentRunProviderSelectionStore.SelectionColumns}
                 FROM agent_subagent_model_overrides WHERE agent_id=$agent)
            WHERE run_id=$target AND backend IS NULL
            """;
        command.Parameters.AddWithValue("$agent", agentId);
        command.Parameters.AddWithValue("$target", target.Value);
        if (await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false) != 1)
            throw new HarnessStoreException("subagent_model_pin_conflict");
        command.CommandText = """
            INSERT INTO agent_run_reasoning_efforts(run_id,reasoning_effort)
            SELECT $target,reasoning_effort FROM agent_subagent_model_overrides WHERE agent_id=$agent
            """;
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        command.CommandText = "DELETE FROM agent_subagent_model_overrides WHERE agent_id=$agent";
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        return true;
    }

    private static async Task RequireOverridableAsync(SqliteConnection connection, SqliteTransaction transaction,
        RunId rootRunId, string agentId, CancellationToken ct)
    {
        var canceled = await RequireAgentOfRootAsync(connection, transaction, rootRunId, agentId, ct).ConfigureAwait(false);
        if (canceled) throw new HarnessStoreException("subagent_canceled");
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$agent", agentId);
        // The same rule as a continuation: once the root ends, only a detached child of a
        // root that was not cancelled can run again.
        var root = await HarnessSqliteQueries.GetRunAsync(connection, transaction, rootRunId, ct).ConfigureAwait(false)
            ?? throw new HarnessStoreException("subagent_root_not_found");
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM agent_subagent_detached WHERE agent_id=$agent)";
        var detached = (long)(await command.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L) != 0;
        if (root.State.IsTerminal() && (!detached || root.State == HarnessRunState.Cancelled))
            throw new HarnessStoreException("subagent_root_inactive");
        command.CommandText = "SELECT count(*) FROM agent_subagent_attempts WHERE agent_id=$agent";
        if ((long)(await command.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L) >= SubagentLimits.MaxAttempts)
            throw new HarnessStoreException("subagent_attempt_limit");
    }

    /// <summary>Whether the child or its family was cancelled; <c>subagent_not_found</c> unless the root created it.</summary>
    private static async Task<bool> RequireAgentOfRootAsync(SqliteConnection connection, SqliteTransaction transaction,
        RunId rootRunId, string agentId, CancellationToken ct)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT s.canceled, COALESCE(f.canceled,1) FROM agent_subagents s
            LEFT JOIN agent_subagent_families f ON f.root_run_id=s.root_run_id
            WHERE s.agent_id=$agent AND s.root_run_id=$root
            """;
        command.Parameters.AddWithValue("$agent", agentId);
        command.Parameters.AddWithValue("$root", rootRunId.Value);
        using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false)) throw new HarnessStoreException("subagent_not_found");
        return reader.GetInt64(0) != 0 || reader.GetInt64(1) != 0;
    }
}
