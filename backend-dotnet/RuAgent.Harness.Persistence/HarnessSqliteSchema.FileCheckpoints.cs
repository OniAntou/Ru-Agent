namespace RuAgent.Harness.Persistence;

public static partial class HarnessSqliteSchema
{
    /// <summary>
    /// Schema v44: file checkpoints for session rewind (ADR 0059). One row per root run and file
    /// the Broker's structured file tools changed: the file's content before the run first changed
    /// it (encrypted, bounded) and the hash the run left behind. A gap row marks a run whose
    /// checkpoints could not all be recorded, so a rewind reports it instead of silently restoring
    /// less. Both cascade with the run, so session deletion needs no new step.
    /// </summary>
    private const string FileCheckpointMigration = """
        CREATE TABLE IF NOT EXISTS agent_file_checkpoints (
            run_id TEXT NOT NULL REFERENCES agent_runs(run_id) ON DELETE CASCADE,
            path_key TEXT NOT NULL CHECK(length(path_key) = 64),
            normalized_path TEXT NULL CHECK(normalized_path IS NULL OR length(normalized_path) BETWEEN 1 AND 4096),
            first_order INTEGER NOT NULL,
            last_order INTEGER NOT NULL CHECK(last_order >= first_order),
            before_sha256 TEXT NOT NULL CHECK(length(before_sha256) = 64),
            after_sha256 TEXT NOT NULL CHECK(length(after_sha256) = 64),
            content_state TEXT NOT NULL CHECK(content_state IN ('stored', 'absent', 'unavailable', 'expired', 'outside_workspace')),
            chain_broken INTEGER NOT NULL DEFAULT 0 CHECK(chain_broken IN (0, 1)),
            content_length INTEGER NOT NULL DEFAULT 0 CHECK(content_length >= 0),
            protection_version INTEGER NULL,
            nonce BLOB NULL,
            ciphertext BLOB NULL,
            authentication_tag BLOB NULL,
            created_at_utc TEXT NOT NULL,
            updated_at_utc TEXT NOT NULL,
            PRIMARY KEY(run_id, path_key),
            CHECK((content_state = 'stored') = (ciphertext IS NOT NULL))
        );
        CREATE INDEX IF NOT EXISTS ix_agent_file_checkpoints_created
            ON agent_file_checkpoints(created_at_utc);
        CREATE TABLE IF NOT EXISTS agent_file_checkpoint_gaps (
            run_id TEXT PRIMARY KEY REFERENCES agent_runs(run_id) ON DELETE CASCADE,
            reason TEXT NOT NULL CHECK(length(reason) BETWEEN 1 AND 128),
            created_at_utc TEXT NOT NULL
        );
        SELECT 1;
        """;
}
