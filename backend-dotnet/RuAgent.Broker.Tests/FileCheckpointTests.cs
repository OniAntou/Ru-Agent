using RuAgent.Broker.Tests.Support;
using System.Text;
using System.Text.Json.Nodes;
using RuAgent.Broker.Tools.Files;
using RuAgent.Protocol;
using RuAgent.Protocol.Harness;
using Xunit;

namespace RuAgent.Broker.Tests;

public sealed partial class BrokerExecutionRuntimeTests
{
    [Fact]
    public async Task Structured_file_tools_report_each_change_with_its_pre_image_to_the_checkpoint_sink()
    {
        using var fixture = new RuntimeFixture();
        var sink = new RecordingCheckpointSink();
        fixture.Tools.UseFileCheckpoints(sink);
        const string sessionId = "session-checkpoints";
        const string runId = "run_checkpoints111111111111111111111";
        Assert.Null((await fixture.Runtime.OpenRunAsync(
            RunOpen(runId, sessionId, fixture.Root, EnvelopeTestSnapshots.StandardEmpty()), default)).Error);

        await ExecuteFileToolAsync(fixture, sessionId, runId, "write_file",
            new JsonObject { ["path"] = "notes.txt", ["content"] = "first" });
        await ExecuteFileToolAsync(fixture, sessionId, runId, "write_file",
            new JsonObject { ["path"] = "notes.txt", ["content"] = "second" });
        await ExecuteFileToolAsync(fixture, sessionId, runId, "file_delete", new JsonObject { ["path"] = "notes.txt" });

        var observed = sink.Observations.Select(item => item.Observation).ToArray();
        Assert.All(sink.Observations, item => Assert.Equal(runId, item.RunId));
        Assert.Equal(3, observed.Length);
        Assert.All(observed, item => Assert.Equal("notes.txt", item.RelativePath));
        Assert.True(observed[0].Order < observed[1].Order && observed[1].Order < observed[2].Order);

        Assert.Equal(FileHashService.Missing, observed[0].BeforeSha256);
        Assert.Null(observed[0].BeforeContent);
        Assert.Equal(Hash("first"), observed[0].AfterSha256);

        Assert.Equal(Hash("first"), observed[1].BeforeSha256);
        Assert.Equal("first", Encoding.UTF8.GetString(observed[1].BeforeContent!));
        Assert.Equal(Hash("second"), observed[1].AfterSha256);

        Assert.Equal("second", Encoding.UTF8.GetString(observed[2].BeforeContent!));
        Assert.Equal(FileHashService.Missing, observed[2].AfterSha256);
    }

    [Fact]
    public async Task A_read_reports_nothing_to_the_checkpoint_sink()
    {
        using var fixture = new RuntimeFixture();
        var sink = new RecordingCheckpointSink();
        fixture.Tools.UseFileCheckpoints(sink);
        File.WriteAllText(Path.Combine(fixture.Root, "probe.txt"), "probe");
        const string sessionId = "session-checkpoint-read";
        const string runId = "run_checkpointread11111111111111111";
        Assert.Null((await fixture.Runtime.OpenRunAsync(
            RunOpen(runId, sessionId, fixture.Root, EnvelopeTestSnapshots.StandardEmpty()), default)).Error);

        await ExecuteFileToolAsync(fixture, sessionId, runId, "read_file", new JsonObject { ["path"] = "probe.txt" });

        Assert.Empty(sink.Observations);
    }

    private static async Task ExecuteFileToolAsync(
        RuntimeFixture fixture, string sessionId, string runId, string toolId, JsonObject arguments)
    {
        var decision = await fixture.Runtime.EvaluateAsync(
            Evaluate("eval-" + Guid.NewGuid().ToString("N"), sessionId, runId, toolId, arguments), default);
        Assert.Equal("allow", decision.Decision!.Decision);
        var result = await fixture.Runtime.ExecuteAuthorizedAsync(Execute("exec-" + Guid.NewGuid().ToString("N"),
            sessionId, runId, toolId, decision.Decision.AuthorizationToken!, arguments), default);
        Assert.Equal(ToolResultStatuses.Succeeded, result.Receipt!.Status);
    }

    private static string Hash(string text) => FileHashService.ComputeBytesHash(Encoding.UTF8.GetBytes(text));

    private sealed class RecordingCheckpointSink : IFileCheckpointSink
    {
        public List<(string RunId, FileCheckpointObservation Observation)> Observations { get; } = [];

        public Task RecordAsync(string runId, IReadOnlyList<FileCheckpointObservation> observations, CancellationToken cancellationToken)
        {
            lock (Observations) Observations.AddRange(observations.Select(item => (runId, item)));
            return Task.CompletedTask;
        }
    }
}

public sealed class FileCheckpointRestorerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ru-checkpoint-restore-" + Guid.NewGuid().ToString("N"));

    public FileCheckpointRestorerTests() => Directory.CreateDirectory(_root);

    public void Dispose() => TemporaryDirectories.DeleteEventually(_root);

    [Fact]
    public void A_file_the_agent_left_unchanged_since_goes_back_to_its_earlier_content()
    {
        WriteFile("a.txt", "agent");

        var inspected = FileCheckpointRestorer.Inspect(_root, "a.txt", Hash("agent"), Hash("original"));
        var result = FileCheckpointRestorer.Restore(_root, "a.txt", Hash("agent"), Hash("original"), Bytes("original"));

        Assert.Equal(FileCheckpointRestoreResult.Restored, inspected.Status);
        Assert.Equal(FileCheckpointRestoreResult.Restored, result.Status);
        Assert.Equal("original", ReadFile("a.txt"));
    }

    [Fact]
    public void A_file_changed_since_the_agent_is_left_alone()
    {
        WriteFile("a.txt", "user edit");

        var result = FileCheckpointRestorer.Restore(_root, "a.txt", Hash("agent"), Hash("original"), Bytes("original"));

        Assert.Equal((FileCheckpointRestoreResult.Skipped, "changed_since_agent"), (result.Status, result.Code));
        Assert.Equal("user edit", ReadFile("a.txt"));
    }

    [Fact]
    public void A_file_the_agent_created_is_deleted_and_one_it_deleted_comes_back()
    {
        WriteFile("created.txt", "new");

        var deleted = FileCheckpointRestorer.Restore(_root, "created.txt", Hash("new"), FileHashService.Missing, null);
        var recreated = FileCheckpointRestorer.Restore(_root, "sub/removed.txt", FileHashService.Missing, Hash("kept"), Bytes("kept"));

        Assert.Equal(FileCheckpointRestoreResult.Restored, deleted.Status);
        Assert.False(File.Exists(Path.Combine(_root, "created.txt")));
        Assert.Equal(FileCheckpointRestoreResult.Restored, recreated.Status);
        Assert.Equal("kept", ReadFile("sub/removed.txt"));
    }

    [Fact]
    public void A_file_already_back_to_its_earlier_content_needs_nothing()
    {
        WriteFile("a.txt", "original");

        var result = FileCheckpointRestorer.Restore(_root, "a.txt", Hash("agent"), Hash("original"), Bytes("original"));

        Assert.Equal(FileCheckpointRestoreResult.AlreadyRestored, result.Status);
    }

    [Fact]
    public void Protected_traversing_and_corrupt_targets_are_refused()
    {
        WriteFile(".ru/hooks.json", "agent");

        Assert.Equal("protected_path", FileCheckpointRestorer.Restore(
            _root, ".ru/hooks.json", Hash("agent"), Hash("{}"), Bytes("{}")).Code);
        Assert.Equal("agent", ReadFile(".ru/hooks.json"));
        Assert.Equal("outside_workspace", FileCheckpointRestorer.Restore(
            _root, "../escape.txt", FileHashService.Missing, Hash("x"), Bytes("x")).Code);
        Assert.Equal("checkpoint_corrupt", FileCheckpointRestorer.Restore(
            _root, "a.txt", Hash("agent"), Hash("original"), Bytes("tampered")).Code);
    }

    private void WriteFile(string relative, string text)
    {
        var path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private string ReadFile(string relative) =>
        File.ReadAllText(Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar)));

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private static string Hash(string text) => FileHashService.ComputeBytesHash(Bytes(text));
}
