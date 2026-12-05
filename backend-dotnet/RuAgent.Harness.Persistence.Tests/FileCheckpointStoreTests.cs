using RuAgent.Harness.Core;
using RuAgent.Harness.Persistence.FileCheckpoints;
using Xunit;

namespace RuAgent.Harness.Persistence.Tests;

public sealed class FileCheckpointStoreTests
{
    private static readonly string KeyA = new('a', 64);
    private static readonly string KeyB = new('b', 64);

    [Fact]
    public async Task A_runs_changes_to_one_file_keep_the_first_pre_image_and_the_last_hash()
    {
        await using var fixture = await HarnessStoreTestFixture.CreateAsync();
        var store = new SqliteFileCheckpointStore(fixture.Options);
        var run = await CreateRunAsync(fixture, 1, minutesAfter: 0);

        await store.RecordAsync(run, [Write(KeyA, 10, '1', '2', Content(3))], HarnessStoreTestFixture.Timestamp, 1024, default);
        await store.RecordAsync(run, [Write(KeyA, 20, '2', '3', null, FileCheckpointContentStates.Unavailable)],
            HarnessStoreTestFixture.Timestamp, 1024, default);

        var row = Assert.Single((await ReadAsync(store, run)).Rows);
        Assert.Equal((10L, 20L), (row.FirstOrder, row.LastOrder));
        Assert.Equal((Sha('1'), Sha('3')), (row.BeforeSha256, row.AfterSha256));
        Assert.Equal(FileCheckpointContentStates.Stored, row.ContentState);
        Assert.False(row.ChainBroken);
        Assert.Equal(3, row.Content!.Ciphertext.Length);
    }

    [Fact]
    public async Task A_change_that_does_not_continue_the_chain_marks_the_row_broken()
    {
        await using var fixture = await HarnessStoreTestFixture.CreateAsync();
        var store = new SqliteFileCheckpointStore(fixture.Options);
        var run = await CreateRunAsync(fixture, 1, minutesAfter: 0);

        // Something else turned 2 into 9 between the run's two writes.
        await store.RecordAsync(run, [Write(KeyA, 10, '1', '2', Content(1)), Write(KeyA, 20, '9', '3', null, FileCheckpointContentStates.Unavailable)],
            HarnessStoreTestFixture.Timestamp, 1024, default);

        Assert.True(Assert.Single((await ReadAsync(store, run)).Rows).ChainBroken);
    }

    [Fact]
    public async Task An_earlier_change_flushed_late_replaces_the_pre_image()
    {
        await using var fixture = await HarnessStoreTestFixture.CreateAsync();
        var store = new SqliteFileCheckpointStore(fixture.Options);
        var run = await CreateRunAsync(fixture, 1, minutesAfter: 0);

        await store.RecordAsync(run, [Write(KeyA, 20, '2', '3', Content(2))], HarnessStoreTestFixture.Timestamp, 1024, default);
        await store.RecordAsync(run, [Write(KeyA, 10, '1', '2', Content(5))], HarnessStoreTestFixture.Timestamp, 1024, default);

        var row = Assert.Single((await ReadAsync(store, run)).Rows);
        Assert.Equal((Sha('1'), Sha('3')), (row.BeforeSha256, row.AfterSha256));
        Assert.Equal(5, row.Content!.Ciphertext.Length);
        Assert.False(row.ChainBroken);
    }

    [Fact]
    public async Task Pre_images_past_the_runs_budget_keep_only_their_hash()
    {
        await using var fixture = await HarnessStoreTestFixture.CreateAsync();
        var store = new SqliteFileCheckpointStore(fixture.Options);
        var run = await CreateRunAsync(fixture, 1, minutesAfter: 0);

        await store.RecordAsync(run, [Write(KeyA, 10, '1', '2', Content(6)), Write(KeyB, 11, '3', '4', Content(6))],
            HarnessStoreTestFixture.Timestamp, maxRunContentBytes: 10, default);

        var rows = (await ReadAsync(store, run)).Rows.OrderBy(row => row.PathKey).ToArray();
        Assert.Equal(FileCheckpointContentStates.Stored, rows[0].ContentState);
        Assert.Equal(FileCheckpointContentStates.Unavailable, rows[1].ContentState);
        Assert.Null(rows[1].Content);
    }

    [Fact]
    public async Task Internal_runs_record_nothing()
    {
        await using var fixture = await HarnessStoreTestFixture.CreateAsync();
        var store = new SqliteFileCheckpointStore(fixture.Options);
        var root = await CreateRunAsync(fixture, 1, minutesAfter: 0);
        var child = await CreateRunAsync(fixture, 2, minutesAfter: 1, sessionNumber: 2);
        await ExecuteAsync(fixture, $"INSERT INTO agent_internal_runs(run_id, root_run_id) VALUES('{child}', '{root}')");

        Assert.Null(await store.GetRootRunWorkspaceAsync(child, default));
        await store.RecordAsync(child, [Write(KeyA, 10, '1', '2', Content(1))], HarnessStoreTestFixture.Timestamp, 1024, default);

        Assert.Equal(0L, await ScalarAsync(fixture, "SELECT COUNT(*) FROM agent_file_checkpoints"));
    }

    [Fact]
    public async Task A_rewind_undoes_every_root_run_from_the_earliest_affected_one_and_reports_gaps()
    {
        await using var fixture = await HarnessStoreTestFixture.CreateAsync();
        var store = new SqliteFileCheckpointStore(fixture.Options);
        var first = await CreateRunAsync(fixture, 1, minutesAfter: 0, terminal: true);
        var second = await CreateRunAsync(fixture, 2, minutesAfter: 1, terminal: true);
        var third = await CreateRunAsync(fixture, 3, minutesAfter: 2, terminal: true);
        await store.RecordAsync(first, [Write(KeyA, 10, '1', '2', Content(1))], HarnessStoreTestFixture.Timestamp, 1024, default);
        await store.RecordAsync(third, [Write(KeyA, 30, '2', '3', null, FileCheckpointContentStates.Unavailable)],
            HarnessStoreTestFixture.Timestamp, 1024, default);
        await store.RecordGapAsync(second, "checkpoint_record_failed", HarnessStoreTestFixture.Timestamp, default);

        // Only the third run's messages are removed, but the second run left none and is undone too.
        var source = await store.ReadRewindSourceAsync(SessionValue(1), [second, third], default);

        Assert.Equal([second, third], source.UndoneRuns.Select(run => run.RunId));
        Assert.Equal(third, Assert.Single(source.Rows).RunId);
        Assert.Equal([second], source.RunsWithGaps);
        Assert.False(source.SessionHasActiveRun);
    }

    [Fact]
    public async Task A_rewind_source_reports_a_working_run()
    {
        await using var fixture = await HarnessStoreTestFixture.CreateAsync();
        var store = new SqliteFileCheckpointStore(fixture.Options);
        var run = await CreateRunAsync(fixture, 1, minutesAfter: 0, terminal: false);

        Assert.True((await store.ReadRewindSourceAsync(SessionValue(1), [run], default)).SessionHasActiveRun);
        Assert.Empty((await store.ReadRewindSourceAsync(SessionValue(1), [], default)).UndoneRuns);
    }

    [Fact]
    public async Task Retention_drops_old_pre_images_but_keeps_the_row_and_deletion_drops_both()
    {
        await using var fixture = await HarnessStoreTestFixture.CreateAsync();
        var store = new SqliteFileCheckpointStore(fixture.Options);
        var run = await CreateRunAsync(fixture, 1, minutesAfter: 0);
        await store.RecordAsync(run, [Write(KeyA, 10, '1', '2', Content(4))], HarnessStoreTestFixture.Timestamp, 1024, default);

        Assert.Equal(0, await store.ExpireContentAsync(HarnessStoreTestFixture.Timestamp, default));
        Assert.Equal(1, await store.ExpireContentAsync(HarnessStoreTestFixture.Timestamp.AddDays(1), default));
        var row = Assert.Single((await ReadAsync(store, run)).Rows);
        Assert.Equal(FileCheckpointContentStates.Expired, row.ContentState);
        Assert.Null(row.Content);

        await store.RecordGapAsync(run, "checkpoint_record_failed", HarnessStoreTestFixture.Timestamp, default);
        await store.DeleteForRunsAsync([run], default);
        Assert.Equal(0L, await ScalarAsync(fixture, "SELECT COUNT(*) FROM agent_file_checkpoints"));
        Assert.Equal(0L, await ScalarAsync(fixture, "SELECT COUNT(*) FROM agent_file_checkpoint_gaps"));
    }

    [Fact]
    public async Task Invalid_writes_are_refused_before_anything_is_stored()
    {
        await using var fixture = await HarnessStoreTestFixture.CreateAsync();
        var store = new SqliteFileCheckpointStore(fixture.Options);
        var run = await CreateRunAsync(fixture, 1, minutesAfter: 0);

        var error = await Assert.ThrowsAsync<HarnessStoreException>(() => store.RecordAsync(run,
            [Write(KeyA, 10, '1', '2', null, FileCheckpointContentStates.Stored)], HarnessStoreTestFixture.Timestamp, 1024, default));
        Assert.Equal("file_checkpoint_invalid", error.Code);
    }

    private static FileCheckpointWrite Write(
        string key, long order, char before, char after, EncryptedWorkspaceJournal? content, string? state = null) =>
        new(key, "src/" + key[..4] + ".cs", order, Sha(before), Sha(after),
            state ?? FileCheckpointContentStates.Stored, content?.Ciphertext.Length ?? 0, content);

    private static EncryptedWorkspaceJournal Content(int length) =>
        new(1, new byte[12], new byte[length], new byte[16]);

    private static string Sha(char value) => new(value, 64);

    private static string SessionValue(int number) => HarnessStoreTestFixture.Session(number).Value;

    private static Task<FileCheckpointRewindSource> ReadAsync(SqliteFileCheckpointStore store, string run) =>
        store.ReadRewindSourceAsync(SessionValue(1), [run], default);

    private static async Task<string> CreateRunAsync(
        HarnessStoreTestFixture fixture, int number, int minutesAfter, int sessionNumber = 1, bool terminal = true)
    {
        if (await ScalarAsync(fixture, "SELECT COUNT(*) FROM agent_workspaces") == 0)
            await fixture.RegisterWorkspaceAsync(1);
        var events = fixture.CreateEventStore();
        var run = fixture.NewRun(number, sessionNumber, 1,
            idempotencyHashCharacter: (char)('a' + number),
            requestHashCharacter: (char)('b' + number));
        await events.TryCreateRunAsync(run, default);
        var id = run.Run.RunId.Value;
        var created = HarnessSqliteMapper.Utc(HarnessStoreTestFixture.Timestamp.AddMinutes(minutesAfter));
        await ExecuteAsync(fixture, $"UPDATE agent_runs SET created_at_utc = '{created}', terminal_at_utc = "
            + (terminal ? $"'{created}'" : "NULL") + $" WHERE run_id = '{id}'");
        return id;
    }

    private static async Task ExecuteAsync(HarnessStoreTestFixture fixture, string sql)
    {
        await using var connection = fixture.CreateRawConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<long> ScalarAsync(HarnessStoreTestFixture fixture, string sql)
    {
        await using var connection = fixture.CreateRawConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }
}
