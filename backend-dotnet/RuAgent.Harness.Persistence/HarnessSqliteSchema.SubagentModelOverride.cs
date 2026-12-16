namespace RuAgent.Harness.Persistence;

public static partial class HarnessSqliteSchema
{
    /// <summary>
    /// Schema v46: the model and reasoning effort the user chose for one subagent's next
    /// attempt (ADR 0022 amendment, 2026-12-16). The row holds a pin already resolved
    /// against a signed-in provider, in the columns of <c>agent_run_provider_selections</c>,
    /// so the continuation copies it in the same transaction that creates the attempt and
    /// then deletes it. A running attempt keeps its own pin; at most one row per child.
    /// </summary>
    private const string SubagentModelOverrideMigration = """
        CREATE TABLE IF NOT EXISTS agent_subagent_model_overrides (
            agent_id TEXT PRIMARY KEY REFERENCES agent_subagents(agent_id) ON DELETE CASCADE,
            backend TEXT NOT NULL CHECK(length(backend) BETWEEN 1 AND 128),
            alias TEXT NOT NULL CHECK(length(alias) BETWEEN 1 AND 64),
            protocol TEXT NOT NULL CHECK(length(protocol) BETWEEN 1 AND 32),
            base_uri TEXT NOT NULL CHECK(length(base_uri) BETWEEN 1 AND 2048),
            model TEXT NOT NULL CHECK(length(model) BETWEEN 1 AND 256),
            account TEXT NULL,
            request_options_json TEXT NOT NULL CHECK(length(request_options_json) BETWEEN 2 AND 8192),
            maximum_output_tokens INTEGER NULL,
            model_label TEXT NOT NULL CHECK(length(model_label) BETWEEN 1 AND 256),
            calling_mode TEXT NOT NULL CHECK(calling_mode='native'),
            context_window_tokens INTEGER NULL,
            context_window_source TEXT NOT NULL,
            context_window_version TEXT NOT NULL,
            output_token_reserve INTEGER NOT NULL,
            reasoning_effort TEXT NOT NULL CHECK(length(reasoning_effort) BETWEEN 1 AND 32),
            requested_at_utc TEXT NOT NULL
        );
        SELECT 1;
        """;
}
