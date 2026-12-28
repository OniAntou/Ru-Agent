namespace RuAgent.Harness.Persistence;

public static partial class HarnessSqliteSchema
{
    /// <summary>
    /// Schema v52: a subagent is always continuable. The three tables whose CHECK constraints
    /// hard-coded three attempts or result versions are rebuilt without the cap; every attempt
    /// number stays positive and the result version remains the attempt number. Foreign keys are
    /// disabled for the whole migration batch, so dropping the old attempt table cannot cascade
    /// into its children before the replacement is renamed into place.
    /// </summary>
    private const string SubagentContinuableMigration = """
        CREATE TABLE agent_subagent_attempts_v52 (
            agent_id TEXT NOT NULL REFERENCES agent_subagents(agent_id) ON DELETE CASCADE,
            attempt_number INTEGER NOT NULL CHECK(attempt_number>=1),
            run_id TEXT NOT NULL UNIQUE REFERENCES agent_runs(run_id) ON DELETE RESTRICT,
            created_at_utc TEXT NOT NULL,
            admitted_at_utc TEXT NULL,
            deadline_at_utc TEXT NULL,
            PRIMARY KEY(agent_id, attempt_number)
        );
        INSERT INTO agent_subagent_attempts_v52(agent_id,attempt_number,run_id,created_at_utc,admitted_at_utc,deadline_at_utc)
            SELECT agent_id,attempt_number,run_id,created_at_utc,admitted_at_utc,deadline_at_utc FROM agent_subagent_attempts;
        DROP TABLE agent_subagent_attempts;
        ALTER TABLE agent_subagent_attempts_v52 RENAME TO agent_subagent_attempts;

        CREATE TABLE agent_subagent_user_applies_v52 (
            root_run_id TEXT NOT NULL REFERENCES agent_runs(run_id) ON DELETE CASCADE,
            agent_id TEXT NOT NULL,
            result_version INTEGER NOT NULL CHECK(result_version>0),
            action_key TEXT NOT NULL UNIQUE CHECK(length(action_key)=32),
            status TEXT NOT NULL CHECK(status IN ('queued','awaiting_approval','executing','completed','unknown','failed','cancelled')),
            epoch TEXT,
            approval_id TEXT,
            code TEXT,
            revision INTEGER NOT NULL DEFAULT 1 CHECK(revision>0),
            PRIMARY KEY(root_run_id,agent_id,result_version),
            FOREIGN KEY(agent_id,result_version) REFERENCES agent_subagent_results(agent_id,result_version) ON DELETE CASCADE
        );
        INSERT INTO agent_subagent_user_applies_v52(root_run_id,agent_id,result_version,action_key,status,epoch,approval_id,code,revision)
            SELECT root_run_id,agent_id,result_version,action_key,status,epoch,approval_id,code,revision FROM agent_subagent_user_applies;
        DROP TABLE agent_subagent_user_applies;
        ALTER TABLE agent_subagent_user_applies_v52 RENAME TO agent_subagent_user_applies;

        CREATE TABLE agent_subagent_apply_resolutions_v52 (
            root_run_id TEXT NOT NULL,
            agent_id TEXT NOT NULL,
            result_version INTEGER NOT NULL CHECK(result_version>0),
            resolution_event_id TEXT NOT NULL UNIQUE REFERENCES agent_events(event_id) ON DELETE CASCADE,
            model_step_id TEXT NOT NULL,
            tool_call_id TEXT NOT NULL,
            execution_id TEXT NOT NULL,
            decision TEXT NOT NULL CHECK(decision IN ('applied','not_applied','unknown_continue')),
            PRIMARY KEY(root_run_id,agent_id,result_version),
            FOREIGN KEY(root_run_id,agent_id,result_version)
                REFERENCES agent_subagent_apply_operations(root_run_id,agent_id,result_version) ON DELETE CASCADE
        );
        INSERT INTO agent_subagent_apply_resolutions_v52(root_run_id,agent_id,result_version,resolution_event_id,model_step_id,tool_call_id,execution_id,decision)
            SELECT root_run_id,agent_id,result_version,resolution_event_id,model_step_id,tool_call_id,execution_id,decision FROM agent_subagent_apply_resolutions;
        DROP TABLE agent_subagent_apply_resolutions;
        ALTER TABLE agent_subagent_apply_resolutions_v52 RENAME TO agent_subagent_apply_resolutions;
        SELECT 1;
        """;
}
