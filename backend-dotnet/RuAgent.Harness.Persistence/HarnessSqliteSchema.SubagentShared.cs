namespace RuAgent.Harness.Persistence;

public static partial class HarnessSqliteSchema
{
    /// <summary>
    /// Schema v49: level-2 shared-workspace children. A row marks a coding child that works
    /// directly in its creating root's workspace under the live policy instead of a private
    /// copy. Cascades with the child; a marker table keeps the migration replay-safe.
    /// </summary>
    private const string SubagentSharedWorkspaceMigration = """
        CREATE TABLE IF NOT EXISTS agent_subagent_shared (
            agent_id TEXT PRIMARY KEY REFERENCES agent_subagents(agent_id) ON DELETE CASCADE
        );
        SELECT 1;
        """;
}
