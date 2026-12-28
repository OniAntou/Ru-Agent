namespace RuAgent.Harness.Persistence;

public static partial class HarnessSqliteSchema
{
    /// <summary>
    /// Schema v51: level-2 collaboration identity and messaging. Names and sender attribution
    /// live in side tables so the migration replays safely over hand-downgraded fixtures
    /// (ALTER TABLE ADD COLUMN is not replay-safe). Names are unique per chat session and
    /// immutable; root messages are keyed by chat session so a later root receives them
    /// without any turn being auto-started.
    /// </summary>
    private const string SubagentIdentityInboxMigration = """
        CREATE TABLE IF NOT EXISTS agent_subagent_names (
            agent_id TEXT PRIMARY KEY REFERENCES agent_subagents(agent_id) ON DELETE CASCADE,
            session_id TEXT NOT NULL,
            name TEXT NOT NULL CHECK(length(name) BETWEEN 1 AND 32),
            UNIQUE(session_id, name)
        );
        CREATE TABLE IF NOT EXISTS agent_subagent_root_messages (
            session_id TEXT NOT NULL,
            message_id TEXT NOT NULL,
            sender_agent_id TEXT NOT NULL REFERENCES agent_subagents(agent_id) ON DELETE CASCADE,
            sender_name TEXT NOT NULL CHECK(length(sender_name) BETWEEN 1 AND 32),
            payload_id TEXT NOT NULL REFERENCES agent_payloads(payload_id) ON DELETE CASCADE,
            consumed_run_id TEXT NULL REFERENCES agent_runs(run_id) ON DELETE CASCADE,
            created_at_utc TEXT NOT NULL,
            PRIMARY KEY(session_id, message_id)
        );
        CREATE INDEX IF NOT EXISTS ix_agent_subagent_root_messages_pending
            ON agent_subagent_root_messages(session_id, created_at_utc) WHERE consumed_run_id IS NULL;
        CREATE INDEX IF NOT EXISTS ix_agent_subagent_root_messages_payload
            ON agent_subagent_root_messages(payload_id);
        CREATE INDEX IF NOT EXISTS ix_agent_subagent_root_messages_sender
            ON agent_subagent_root_messages(sender_agent_id);
        CREATE TABLE IF NOT EXISTS agent_subagent_message_senders (
            agent_id TEXT NOT NULL,
            message_id TEXT NOT NULL,
            sender_agent_id TEXT NOT NULL REFERENCES agent_subagents(agent_id) ON DELETE CASCADE,
            sender_name TEXT NOT NULL CHECK(length(sender_name) BETWEEN 1 AND 32),
            PRIMARY KEY(agent_id, message_id),
            FOREIGN KEY(agent_id, message_id) REFERENCES agent_subagent_messages(agent_id, message_id) ON DELETE CASCADE
        );
        CREATE INDEX IF NOT EXISTS ix_agent_subagent_message_senders_sender
            ON agent_subagent_message_senders(sender_agent_id);
        SELECT 1;
        """;
}
