namespace RuAgent.Harness.Persistence;

public static partial class HarnessSqliteSchema
{
    /// <summary>
    /// Schema v50: level-2 shared task board for delegated work. Tasks are session-scoped
    /// coordination metadata, not execution authority or verification evidence. Every row is a
    /// current snapshot with a monotonic revision; deleted tasks retain a tombstone.
    /// </summary>
    private const string SubagentTaskBoardMigration = """
        CREATE TABLE IF NOT EXISTS agent_subagent_tasks (
            session_id TEXT NOT NULL REFERENCES business_sessions(session_id) ON DELETE CASCADE,
            task_id TEXT NOT NULL,
            task_number INTEGER NOT NULL CHECK(task_number>0),
            revision INTEGER NOT NULL CHECK(revision>=1),
            subject TEXT NOT NULL CHECK(length(subject) BETWEEN 1 AND 200),
            description TEXT NOT NULL CHECK(length(description)<=16384),
            status INTEGER NOT NULL CHECK(status IN (0,1,2,3)),
            owner_agent_id TEXT NULL,
            owner_root_run_id TEXT NULL,
            owner_name TEXT NULL,
            blocked_by_json TEXT NOT NULL CHECK(length(blocked_by_json)<=4096),
            write_scopes_json TEXT NOT NULL CHECK(length(write_scopes_json)<=65536),
            required_access INTEGER NOT NULL DEFAULT 0 CHECK(required_access IN (0,1)),
            created_by_agent_id TEXT NULL,
            created_by_root_run_id TEXT NULL,
            client_key TEXT NULL,
            request_hash TEXT NULL CHECK(request_hash IS NULL OR length(request_hash)=64),
            created_at_utc TEXT NOT NULL,
            updated_at_utc TEXT NOT NULL,
            completed_at_utc TEXT NULL,
            PRIMARY KEY(session_id, task_id),
            UNIQUE(session_id, task_number)
        );
        CREATE INDEX IF NOT EXISTS ix_agent_subagent_tasks_session
            ON agent_subagent_tasks(session_id, status, task_number);
        CREATE UNIQUE INDEX IF NOT EXISTS ux_agent_subagent_tasks_client_key
            ON agent_subagent_tasks(session_id, client_key) WHERE client_key IS NOT NULL;
        SELECT 1;
        """;
}
