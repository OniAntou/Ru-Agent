using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Core.Tests.Fakes;
using RuAgent.Protocol.Harness;
using Xunit;

namespace RuAgent.Harness.Core.Tests;

/// <summary>
/// A pre-refresh decision (R1 unusable finish, R2 tool dispatch, R3 commentary-only) commits
/// against the run version the step was admitted with. A concurrent /compact or /skill
/// advances that version while the model generates; the losing commit must redrive the run
/// like the post-refresh path does instead of letting run_version_conflict escape as a
/// terminal run_commit_conflict.
/// </summary>
public sealed partial class AgentRunCoordinatorTests
{
    [Fact]
    public async Task A_pre_refresh_truncation_hold_that_loses_its_commit_redrives_the_run()
    {
        var model = new FakeModelStepRunner();
        model.Enqueue(new AssistantStep("partial answer", [], AssistantFinishReason.Length, 16));
        model.Enqueue(new AssistantStep("partial answer", [], AssistantFinishReason.Length, 16));
        var inner = new InMemoryHarnessEventStore();
        inner.Seed(Run(new HarnessRunStatus(HarnessRunState.Running)));
        var store = new ConflictOnCommitStore(inner, HarnessEventKind.RunNoteAdded);
        var coordinator = Coordinator(model, new FakeToolGateway(), store);

        var result = await coordinator.RunOneStepAsync(RunId(), CancellationToken.None);

        Assert.Single(model.Requests);
        Assert.Equal("run_changed_during_generation", result.ErrorCode);
        Assert.Equal(HarnessRunState.Running, result.Run.State);
        Assert.DoesNotContain(inner.Commits.SelectMany(commit => commit.Events),
            item => item.Kind == HarnessEventKind.RunNoteAdded);
        var started = Assert.Single(inner.Commits.SelectMany(commit => commit.Events),
            item => item.Kind == HarnessEventKind.ModelStepStarted);
        var closed = Assert.Single(inner.Commits.SelectMany(commit => commit.Events),
            item => item.Kind == HarnessEventKind.ModelStepCompleted);
        Assert.Equal(SuppressedModelStep.SafeCode, closed.SafeCode);
        Assert.Equal(started.ModelStepId, closed.ModelStepId);

        // The next pass runs the step again and records the recovery note once.
        var retried = await coordinator.RunOneStepAsync(RunId(), CancellationToken.None);
        Assert.Equal(HarnessRunState.Running, retried.Run.State);
        Assert.Equal(2, model.Requests.Count);
        var note = Assert.Single(inner.Commits.SelectMany(commit => commit.Events),
            item => item.Kind == HarnessEventKind.RunNoteAdded);
        Assert.Equal("model_output_truncated", note.SafeCode);
    }

    [Fact]
    public async Task A_pre_refresh_commentary_hold_that_loses_its_commit_redrives_the_run()
    {
        var model = new FakeModelStepRunner();
        model.Enqueue(PhasedStep("Inspecting.", "commentary"));
        var inner = new InMemoryHarnessEventStore();
        inner.Seed(Run(new HarnessRunStatus(HarnessRunState.Running)));
        var store = new ConflictOnCommitStore(inner, HarnessEventKind.RunNoteAdded);
        var coordinator = Coordinator(model, new FakeToolGateway(), store);

        var result = await coordinator.RunOneStepAsync(RunId(), CancellationToken.None);

        Assert.Single(model.Requests);
        Assert.Equal("run_changed_during_generation", result.ErrorCode);
        Assert.Equal(HarnessRunState.Running, result.Run.State);
        Assert.DoesNotContain(inner.Commits.SelectMany(commit => commit.Events),
            item => item.Kind == HarnessEventKind.RunNoteAdded);
        Assert.DoesNotContain(inner.Commits.SelectMany(commit => commit.Payloads),
            payload => payload.Kind == HarnessPayloadKind.ModelContextNote);
        var closed = Assert.Single(inner.Commits.SelectMany(commit => commit.Events),
            item => item.Kind == HarnessEventKind.ModelStepCompleted);
        Assert.Equal(SuppressedModelStep.SafeCode, closed.SafeCode);
    }

    [Fact]
    public async Task A_pre_refresh_terminal_reply_failure_that_loses_its_commit_redrives_the_run()
    {
        var model = new FakeModelStepRunner();
        model.Enqueue(new AssistantStep("filtered", [], AssistantFinishReason.ContentFilter, 16));
        model.Enqueue(new AssistantStep("filtered", [], AssistantFinishReason.ContentFilter, 16));
        var inner = new InMemoryHarnessEventStore();
        inner.Seed(Run(new HarnessRunStatus(HarnessRunState.Running)));
        var store = new ConflictOnCommitStore(inner, HarnessEventKind.RunFailed);
        var coordinator = Coordinator(model, new FakeToolGateway(), store);

        var result = await coordinator.RunOneStepAsync(RunId(), CancellationToken.None);

        Assert.Single(model.Requests);
        Assert.Equal("run_changed_during_generation", result.ErrorCode);
        Assert.Equal(HarnessRunState.Running, result.Run.State);
        Assert.DoesNotContain(inner.Commits.SelectMany(commit => commit.Events),
            item => item.Kind == HarnessEventKind.RunFailed);
        var current = await inner.GetRunAsync(RunId(), CancellationToken.None);
        Assert.Equal(HarnessRunState.Running, current!.State);
        Assert.Null(current.TerminalErrorCode);
        var closed = Assert.Single(inner.Commits.SelectMany(commit => commit.Events),
            item => item.Kind == HarnessEventKind.ModelStepCompleted);
        Assert.Equal(SuppressedModelStep.SafeCode, closed.SafeCode);

        // The run is still runnable; the next pass reaches the same terminal decision and records it.
        var retried = await coordinator.RunOneStepAsync(RunId(), CancellationToken.None);
        Assert.Equal(HarnessRunState.Failed, retried.Run.State);
        Assert.Equal("model_content_filtered", retried.ErrorCode);
        Assert.Contains(inner.Commits.SelectMany(commit => commit.Events),
            item => item.Kind == HarnessEventKind.RunFailed && item.SafeCode == "model_content_filtered");
    }
}
