namespace RuAgent.Harness.Persistence;

public static partial class HarnessSqliteSchema
{
    /// <summary>
    /// Schema v53: explicit title provenance for AI session titles (ADR 0076) and the
    /// side table holding at-most-once AI turn summaries and title jobs outside the
    /// run's optimistic event-version chain. Session deletion cascades its insight rows.
    /// </summary>
    internal const string AiInsightSchemaMigration = """
        ALTER TABLE business_sessions ADD COLUMN title_source TEXT NOT NULL DEFAULT 'default'
            CHECK(title_source IN ('default', 'prompt', 'ai', 'manual'));
        UPDATE business_sessions
        SET title_source = CASE
            WHEN title IS NULL OR title = '' OR title = 'New Session' OR title = 'Cuộc trò chuyện mới' THEN 'default'
            ELSE 'prompt'
        END;
        CREATE TABLE agent_ai_summaries (
            subject_kind TEXT NOT NULL CHECK(subject_kind IN ('turn', 'session_title')),
            subject_id TEXT NOT NULL,
            run_id TEXT NOT NULL,
            session_id TEXT NOT NULL REFERENCES business_sessions(session_id) ON DELETE CASCADE,
            status TEXT NOT NULL CHECK(status IN ('pending', 'running', 'succeeded', 'failed')),
            text TEXT NULL,
            failure_code TEXT NULL,
            created_at_utc TEXT NOT NULL,
            updated_at_utc TEXT NOT NULL,
            PRIMARY KEY (subject_kind, subject_id)
        );
        CREATE INDEX ix_agent_ai_summaries_session
            ON agent_ai_summaries(session_id, subject_kind);
        SELECT 1;
        """;
}
