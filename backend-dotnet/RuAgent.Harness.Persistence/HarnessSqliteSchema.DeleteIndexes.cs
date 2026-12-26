namespace RuAgent.Harness.Persistence;

public static partial class HarnessSqliteSchema
{
    /// <summary>
    /// Schema v48: index the child-side foreign-key columns SQLite walks when a run or
    /// session is deleted. Deleting a payload checks RESTRICT references from events,
    /// outbox and compactions, and deleting a run cascades into payloads and subagent
    /// relations. Without child indexes those checks scan the whole table per row, so a
    /// long session with thousands of events and payloads spent seconds in deletion.
    /// The existing payload context indexes are partial and cannot serve a run cascade.
    /// </summary>
    private const string DeleteForeignKeysMigration = """
        CREATE INDEX IF NOT EXISTS ix_agent_events_payload
            ON agent_events(payload_id);
        CREATE INDEX IF NOT EXISTS ix_agent_payloads_run
            ON agent_payloads(run_id);
        CREATE INDEX IF NOT EXISTS ix_agent_conversation_outbox_payload
            ON agent_conversation_outbox(payload_id);
        CREATE INDEX IF NOT EXISTS ix_agent_conversation_outbox_run
            ON agent_conversation_outbox(run_id);
        CREATE INDEX IF NOT EXISTS ix_agent_context_compactions_summary_payload
            ON agent_context_compactions(summary_payload_id);
        CREATE INDEX IF NOT EXISTS ix_agent_subagent_messages_payload
            ON agent_subagent_messages(payload_id);
        CREATE INDEX IF NOT EXISTS ix_agent_subagent_messages_consumed_run
            ON agent_subagent_messages(consumed_run_id);
        CREATE INDEX IF NOT EXISTS ix_agent_subagent_messages_continuation_run
            ON agent_subagent_messages(continuation_run_id);
        CREATE INDEX IF NOT EXISTS ix_agent_subagent_results_run
            ON agent_subagent_results(run_id);
        CREATE INDEX IF NOT EXISTS ix_agent_subagent_results_payload
            ON agent_subagent_results(payload_id);
        CREATE INDEX IF NOT EXISTS ix_agent_subagent_waits_payload
            ON agent_subagent_waits(arguments_payload_id);
        SELECT 1;
        """;
}
