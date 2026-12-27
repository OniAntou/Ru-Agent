using Microsoft.Data.Sqlite;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Persistence;

namespace RuAgent.Harness.Persistence;

/// <summary>
/// Whether a run sits between model steps, where a message may enter its model context
/// without splitting a model step from its tool results: no model step is in flight and
/// every native call of the latest visible step has its completed receipt. Subagent inbox
/// messages and user steers (ADR 0056) are delivered only here.
/// </summary>
internal static class HarnessStepBoundary
{
    public static async Task<bool> IsAtStepBoundaryAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        HarnessPayloadStore payloads,
        RunId runId,
        CancellationToken ct,
        ModelStepId? completingStepId = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$run", runId.Value);
        // The coordinator asks this while the named step is still in flight but about to
        // commit its completion (deciding between narration and the final reply). Treat
        // exactly that step as closing; an older unmatched start still means no boundary.
        object completing = completingStepId is { } closingStep ? closingStep.Value : DBNull.Value;
        command.Parameters.AddWithValue("$completing", completing);
        // Model completion precedes tool dispatch. Both incomplete phases belong to
        // recovery, including a crash before any native call has been proposed.
        command.CommandText = """
            SELECT EXISTS(SELECT 1 FROM agent_events started WHERE started.run_id=$run AND started.kind='model.step_started'
                AND ($completing IS NULL OR started.model_step_id IS NOT $completing)
                AND NOT EXISTS(SELECT 1 FROM agent_events completed WHERE completed.run_id=$run
                    AND completed.model_step_id=started.model_step_id AND completed.kind='model.step_completed'))
                OR EXISTS(SELECT 1 FROM agent_events proposed WHERE proposed.run_id=$run AND proposed.kind='tool.proposed'
                AND NOT EXISTS(SELECT 1 FROM agent_events completed WHERE completed.run_id=$run
                    AND completed.model_step_id=proposed.model_step_id AND completed.tool_call_id=proposed.tool_call_id
                    AND completed.kind='tool.execution_completed'))
            """;
        if ((long)(await command.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L) != 0) return false;
        // Recovery can complete a step with suppressed, audit-only prose. It was
        // never dispatched or added to model history. Inspect the latest visible
        // step instead, preserving checks for earlier unproposed native calls.
        command.Parameters.AddWithValue("$modelAudience", (int)HarnessPayloadAudience.ModelContext);
        command.CommandText = """
            SELECT e.model_step_id,e.payload_id FROM agent_events e
            LEFT JOIN agent_payloads p ON p.run_id=e.run_id AND p.payload_id=e.payload_id
            WHERE e.run_id=$run AND e.kind='model.step_completed' AND e.payload_id IS NOT NULL
                AND (p.payload_id IS NULL OR (p.audience & $modelAudience) != 0)
            ORDER BY e.sequence DESC LIMIT 1
            """;
        string step;
        PayloadId payloadId;
        using (var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(ct).ConfigureAwait(false)) return true;
            if (reader.IsDBNull(0)) throw new HarnessStoreException("run_inbox_step_invalid");
            step = reader.GetString(0);
            payloadId = new(reader.GetString(1));
        }
        var payload = await payloads.ReadForModelAsync(connection, transaction, runId, payloadId, ct).ConfigureAwait(false);
        if (payload.Kind != HarnessPayloadKind.AssistantStep) return true;
        var calls = AssistantStepJsonCodec.Deserialize(payload.Plaintext).ToolCalls;
        if (calls.Count == 0) return true;
        command.Parameters.AddWithValue("$step", step);
        command.CommandText = """
            SELECT provider_call_id FROM agent_events WHERE run_id=$run AND model_step_id=$step
            AND kind='tool.execution_completed' AND provider_call_id IS NOT NULL
            """;
        var completed = new HashSet<string>(StringComparer.Ordinal);
        using (var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false))
            while (await reader.ReadAsync(ct).ConfigureAwait(false)) completed.Add(reader.GetString(0));
        return calls.All(call => completed.Contains(call.ProviderCallId));
    }
}
