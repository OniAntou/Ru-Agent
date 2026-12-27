using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Context;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Core.Prompting;
using RuAgent.Harness.Core.Tests.Fakes;
using RuAgent.Protocol.Harness;
using Xunit;

namespace RuAgent.Harness.Core.Tests;

public sealed partial class ContextCompactionCoordinatorTests
{
    /// <summary>
    /// A provider context rejection compacts, then commits the recovery note and step
    /// completion on the run version it read before the model call. If a concurrent /compact
    /// or /skill advances the run while the model is rejecting the context, that commit loses
    /// the race; the recovery must close the started step and redrive instead of letting
    /// run_version_conflict escape the coordinator.
    /// </summary>
    [Fact]
    public async Task A_context_overflow_recovery_note_that_loses_its_commit_redrives_the_run()
    {
        var inner = new InMemoryHarnessEventStore();
        var seed = OverflowRun(); inner.Seed(seed);
        var source = new OverflowContextSource(inner, true);
        var model = new OverflowModel(1);
        var store = new ConflictOnRecoveryNoteStore(inner);
        var coordinator = new AgentRunCoordinator(model, new FakeToolGateway(), store, new AgentContextAssembler(source),
            new SequenceIdGenerator(), new IncrementingTimeProvider(Epoch), new ToolCallScheduler(), new TransientFrameBuffer(32),
            contextLimit: new StaticModelContextLimitProvider(10000),
            promptContextProvider: new FakeSystemPromptContextProvider());

        var result = await coordinator.RunOneStepAsync(seed.RunId, default);

        Assert.Equal("run_changed_during_generation", result.ErrorCode);
        Assert.Equal(HarnessRunState.Running, result.Run.State);
        Assert.Contains(inner.Commits, commit => commit.ContextCompaction is not null);
        Assert.DoesNotContain(inner.Commits.SelectMany(commit => commit.Events),
            item => item.Kind == HarnessEventKind.RunNoteAdded && item.SafeCode == "context_window_exceeded");
        var closed = Assert.Single(inner.Commits.SelectMany(commit => commit.Events),
            item => item.Kind == HarnessEventKind.ModelStepCompleted);
        Assert.Equal(SuppressedModelStep.SafeCode, closed.SafeCode);
        Assert.DoesNotContain(inner.Commits.SelectMany(commit => commit.Events),
            item => item.Kind == HarnessEventKind.RunFailed);

        // The next pass runs the model again; it accepts the compacted context now.
        var retried = await coordinator.RunOneStepAsync(seed.RunId, default);
        Assert.Equal(HarnessRunState.WaitingHistory, retried.Run.State);
        Assert.Equal(2, model.Calls);
    }

    /// <summary>Returns one version conflict for the first overflow recovery-note commit, then delegates.</summary>
    private sealed class ConflictOnRecoveryNoteStore(InMemoryHarnessEventStore inner) : IHarnessEventStore
    {
        private int _conflicted;

        public Task<CreateRunResult> TryCreateRunAsync(NewAgentRun request, CancellationToken cancellationToken) =>
            inner.TryCreateRunAsync(request, cancellationToken);

        public Task<AgentRun?> GetRunAsync(RunId runId, CancellationToken cancellationToken) =>
            inner.GetRunAsync(runId, cancellationToken);

        public IAsyncEnumerable<HarnessEventEnvelope> ReadEventsAsync(RunId runId, long afterSequence, CancellationToken cancellationToken) =>
            inner.ReadEventsAsync(runId, afterSequence, cancellationToken);

        public async Task<HarnessCommitResult> CommitAsync(HarnessCommit commit, CancellationToken cancellationToken)
        {
            if (commit.Events.Any(item => item.Kind == HarnessEventKind.RunNoteAdded
                    && item.SafeCode == "context_window_exceeded")
                && Interlocked.CompareExchange(ref _conflicted, 1, 0) == 0)
            {
                var current = await inner.GetRunAsync(commit.RunId, cancellationToken).ConfigureAwait(false);
                return HarnessCommitResult.VersionConflict(current!);
            }

            return await inner.CommitAsync(commit, cancellationToken).ConfigureAwait(false);
        }
    }
}
