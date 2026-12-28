using Microsoft.Data.Sqlite;

namespace RuAgent.Harness.Persistence.Subagents;

public sealed partial class SqliteSubagentStore
{
    public async Task<bool> IsSharedWorkspaceAsync(string agentId, CancellationToken ct)
    {
        await using var connection = await Options.OpenConnectionAsync(ct).ConfigureAwait(false);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM agent_subagent_shared WHERE agent_id=$agent)";
        command.Parameters.AddWithValue("$agent", agentId);
        return (long)(await command.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L) != 0;
    }
}
