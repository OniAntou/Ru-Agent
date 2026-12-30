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

    /// <summary>
    /// Schema v54: the configured chain grew from two fallbacks to four (ADR 0066), so a
    /// fallback row's hop can be 1 to 4 and the remaining-chain JSON holds up to four entries.
    /// SQLite cannot alter a CHECK constraint, so the table is rebuilt; foreign keys are
    /// disabled for the whole migration batch and the existing rows are copied unchanged.
    /// </summary>
    private const string ModelFallbackFourFallbacksMigration = """
        CREATE TABLE agent_run_model_fallbacks_v54 (
            run_id TEXT PRIMARY KEY REFERENCES agent_runs(run_id) ON DELETE CASCADE,
            fallback_of_run_id TEXT NOT NULL UNIQUE REFERENCES agent_runs(run_id) ON DELETE CASCADE,
            hop INTEGER NOT NULL CHECK(hop BETWEEN 1 AND 4),
            source_code TEXT NOT NULL CHECK(length(source_code) BETWEEN 1 AND 64),
            remaining_json TEXT NOT NULL CHECK(length(remaining_json) BETWEEN 2 AND 16384)
        );
        INSERT INTO agent_run_model_fallbacks_v54(run_id,fallback_of_run_id,hop,source_code,remaining_json)
            SELECT run_id,fallback_of_run_id,hop,source_code,remaining_json FROM agent_run_model_fallbacks;
        DROP TABLE agent_run_model_fallbacks;
        ALTER TABLE agent_run_model_fallbacks_v54 RENAME TO agent_run_model_fallbacks;
        SELECT 1;
        """;
}
