extern alias Broker;

using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Broker::RuAgent.Broker.Tools.Files;
using RuAgent.Harness.Core;
using RuAgent.Harness.Persistence;
using RuAgent.Harness.Persistence.FileCheckpoints;
using RuBackend.Business.Sessions;
using RuBackend.Harness.FileCheckpoints;
using Xunit;

namespace RuBackend.Tests.Harness;

public sealed class SessionRewindServiceTests
{
    private const string SessionId = "11111111111111111111111111111111";
    private const string FirstRun = "run_11111111111111111111111111111111";
    private const string SecondRun = "run_22222222222222222222222222222222";

    [Fact]
    public async Task A_rewind_with_files_restores_edited_files_and_deletes_created_ones()
    {
        await using var setup = await Setup.CreateAsync();
        setup.WriteFile("a.txt", "original");
        await setup.RecordAsync(FirstRun, Change("a.txt", 10, "original", "v1"), Change("b.txt", 11, null, "created"));
        await setup.RecordAsync(SecondRun, Change("a.txt", 20, "v1", "v2"));
        setup.WriteFile("a.txt", "v2");
        setup.WriteFile("b.txt", "created");

        var preview = await setup.Service.PreviewAsync(SessionId, 0, default);
        Assert.Equal(
            [("a.txt", SessionRewindFile.RestoreAction, SessionRewindFile.Ready), ("b.txt", SessionRewindFile.DeleteAction, SessionRewindFile.Ready)],
            preview.Files!.Files.Select(file => (file.Path, file.Action, file.Status)));
        Assert.Equal("v2", setup.ReadFile("a.txt"));

        var outcome = await setup.Service.RewindAsync(SessionId, 0, restoreFiles: true, default);

        Assert.Equal(SessionRewindStatus.Ok, outcome.Status);
        Assert.Equal(1, setup.Sessions.Rewinds);
        Assert.All(outcome.Files!.Files, file => Assert.Equal(SessionRewindFile.Restored, file.Status));
        Assert.Equal("original", setup.ReadFile("a.txt"));
        Assert.False(setup.Exists("b.txt"));
        Assert.Empty((await setup.Store.ReadRewindSourceAsync(SessionId, [FirstRun], default)).Rows);
    }

    [Fact]
    public async Task A_file_changed_since_the_agent_is_left_alone_and_reported()
    {
        await using var setup = await Setup.CreateAsync();
        await setup.RecordAsync(FirstRun, Change("a.txt", 10, "original", "agent"));
        setup.WriteFile("a.txt", "user edit");

        var outcome = await setup.Service.RewindAsync(SessionId, 0, restoreFiles: true, default);

        var file = Assert.Single(outcome.Files!.Files);
        Assert.Equal((SessionRewindFile.Skipped, "changed_since_agent"), (file.Status, file.Code));
        Assert.Equal("user edit", setup.ReadFile("a.txt"));
        Assert.Equal(1, setup.Sessions.Rewinds);
    }

    [Fact]
    public async Task An_earlier_observation_flushed_late_keeps_its_pre_image_for_rewind()
    {
        await using var setup = await Setup.CreateAsync();
        setup.WriteFile("a.txt", "v2");
        // The later change was flushed first; the earlier change arrives in a second batch.
        await setup.RecordAsync(FirstRun, Change("a.txt", 20, "v1", "v2"));
        await setup.RecordAsync(FirstRun, Change("a.txt", 10, "original", "v1"));

        var preview = await setup.Service.PreviewAsync(SessionId, 0, default);

        var file = Assert.Single(preview.Files!.Files);
        Assert.Equal((SessionRewindFile.RestoreAction, SessionRewindFile.Ready), (file.Action, file.Status));
        var outcome = await setup.Service.RewindAsync(SessionId, 0, restoreFiles: true, default);
        Assert.Equal(SessionRewindFile.Restored, Assert.Single(outcome.Files!.Files).Status);
        Assert.Equal("original", setup.ReadFile("a.txt"));
    }

    [Fact]
    public async Task An_edit_between_the_agents_runs_breaks_the_chain_and_keeps_the_file()
    {
        await using var setup = await Setup.CreateAsync();
        // The first run left v1, the user made it v1-user, and the second run built on that.
        await setup.RecordAsync(FirstRun, Change("a.txt", 10, "original", "v1"));
        await setup.RecordAsync(SecondRun, Change("a.txt", 20, "v1-user", "v2"));
        setup.WriteFile("a.txt", "v2");

        var outcome = await setup.Service.RewindAsync(SessionId, 0, restoreFiles: true, default);

        Assert.Equal("changed_outside_agent", Assert.Single(outcome.Files!.Files).Code);
        Assert.Equal("v2", setup.ReadFile("a.txt"));
    }

    [Fact]
    public async Task A_working_run_refuses_a_file_rewind_before_the_chat_changes()
    {
        await using var setup = await Setup.CreateAsync(secondRunTerminal: false);
        await setup.RecordAsync(FirstRun, Change("a.txt", 10, "original", "agent"));
        setup.WriteFile("a.txt", "agent");

        var outcome = await setup.Service.RewindAsync(SessionId, 0, restoreFiles: true, default);

        Assert.Equal(SessionRewindStatus.RunActive, outcome.Status);
        Assert.Equal(0, setup.Sessions.Rewinds);
        Assert.Equal("agent", setup.ReadFile("a.txt"));
    }

    [Fact]
    public async Task A_chat_only_rewind_leaves_files_and_checkpoints()
    {
        await using var setup = await Setup.CreateAsync();
        await setup.RecordAsync(FirstRun, Change("a.txt", 10, "original", "agent"));
        setup.WriteFile("a.txt", "agent");

        var outcome = await setup.Service.RewindAsync(SessionId, 0, restoreFiles: false, default);

        Assert.Equal(SessionRewindStatus.Ok, outcome.Status);
        Assert.Null(outcome.Files);
        Assert.Equal("agent", setup.ReadFile("a.txt"));
        Assert.Single((await setup.Store.ReadRewindSourceAsync(SessionId, [FirstRun], default)).Rows);
    }

    [Fact]
    public async Task Changes_outside_the_workspace_are_counted_not_restored()
    {
        await using var setup = await Setup.CreateAsync();
        await setup.RecordAsync(FirstRun, new FileCheckpointObservation(@"C:\elsewhere\x.txt", null, 10,
            Hash("old"), Hash("new"), Bytes("old")));

        var preview = await setup.Service.PreviewAsync(SessionId, 0, default);

        Assert.Empty(preview.Files!.Files);
        Assert.Equal(1, preview.Files.OutsideWorkspaceCount);
    }

    private static FileCheckpointObservation Change(string path, long order, string? before, string after) =>
        new(@"C:\unused\" + path, path, order,
            before is null ? FileHashService.Missing : Hash(before),
            Hash(after),
            before is null ? null : Bytes(before));

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private static string Hash(string text) => FileHashService.ComputeBytesHash(Bytes(text));

    private sealed class Setup : IAsyncDisposable
    {
        private readonly BackendHarnessTestFixture _fixture;
        private readonly FileCheckpointRecorder _recorder;

        private Setup(BackendHarnessTestFixture fixture, string workspace)
        {
            _fixture = fixture;
            Workspace = workspace;
            Store = new SqliteFileCheckpointStore(fixture.Options);
            var protector = new WorkspaceJournalProtector(fixture.KeyStore);
            _recorder = new FileCheckpointRecorder(Store, protector, TimeProvider.System, NullLogger<FileCheckpointRecorder>.Instance);
            Service = new SessionRewindService(Sessions, Store, protector,
                (_, _) => Task.FromResult<string?>(Workspace), NullLogger<SessionRewindService>.Instance);
        }

        public string Workspace { get; }
        public SqliteFileCheckpointStore Store { get; }
        public RewindingSessions Sessions { get; } = new([FirstRun, SecondRun]);
        public SessionRewindService Service { get; }

        public static async Task<Setup> CreateAsync(bool secondRunTerminal = true)
        {
            var fixture = await BackendHarnessTestFixture.CreateAsync();
            await fixture.SeedRunAsync();
            await using (var connection = await fixture.Options.OpenConnectionAsync(default))
            {
                await using var command = connection.CreateCommand();
                command.CommandText = """
                    UPDATE agent_runs SET terminal_at_utc = created_at_utc WHERE run_id = $first;
                    CREATE TEMP TABLE copied AS SELECT * FROM agent_runs WHERE run_id = $first;
                    UPDATE copied SET run_id = $second, idempotency_key_sha256 = $key, normalized_request_sha256 = $key,
                        created_at_utc = '2026-08-24T01:05:00.0000000+00:00',
                        terminal_at_utc = CASE WHEN $terminal THEN '2026-08-24T01:06:00.0000000+00:00' ELSE NULL END;
                    INSERT INTO agent_runs SELECT * FROM copied;
                    DROP TABLE copied;
                    """;
                command.Parameters.AddWithValue("$first", FirstRun);
                command.Parameters.AddWithValue("$second", SecondRun);
                command.Parameters.AddWithValue("$key", new string('e', 64));
                command.Parameters.AddWithValue("$terminal", secondRunTerminal);
                await command.ExecuteNonQueryAsync();
            }

            var workspace = Path.Combine(fixture.RootPath, "workspace");
            Directory.CreateDirectory(workspace);
            return new Setup(fixture, workspace);
        }

        public Task RecordAsync(string runId, params FileCheckpointObservation[] observations) =>
            _recorder.RecordAsync(runId, observations, default);

        public void WriteFile(string relative, string text) => File.WriteAllText(Path.Combine(Workspace, relative), text);

        public string ReadFile(string relative) => File.ReadAllText(Path.Combine(Workspace, relative));

        public bool Exists(string relative) => File.Exists(Path.Combine(Workspace, relative));

        public ValueTask DisposeAsync() => _fixture.DisposeAsync();
    }

    private sealed class RewindingSessions(IReadOnlyList<string> rewoundRuns) : ISessionStore
    {
        public int Rewinds { get; private set; }

        public Task<IReadOnlyList<string>?> ListRewoundRunIdsAsync(string sessionId, int toMessageIndex, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<string>?>(sessionId == SessionId ? rewoundRuns : null);

        public Task<SessionDocument?> RewindAsync(string sessionId, int toMessageIndex, CancellationToken cancellationToken)
        {
            Rewinds++;
            return Task.FromResult<SessionDocument?>(new SessionDocument(sessionId, "t", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, []));
        }

        public Task<IReadOnlyList<SessionSummary>> ListAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<SessionDocument?> GetAsync(string sessionId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<string?> CreateAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> DeleteAsync(string sessionId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> AppendAsync(string sessionId, IReadOnlyList<SessionMessage> messages, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public Task<SessionAppendOutcome> AppendIfAbsentAsync(string sessionId, SessionMessage message, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public Task<IReadOnlyList<ConversationTurn>> GetContextTurnsAsync(string sessionId, int maxTurns, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
