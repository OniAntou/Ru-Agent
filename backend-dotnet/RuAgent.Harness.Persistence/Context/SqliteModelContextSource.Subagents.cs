using Microsoft.Data.Sqlite;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Context;
using RuAgent.Harness.Core.Prompting;

namespace RuAgent.Harness.Persistence.Context;

public sealed partial class SqliteModelContextSource
{
    public async Task<ModelContextSourceSnapshot> LoadForSubagentContinuationAsync(RunId runId, CancellationToken ct,
        bool allowIncompleteTail = false)
    {
        var snapshot = await LoadAsync(runId, ct).ConfigureAwait(false);
        if (!allowIncompleteTail)
        {
            ValidateClosedSubagentHistory(snapshot.SessionBase.Concat(snapshot.RunLocal)
                .Where(entry => entry.SourceId != SessionWorkState.ContextSourceId).ToArray());
        }
        return snapshot;
    }

    private async Task<IReadOnlyList<string>> InheritSubagentContextAsync(SqliteConnection connection,
        SqliteTransaction transaction, RunId runId, List<ModelContextEntry> sessionBase, CancellationToken ct)
    {
        // A subagent is always continuable, so its attempt chain has no depth ceiling. Walk
        // the predecessor links once and load each earlier attempt's own entries instead of
        // recursively rebuilding the whole chain for every attempt (which was both quadratic
        // and capped at the old three-attempt lifetime).
        var current = await HarnessSqliteQueries.GetRunAsync(connection, transaction, runId, ct).ConfigureAwait(false);
        RunId? previousId;
        int currentAttempt;
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.Parameters.AddWithValue("$run", runId.Value);
            command.CommandText = """
                SELECT own.attempt_number,previous.run_id FROM agent_subagent_attempts own
                LEFT JOIN agent_subagent_attempts previous ON previous.agent_id=own.agent_id
                    AND previous.attempt_number=own.attempt_number-1 WHERE own.run_id=$run
                """;
            using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (!await reader.ReadAsync(ct).ConfigureAwait(false) || reader.GetInt32(0) == 1) return [];
            currentAttempt = reader.GetInt32(0);
            previousId = reader.IsDBNull(1) ? null : new(reader.GetString(1));
        }
        if (current is null) throw new HarnessStoreException("subagent_context_predecessor_invalid");
        if (currentAttempt > 1 && previousId is null) throw new HarnessStoreException("subagent_context_predecessor_missing");
        var chain = new List<AgentRun>();
        var successor = current;
        var expectedAttempt = currentAttempt;
        while (previousId is not null)
        {
            var previous = await HarnessSqliteQueries.GetRunAsync(connection, transaction, previousId.Value, ct).ConfigureAwait(false);
            if (previous is null || previous.State is not (HarnessRunState.Completed or HarnessRunState.Failed
                    or HarnessRunState.Interrupted or HarnessRunState.Cancelled)
                || successor.SessionId != previous.SessionId || successor.WorkspaceId != previous.WorkspaceId
                || successor.PolicySnapshotSha256 != previous.PolicySnapshotSha256 || successor.Preset != previous.Preset
                || successor.PermissionProfileVersion != previous.PermissionProfileVersion)
                throw new HarnessStoreException("subagent_context_predecessor_invalid");
            chain.Add(previous);
            successor = previous;
            expectedAttempt--;
            if (expectedAttempt <= 1) break;
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.Parameters.AddWithValue("$run", previous.RunId.Value);
            command.CommandText = "SELECT attempt_number, " +
                "(SELECT previous.run_id FROM agent_subagent_attempts previous WHERE previous.agent_id=own.agent_id " +
                "AND previous.attempt_number=own.attempt_number-1) FROM agent_subagent_attempts own WHERE own.run_id=$run";
            using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (!await reader.ReadAsync(ct).ConfigureAwait(false)) throw new HarnessStoreException("subagent_context_predecessor_missing");
            if (reader.GetInt32(0) != expectedAttempt) throw new HarnessStoreException("subagent_context_predecessor_missing");
            if (reader.IsDBNull(1)) throw new HarnessStoreException("subagent_context_predecessor_missing");
            previousId = new(reader.GetString(1));
        }
        chain.Reverse();
        var inherited = new List<ModelContextEntry>();
        var observedPaths = new List<string>();
        foreach (var previous in chain)
        {
            var source = await LoadAsync(previous.RunId, ct, inheritSubagentContext: false).ConfigureAwait(false);
            observedPaths.AddRange(source.ObservedFilePaths);
            // Work state is session-wide and is appended freshly below. Inheriting
            // its old snapshot as well would duplicate the reserved context identity.
            inherited.AddRange(source.SessionBase.Concat(source.RunLocal)
                .Where(entry => entry.SourceId != SessionWorkState.ContextSourceId
                    && !IsRecoveryOrRepetitionNote(entry)));
            // A cancelled or interrupted attempt can end between an assistant step and its tool
            // results. The child is still continuable: keep the longest closed prefix instead of
            // replaying an incomplete call/result pair to the next attempt.
            if (previous.State is HarnessRunState.Interrupted or HarnessRunState.Cancelled)
                inherited = TrimIncompleteTail(inherited.ToArray()).ToList();
            ValidateClosedSubagentHistory(inherited);
        }
        if (sessionBase.Count != 0) throw new HarnessStoreException("subagent_context_base_conflict");
        for (var index = 0; index < inherited.Count; index++)
        {
            var entry = inherited[index];
            long sequence = index + 1;
            sessionBase.Add(entry.Kind switch
            {
                ModelContextEntryKind.Text => ModelContextEntry.Text(entry.SourceId, sequence, entry.Role, entry.Content!),
                ModelContextEntryKind.AssistantStep => ModelContextEntry.Assistant(entry.SourceId, sequence, entry.AssistantStep!),
                ModelContextEntryKind.ToolResult => ModelContextEntry.ToolResult(entry.SourceId, sequence, entry.ToolReceipt!,
                    entry.Content!),
                ModelContextEntryKind.Summary => ModelContextEntry.Summary(entry.SourceId, sequence, entry.Content!, entry.SummaryRanges!),
                _ => throw new HarnessStoreException("subagent_context_entry_invalid"),
            });
        }
        return observedPaths;
    }

    // A predecessor attempt's recovery/repetition notes speak for its own spent budget; the new
    // attempt starts with a fresh one, as NativeRunContinuation.Close does for a new root run.
    private static bool IsRecoveryOrRepetitionNote(ModelContextEntry entry) =>
        entry.Kind == ModelContextEntryKind.Text
        && entry.Content is { } content
        && (content.StartsWith(AgentRecoveryNotes.NotePrefix, StringComparison.Ordinal)
            || content.StartsWith(ConsecutiveToolCallGuard.RepairNotePrefix, StringComparison.Ordinal));

    private static ModelContextEntry[] TrimIncompleteTail(ModelContextEntry[] entries)
    {
        for (var count = entries.Length; count >= 0; count--)
        {
            var prefix = entries[..count];
            try
            {
                ValidateClosedSubagentHistory(prefix);
                return prefix;
            }
            catch (HarnessStoreException)
            {
                // Try a shorter prefix; the open trailing tool call belongs to the ended attempt.
            }
        }
        return [];
    }

    private static void ValidateClosedSubagentHistory(IReadOnlyList<ModelContextEntry> entries)
    {
        var pending = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (entry.Kind == ModelContextEntryKind.ToolResult)
            {
                if (!pending.Remove(entry.ToolReceipt!.ProviderCallId!))
                    throw new HarnessStoreException("subagent_continuation_history_incomplete");
                continue;
            }
            if (pending.Count != 0) throw new HarnessStoreException("subagent_continuation_history_incomplete");
            if (entry.Kind == ModelContextEntryKind.AssistantStep)
                foreach (var call in entry.AssistantStep!.ToolCalls) pending.Add(call.ProviderCallId);
        }
        if (pending.Count != 0) throw new HarnessStoreException("subagent_continuation_history_incomplete");
    }
}
