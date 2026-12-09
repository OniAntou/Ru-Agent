namespace RuAgent.Harness.Persistence;

public static partial class HarnessSqliteSchema
{
    /// <summary>
    /// Schema v45: model fallback runs (ADR 0066). One row per root run the Host created as the
    /// fallback of a failed root run: the run it continues, its place in the chain, the code that
    /// ended the earlier run, and the models still left to try. A run has at most one fallback,
    /// so two clients asking at once get the same run. Both ends cascade with their runs.
    /// </summary>
    private const string ModelFallbackMigration = """
        CREATE TABLE IF NOT EXISTS agent_run_model_fallbacks (
            run_id TEXT PRIMARY KEY REFERENCES agent_runs(run_id) ON DELETE CASCADE,
            fallback_of_run_id TEXT NOT NULL UNIQUE REFERENCES agent_runs(run_id) ON DELETE CASCADE,
            hop INTEGER NOT NULL CHECK(hop BETWEEN 1 AND 2),
            source_code TEXT NOT NULL CHECK(length(source_code) BETWEEN 1 AND 64),
            remaining_json TEXT NOT NULL CHECK(length(remaining_json) BETWEEN 2 AND 4096)
        );
        SELECT 1;
        """;
}
