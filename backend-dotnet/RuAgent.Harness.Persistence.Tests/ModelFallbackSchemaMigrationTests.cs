using Microsoft.Data.Sqlite;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Persistence;
using Xunit;

namespace RuAgent.Harness.Persistence.Tests;

/// <summary>Schema v54 widens the fallback table for four fallbacks (ADR 0066).</summary>
public sealed class ModelFallbackSchemaMigrationTests
{
    [Fact]
    public async Task V53_upgrade_preserves_a_fallback_and_allows_four_hops_with_a_longer_remaining_list()
    {
        await using var fixture = await HarnessStoreTestFixture.CreateAsync();
        await fixture.RegisterWorkspaceAsync(1);
        var store = fixture.CreateEventStore();
        var root = fixture.NewRun(1, 1, 1, 'a', 'b');
        var fallback = fixture.NewRun(2, 2, 1, 'c', 'd');
        Assert.Equal(CreateRunOutcome.Created, (await store.TryCreateRunAsync(root, default)).Outcome);
        Assert.Equal(CreateRunOutcome.Created, (await store.TryCreateRunAsync(fallback, default)).Outcome);

        await using (var connection = fixture.CreateRawConnection())
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"""
                DROP TABLE agent_run_model_fallbacks;
                CREATE TABLE agent_run_model_fallbacks (
                    run_id TEXT PRIMARY KEY REFERENCES agent_runs(run_id) ON DELETE CASCADE,
                    fallback_of_run_id TEXT NOT NULL UNIQUE REFERENCES agent_runs(run_id) ON DELETE CASCADE,
                    hop INTEGER NOT NULL CHECK(hop BETWEEN 1 AND 2),
                    source_code TEXT NOT NULL CHECK(length(source_code) BETWEEN 1 AND 64),
                    remaining_json TEXT NOT NULL CHECK(length(remaining_json) BETWEEN 2 AND 4096)
                );
                INSERT INTO agent_run_model_fallbacks(run_id,fallback_of_run_id,hop,source_code,remaining_json)
                VALUES('{fallback.Run.RunId.Value}','{root.Run.RunId.Value}',2,'provider_quota_exhausted','[]');
                PRAGMA user_version=53;
                """;
            await command.ExecuteNonQueryAsync();
        }

        // Discard pooled handles from the newer shape so initialization opens v53 fresh.
        await using (var pooled = await fixture.Options.OpenConnectionAsync(default))
            SqliteConnection.ClearPool(pooled);

        var health = await HarnessSqliteSchema.InitializeAsync(fixture.Options, default);

        Assert.True(health.IsAvailable, health.ErrorCode);
        Assert.Equal(54, health.SchemaVersion);
        var selections = new SqliteAgentRunProviderSelectionStore(fixture.Options);
        var preserved = await selections.GetModelFallbackAsync(fallback.Run.RunId, default);
        Assert.NotNull(preserved);
        Assert.Equal(root.Run.RunId.Value, preserved!.FallbackOf.Value);
        Assert.Equal(2, preserved.Hop);
        Assert.Empty(preserved.Remaining);

        // Four fallbacks and a remaining list beyond the old 4 KiB cap fit now; a fifth hop fails.
        var longerRemaining = "[]" + new string(' ', 5_000);
        await using (var connection = fixture.CreateRawConnection())
        {
            await connection.OpenAsync();
            await using (var update = connection.CreateCommand())
            {
                update.CommandText = "UPDATE agent_run_model_fallbacks SET hop=4, remaining_json=$remaining WHERE run_id=$run";
                update.Parameters.AddWithValue("$remaining", longerRemaining);
                update.Parameters.AddWithValue("$run", fallback.Run.RunId.Value);
                Assert.Equal(1, await update.ExecuteNonQueryAsync());
            }

            await using var beyond = connection.CreateCommand();
            beyond.CommandText = "UPDATE agent_run_model_fallbacks SET hop=5 WHERE run_id=$run";
            beyond.Parameters.AddWithValue("$run", fallback.Run.RunId.Value);
            await Assert.ThrowsAsync<SqliteException>(() => beyond.ExecuteNonQueryAsync());
        }

        var updated = await selections.GetModelFallbackAsync(fallback.Run.RunId, default);
        Assert.Equal(4, updated!.Hop);
        Assert.Empty(updated.Remaining);
    }
}
