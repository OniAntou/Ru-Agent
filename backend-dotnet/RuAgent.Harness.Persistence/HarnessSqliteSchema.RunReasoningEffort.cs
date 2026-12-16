namespace RuAgent.Harness.Persistence;

public static partial class HarnessSqliteSchema
{
    /// <summary>
    /// Schema v47: the reasoning effort's name a run was pinned with ("high", "default"),
    /// one row per pinned run that recorded one. The pin's request options already carry the
    /// effort's wire form; the name is what a reader shows. A side table rather than a pin
    /// column, so the migration stays replay-safe. Pins made before v47 have no row.
    /// </summary>
    private const string RunReasoningEffortMigration = """
        CREATE TABLE IF NOT EXISTS agent_run_reasoning_efforts (
            run_id TEXT PRIMARY KEY REFERENCES agent_runs(run_id) ON DELETE CASCADE,
            reasoning_effort TEXT NOT NULL CHECK(length(reasoning_effort) BETWEEN 1 AND 32)
        );
        SELECT 1;
        """;
}
