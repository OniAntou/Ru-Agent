using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Persistence;
using RuAgent.Harness.Persistence.Subagents;
using RuAgent.Protocol.Subagents;
using RuBackend.Harness;
using RuBackend.Harness.Subagents;
using Xunit;

namespace RuBackend.Tests.Harness;

public sealed partial class SubagentCancellationTests
{
    [Fact]
    public async Task Interrupt_cleanup_failure_is_named_and_leaves_the_child_uncanceled()
    {
        await using var fixture = await BackendHarnessTestFixture.CreateAsync();
        var root = await fixture.SeedRunAsync(new(HarnessRunState.Running));
        var agents = new SqliteSubagentStore(fixture.Options, fixture.PayloadStore);
        var child = new AgentRun(new("run_" + new string('b', 32)), new(new string('b', 32)), root.Run.WorkspaceId,
            new(HarnessRunState.Created), 0, 1, 1, 0, 0, root.Run.Preset, root.Run.PolicySnapshotVersion,
            root.Run.PolicySnapshotSha256, BackendHarnessTestFixture.Timestamp, BackendHarnessTestFixture.Timestamp);
        await agents.CreateAsync(new("agent_one", root.Run.RunId, "spawn_one", SubagentRole.Review,
            new(child, [new(new("evt_" + Guid.NewGuid().ToString("N")), HarnessEventKind.RunStateChanged)], [], [],
                new(new string('a', 64), new string('b', 64), 1))), default);
        var cancellation = new SubagentCancellationCoordinator(fixture.EventStore, agents, new ThrowingCleanup(), new SystemTimeProvider());
        var error = await Assert.ThrowsAsync<HarnessStoreException>(() =>
            cancellation.InterruptAsync(root.Run.RunId, "agent_one", default));
        Assert.Equal("subagent_interrupt_incomplete", error.Code);
        // Soft interrupt never tombstones; the attempt stays unsettled so a later interrupt can retry.
        Assert.False(Assert.Single(await agents.ListAsync(root.Run.RunId, default)).Canceled);
        Assert.False((await fixture.EventStore.GetRunAsync(child.RunId, default))!.State.IsTerminal());
    }

    private sealed class ThrowingCleanup : IAgentRuntimeRunCleanup
    {
        public Task CancelAndRemoveRunAsync(RunId runId, CancellationToken ct) =>
            throw new InvalidOperationException("fixture_cleanup_failure");
    }
}
