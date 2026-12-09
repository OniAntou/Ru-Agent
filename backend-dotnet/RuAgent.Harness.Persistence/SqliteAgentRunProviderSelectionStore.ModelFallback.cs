using RuAgent.Harness.Core;

namespace RuAgent.Harness.Persistence;

public sealed partial class SqliteAgentRunProviderSelectionStore
{
    /// <summary>What makes <paramref name="runId"/> a model fallback run (ADR 0066), or null.</summary>
    public async Task<RunModelFallback?> GetModelFallbackAsync(RunId runId, CancellationToken ct)
    {
        await using var connection = await options.OpenConnectionAsync(ct).ConfigureAwait(false);
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT fallback_of_run_id, hop, source_code, remaining_json
            FROM agent_run_model_fallbacks WHERE run_id = $run
            """;
        command.Parameters.AddWithValue("$run", runId.Value);
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false)) return null;
        try
        {
            return new RunModelFallback(new RunId(reader.GetString(0)), reader.GetInt32(1), reader.GetString(2),
                RunModelFallback.DeserializeRemaining(reader.GetString(3)));
        }
        catch (ArgumentException error)
        {
            throw new HarnessStoreException("model_fallback_invalid", error);
        }
    }

    /// <summary>The run created as the fallback of <paramref name="fallbackOf"/>, or null.</summary>
    public async Task<RunId?> GetModelFallbackRunAsync(RunId fallbackOf, CancellationToken ct)
    {
        await using var connection = await options.OpenConnectionAsync(ct).ConfigureAwait(false);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT run_id FROM agent_run_model_fallbacks WHERE fallback_of_run_id = $of";
        command.Parameters.AddWithValue("$of", fallbackOf.Value);
        return await command.ExecuteScalarAsync(ct).ConfigureAwait(false) is string runId ? new RunId(runId) : null;
    }

    /// <summary>The fallback records of those of <paramref name="runIds"/> that are fallback runs.</summary>
    public async Task<IReadOnlyDictionary<RunId, RunModelFallback>> GetModelFallbacksAsync(
        IReadOnlyCollection<RunId> runIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(runIds);
        if (runIds.Count > MaximumBatchRunIds) throw new ArgumentOutOfRangeException(nameof(runIds));
        var result = new Dictionary<RunId, RunModelFallback>();
        if (runIds.Count == 0) return result;
        var ids = runIds.Distinct().ToArray();
        await using var connection = await options.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        var parameters = ids.Select((_, index) => $"$run_{index}").ToArray();
        command.CommandText = $"""
            SELECT run_id, fallback_of_run_id, hop, source_code, remaining_json
            FROM agent_run_model_fallbacks WHERE run_id IN ({string.Join(", ", parameters)})
            """;
        for (var index = 0; index < ids.Length; index++)
            command.Parameters.AddWithValue(parameters[index], ids[index].Value);
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            try
            {
                result.Add(new RunId(reader.GetString(0)), new RunModelFallback(new RunId(reader.GetString(1)),
                    reader.GetInt32(2), reader.GetString(3), RunModelFallback.DeserializeRemaining(reader.GetString(4))));
            }
            catch (ArgumentException error)
            {
                throw new HarnessStoreException("model_fallback_invalid", error);
            }
        }

        return result;
    }
}
