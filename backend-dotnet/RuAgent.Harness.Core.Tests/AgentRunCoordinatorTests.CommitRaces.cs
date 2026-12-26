using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Core.Steering;
using RuAgent.Harness.Core.Tests.Fakes;
using RuAgent.Protocol.Harness;
using Xunit;

namespace RuAgent.Harness.Core.Tests;

/// <summary>
/// Losing an optimistic commit race before a step dispatches is not a run failure: the
/// step was recorded against a version another writer advanced (a compaction or skill
/// command, recovery), so the pass re-reads the run and the next pass decides again. A
/// conflict after a tool executed must stay a failure instead: there is no receipt to
/// retry the dispatch from.
/// </summary>
public sealed partial class AgentRunCoordinatorTests
{
    [Fact]
    public async Task A_version_conflict_before_the_model_step_redrives_the_run()
    {
        var model = new FakeModelStepRunner();
        model.Enqueue(FinalStep("done"));
        var inner = new InMemoryHarnessEventStore();
        inner.Seed(Run(new HarnessRunStatus(HarnessRunState.Running)));
        var store = new ConflictOnCommitStore(inner, HarnessEventKind.ModelStepStarted);
        var coordinator = Coordinator(model, new FakeToolGateway(), store);

        var result = await coordinator.RunOneStepAsync(RunId(), CancellationToken.None);

        Assert.Equal("run_changed_during_generation", result.ErrorCode);
        Assert.Equal(HarnessRunState.Running, result.Run.State);
        Assert.Empty(model.Requests);
        Assert.Empty(inner.Commits);
        var current = await inner.GetRunAsync(RunId(), CancellationToken.None);
        Assert.Equal(HarnessRunState.Running, current!.State);
        Assert.Null(current.TerminalErrorCode);
    }

    [Fact]
    public async Task A_version_conflict_before_a_tool_dispatches_redrives_without_executing_it()
    {
        var model = new FakeModelStepRunner();
        model.Enqueue(ToolStep());
        var gateway = new FakeToolGateway();
        var activities = new RecordingActivitySink();
        var inner = new InMemoryHarnessEventStore();
        inner.Seed(Run(new HarnessRunStatus(HarnessRunState.Running)));
        var store = new ConflictOnCommitStore(inner, HarnessEventKind.ModelStepCompleted);
        var coordinator = Coordinator(model, gateway, store, activitySink: activities);

        var result = await coordinator.RunOneStepAsync(RunId(), CancellationToken.None);

        Assert.Equal("run_changed_during_generation", result.ErrorCode);
        Assert.Equal(HarnessRunState.Running, result.Run.State);
        Assert.Empty(gateway.ExecuteAttempts);
        // The step was not recorded, so its narration row must not be published either:
        // the next pass writes it once from the retried step. (The model-step running
        // row published before the model call is expected.)
        Assert.DoesNotContain(activities.Activities, item => item.Kind == AgentActivityKind.Narration);
        Assert.DoesNotContain(
            inner.Commits.SelectMany(commit => commit.Events),
            item => item.Kind == HarnessEventKind.RunFailed);
        var current = await inner.GetRunAsync(RunId(), CancellationToken.None);
        Assert.Equal(HarnessRunState.Running, current!.State);
        Assert.Null(current.TerminalErrorCode);
    }

    [Fact]
    public async Task A_steer_continue_narration_is_published_only_after_its_commit()
    {
        var model = new FakeModelStepRunner();
        model.Enqueue(FinalStep("Parser fixed."));
        model.Enqueue(FinalStep("Parser fixed."));
        var activities = new RecordingActivitySink();
        var inner = new InMemoryHarnessEventStore();
        inner.Seed(Run(new HarnessRunStatus(HarnessRunState.Running)));
        var steers = new FakeSteerInbox(inner);
        steers.ArrivesDuringNextStep.Add(new DeliveredSteer(SteerId, "Also update the changelog"));
        var store = new ConflictOnCommitStore(inner, HarnessEventKind.ModelStepCompleted);
        var coordinator = Coordinator(model, new FakeToolGateway(), store, activitySink: activities, steerInbox: steers);

        var conflicted = await coordinator.RunOneStepAsync(RunId(), CancellationToken.None);

        // The steer-continue step lost its commit. Its narration must stay unpublished: durable
        // replay stores no step for it, and the retried pass publishes the row instead.
        Assert.Equal("run_changed_during_generation", conflicted.ErrorCode);
        Assert.Equal(HarnessRunState.Running, conflicted.Run.State);
        Assert.DoesNotContain(activities.Activities, item => item.Kind == AgentActivityKind.Narration);
        Assert.DoesNotContain(inner.Commits.SelectMany(commit => commit.Events),
            item => item.Kind == HarnessEventKind.ModelStepCompleted
                && item.SafeCode != SuppressedModelStep.SafeCode);

        // The retried pass runs while another steer is pending, so it takes the same narration
        // path; its commit succeeds and its narration is published exactly once.
        Assert.Single(await steers.DeliverAsync(RunId(), Epoch, CancellationToken.None));
        steers.ArrivesDuringNextStep.Add(new DeliveredSteer(SteerId, "And the changelog"));
        var retried = await coordinator.RunOneStepAsync(RunId(), CancellationToken.None);

        Assert.Equal(HarnessRunState.Running, retried.Run.State);
        Assert.Single(inner.Commits.SelectMany(commit => commit.Events),
            item => item.Kind == HarnessEventKind.ModelStepCompleted
                && item.SafeCode != SuppressedModelStep.SafeCode);
        var narration = Assert.Single(activities.Activities, item => item.Kind == AgentActivityKind.Narration);
        Assert.Equal("Parser fixed.", narration.Detail);
    }

    [Fact]
    public async Task A_suppressed_step_closes_its_started_step_so_the_boundary_is_not_left_open()
    {
        var model = new FakeModelStepRunner();
        model.Enqueue(FinalStep("Parser fixed."));
        var inner = new InMemoryHarnessEventStore();
        inner.Seed(Run(new HarnessRunStatus(HarnessRunState.Running)));
        var steers = new FakeSteerInbox(inner);
        steers.ArrivesDuringNextStep.Add(new DeliveredSteer(SteerId, "Also update the changelog"));
        var store = new ConflictOnCommitStore(inner, HarnessEventKind.ModelStepCompleted);
        var coordinator = Coordinator(model, new FakeToolGateway(), store, steerInbox: steers);

        var conflicted = await coordinator.RunOneStepAsync(RunId(), CancellationToken.None);

        Assert.Equal("run_changed_during_generation", conflicted.ErrorCode);
        var started = Assert.Single(inner.Commits.SelectMany(commit => commit.Events),
            item => item.Kind == HarnessEventKind.ModelStepStarted);
        var closed = Assert.Single(inner.Commits.SelectMany(commit => commit.Events),
            item => item.Kind == HarnessEventKind.ModelStepCompleted);
        Assert.Equal(SuppressedModelStep.SafeCode, closed.SafeCode);
        Assert.Equal(started.ModelStepId, closed.ModelStepId);
    }

    /// <summary>Returns one version conflict for the first commit carrying the event kind, then delegates.</summary>
    private sealed class ConflictOnCommitStore(IHarnessEventStore inner, HarnessEventKind kind) : IHarnessEventStore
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
            if (commit.Events.Any(item => item.Kind == kind)
                && Interlocked.CompareExchange(ref _conflicted, 1, 0) == 0)
            {
                var current = await inner.GetRunAsync(commit.RunId, cancellationToken).ConfigureAwait(false);
                return HarnessCommitResult.VersionConflict(current!);
            }

            return await inner.CommitAsync(commit, cancellationToken).ConfigureAwait(false);
        }
    }
}
