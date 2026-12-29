using Microsoft.Data.Sqlite;
using Xunit;

namespace RuAgent.Harness.Persistence.Tests;

public sealed class AiInsightSchemaMigrationTests
{
    [Fact]
    public void Current_schema_is_v53()
    {
        Assert.Equal(53, HarnessSqliteSchema.CurrentVersion);
    }

    [Fact]
    public async Task V52_upgrade_backfills_title_source_and_creates_insight_tables_with_cascade()
    {
        await using var fixture = await HarnessStoreTestFixture.CreateAsync();
        await using (var connection = fixture.CreateRawConnection())
        {
            await connection.OpenAsync();
            await ExecuteAsync(connection, """
                INSERT INTO business_sessions(session_id, document, summary, updated_at_utc, title)
                VALUES
                  ('s-default', X'01', '{}', '2026-12-01T00:00:00Z', 'New Session'),
                  ('s-vi', X'01', '{}', '2026-12-01T00:00:00Z', 'Cuộc trò chuyện mới'),
                  ('s-prompt', X'01', '{}', '2026-12-01T00:00:00Z', 'Fix the parser');
                DROP INDEX ix_agent_ai_summaries_session;
                DROP TABLE agent_ai_summaries;
                ALTER TABLE business_sessions DROP COLUMN title_source;
                PRAGMA user_version = 52;
                """);
        }

        // Discard pooled handles from the newer shape so initialization opens v52 fresh.
        await using (var pooled = await fixture.Options.OpenConnectionAsync(default))
            SqliteConnection.ClearPool(pooled);

        var health = await HarnessSqliteSchema.InitializeAsync(fixture.Options, default);
        Assert.True(health.IsAvailable, health.ErrorCode);
        Assert.Equal(53, health.SchemaVersion);

        await using (var connection = fixture.CreateRawConnection())
        {
            await connection.OpenAsync();
            Assert.Equal("default", await ScalarStringAsync(connection, "SELECT title_source FROM business_sessions WHERE session_id='s-default';"));
            Assert.Equal("default", await ScalarStringAsync(connection, "SELECT title_source FROM business_sessions WHERE session_id='s-vi';"));
            Assert.Equal("prompt", await ScalarStringAsync(connection, "SELECT title_source FROM business_sessions WHERE session_id='s-prompt';"));

            await ExecuteAsync(connection, """
                INSERT INTO agent_ai_summaries(subject_kind, subject_id, run_id, session_id, status, text, created_at_utc, updated_at_utc)
                VALUES ('session_title', 's-prompt', 'run_a', 's-prompt', 'succeeded', 'Tên đã đặt', '2026-12-01T00:00:00Z', '2026-12-01T00:00:00Z');
                DELETE FROM business_sessions WHERE session_id = 's-prompt';
                """);
            Assert.Equal(0L, await ScalarLongAsync(connection, "SELECT COUNT(*) FROM agent_ai_summaries;"));

            // CHECK constraint rejects unknown provenance.
            await Assert.ThrowsAsync<SqliteException>(() => ExecuteAsync(connection, """
                INSERT INTO business_sessions(session_id, document, summary, updated_at_utc, title, title_source)
                VALUES ('s-bad', X'01', '{}', '2026-12-01T00:00:00Z', 'x', 'unknown');
                """));
        }
    }

    private static async Task ExecuteAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync();
        do { while (await reader.ReadAsync()) { } } while (await reader.NextResultAsync());
    }

    private static async Task<long> ScalarLongAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private static async Task<string> ScalarStringAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (string)(await command.ExecuteScalarAsync())!;
    }
}
