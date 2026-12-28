using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Core.Subagents;
using RuAgent.Harness.Persistence.Subagents;
using RuAgent.Protocol.Subagents;
using Xunit;

namespace RuAgent.Harness.Persistence.Tests;

public sealed partial class SubagentSnapshotReaderTests
{
    [Fact]
    public async Task Inherited_detached_children_are_counted_and_paged_by_offset_past_the_old_64_row_cap()
    {
        await using var fixture = await HarnessStoreTestFixture.CreateAsync();
        await fixture.RegisterWorkspaceAsync(1);
        var events = fixture.CreateEventStore();
        var store = new SqliteSubagentStore(fixture.Options, fixture.PayloadStore);
        var earlier = fixture.NewRun(1, 1, 1);
        await events.TryCreateRunAsync(earlier, default);
        const int inherited = 70;
        for (var index = 0; index < inherited; index++)
        {
            await store.CreateAsync(new("agent_old" + index, earlier.Run.RunId, "inv_old" + index,
                SubagentRole.Coding, fixture.NewRun(10 + index, 10 + index, 1), Detached: true), default);
        }
        // A later root of the same chat is created after the earlier root ended; its children
        // remain detached and visible to the later root (ADR 0045).
        var finished = await events.CommitAsync(SubagentAdmission.CreateTerminalCommit(
            (await events.GetRunAsync(earlier.Run.RunId, default))!, HarnessStoreTestFixture.Event(90), false,
            "root_done", HarnessStoreTestFixture.Timestamp.AddSeconds(1)), default);
        Assert.Equal(HarnessCommitOutcome.Committed, finished.Outcome);
        var later = fixture.NewRun(2, 1, 1, 'e', 'f');
        await events.TryCreateRunAsync(later, default);
        var reader = new SqliteSubagentSnapshotReader(fixture.Options, fixture.PayloadStore);
        Assert.Equal(inherited, await reader.CountInheritedDetachedAsync(later.Run.RunId, default));
        var first = await reader.ReadInheritedDetachedAsync(later.Run.RunId, offset: 0, limit: 5, default);
        Assert.Equal(5, first.Count);
        Assert.All(first, entry =>
        {
            Assert.True(entry.Agent.Detached);
            Assert.Equal(earlier.Run.RunId, entry.Agent.RootRunId);
        });
        // The old fixed 64-row read returned nothing past its first window; offset 64 now pages
        // into the remaining rows, and the tail ends exactly at 70.
        var pastOldCap = await reader.ReadInheritedDetachedAsync(later.Run.RunId, offset: 64, limit: 5, default);
        Assert.Equal(5, pastOldCap.Count);
        Assert.Empty(first.Select(entry => entry.Agent.AgentId).Intersect(pastOldCap.Select(entry => entry.Agent.AgentId)));
        var tail = await reader.ReadInheritedDetachedAsync(later.Run.RunId, offset: 69, limit: 5, default);
        var last = Assert.Single(tail);
        Assert.DoesNotContain(last.Agent.AgentId, pastOldCap.Select(entry => entry.Agent.AgentId));
        Assert.Equal(earlier.Run.RunId, last.Agent.RootRunId);
        Assert.Empty(await reader.ReadInheritedDetachedAsync(later.Run.RunId, offset: 70, limit: 5, default));
    }
}
