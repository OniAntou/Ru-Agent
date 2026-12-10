using RuBackend.Business;
using RuBackend.Business.Activity;
using RuBackend.Business.Sessions;
using RuBackend.Business.Settings;
using Xunit;

namespace RuBackend.Tests.Business;

public sealed class BusinessSqliteStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ru-sqlite-" + Guid.NewGuid().ToString("N"));
    private DataPaths Paths => new(Path.Combine(_root, "settings.json"), Path.Combine(_root, "sessions"), Path.Combine(_root, "activity_log.jsonl"));

    [Fact]
    public async Task All_business_stores_write_only_the_existing_database()
    {
        var settings = new SettingsStore(Paths);
        await settings.SaveAsync((await settings.ReadAsync(default)) with { Model = "sqlite-model" }, default);
        var sessions = new SessionStore(Paths);
        var id = (await sessions.CreateAsync(default))!;
        Assert.True(await sessions.AppendAsync(id, [new("user", "persisted")], default));
        await new ActivityLogStore(Paths).AppendAsync(new(1, "1970-01-01T00:00:01Z", "test", id, []), default);

        Assert.True(File.Exists(Paths.AgentHarnessDatabase));
        Assert.False(File.Exists(Paths.SettingsFile));
        Assert.False(Directory.Exists(Paths.SessionDirectory));
        Assert.False(File.Exists(Paths.ActivityLogFile));
        Assert.Equal("sqlite-model", (await new SettingsStore(Paths).ReadAsync(default)).Model);
        Assert.Equal("persisted", Assert.Single((await new SessionStore(Paths).GetAsync(id, default))!.Messages).Content);
        Assert.Single(await new ActivityLogStore(Paths).ReadAsync(10, default));
    }

    [Fact]
    public async Task Activity_redelivery_after_restart_is_deduplicated_without_read_warmup()
    {
        var item = new ActivityEvent("durable-id", 1, "1970-01-01T00:00:01Z", "test", null, []);
        await new ActivityLogStore(Paths).AppendAsync(item, default);
        await new ActivityLogStore(Paths).AppendAsync(item, default);
        Assert.Single(await new ActivityLogStore(Paths).ReadAsync(10, default));
    }

    [Fact]
    public async Task Concurrent_stores_append_without_losing_messages()
    {
        var id = (await new SessionStore(Paths).CreateAsync(default))!;
        var first = new SessionStore(Paths);
        var second = new SessionStore(Paths);
        var outcomes = await Task.WhenAll(Enumerable.Range(0, 40).Select(index =>
            (index % 2 == 0 ? first : second).AppendAsync(id, [new("user", $"message-{index}")], default)));
        Assert.All(outcomes, Assert.True);
        var messages = (await new SessionStore(Paths).GetAsync(id, default))!.Messages;
        Assert.Equal(40, messages.Count);
        Assert.Equal(40, messages.Select(message => message.Content).Distinct().Count());
    }

    [Fact]
    public async Task Source_ledger_survives_pruning_rewind_and_restart()
    {
        var store = new SessionStore(Paths);
        var id = (await store.CreateAsync(default))!;
        var item = new SessionMessage("ai", "durable reply", "source-id", "run-id");
        Assert.Equal(SessionAppendOutcome.Appended, await store.AppendIfAbsentAsync(id, item, default));
        Assert.True(await store.AppendAsync(id, Enumerable.Range(0, 200).Select(i => new SessionMessage("user", $"message-{i}")).ToArray(), default));
        Assert.NotNull(await store.RewindAsync(id, -1, default));
        var restarted = new SessionStore(Paths);
        Assert.Equal(SessionAppendOutcome.AlreadyPresent, await restarted.AppendIfAbsentAsync(id, item, default));
        Assert.Empty((await restarted.GetAsync(id, default))!.Messages);
    }

    public void Dispose()
    {
        SqliteTestPools.ClearHarnessDatabase(Paths.AgentHarnessDatabase);
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}
