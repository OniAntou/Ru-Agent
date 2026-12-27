using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Core.Prompting;
using RuAgent.Harness.Core.Tests.Fakes;
using RuAgent.Protocol.Harness;
using Xunit;

namespace RuAgent.Harness.Core.Tests;

/// <summary>
/// The recovery branches that commit *before* the post-refresh decision (a model-repairable
/// rejection note, a provider-context-overflow recovery note, a terminal provider failure)
/// run while the model's step is already open. A concurrent /compact, /skill or recovery
/// writer advances the run version during generation; each branch must survive that race the
/// same way the pre/post-refresh decisions do: redrive, never escape as run_version_conflict.
/// </summary>
public sealed partial class AgentRunCoordinatorTests
{
    [Fact]
    public async Task A_model_repairable_recovery_note_that_loses_its_commit_redrives_the_run()
    {
        var model = new RecoveryThrowRunner(new StableError("model_tool_call_invalid"));
        var inner = new InMemoryHarnessEventStore();
        inner.Seed(Run(new HarnessRunStatus(HarnessRunState.Running)));
        var store = new ConflictOnCommitStore(inner, HarnessEventKind.RunNoteAdded);
        var coordinator = Coordinator(model, new FakeToolGateway(), store);

        var result = await coordinator.RunOneStepAsync(RunId(), CancellationToken.None);

        Assert.Equal("run_changed_during_generation", result.ErrorCode);
        Assert.Equal(HarnessRunState.Running, result.Run.State);
        Assert.Single(model.Requests);
        Assert.DoesNotContain(inner.Commits.SelectMany(commit => commit.Events),
            item => item.Kind == HarnessEventKind.RunNoteAdded);
        var started = Assert.Single(inner.Commits.SelectMany(commit => commit.Events),
            item => item.Kind == HarnessEventKind.ModelStepStarted);
        var closed = Assert.Single(inner.Commits.SelectMany(commit => commit.Events),
            item => item.Kind == HarnessEventKind.ModelStepCompleted);
        Assert.Equal(SuppressedModelStep.SafeCode, closed.SafeCode);
        Assert.Equal(started.ModelStepId, closed.ModelStepId);
        var current = await inner.GetRunAsync(RunId(), CancellationToken.None);
        Assert.Equal(HarnessRunState.Running, current!.State);
        Assert.Null(current.TerminalErrorCode);

        // The next pass re-runs the step; the retried commit now lands the recovery note.
        var retried = await coordinator.RunOneStepAsync(RunId(), CancellationToken.None);
        Assert.Equal(HarnessRunState.Running, retried.Run.State);
        Assert.Equal(2, model.Requests.Count);
        Assert.Contains(inner.Commits.SelectMany(commit => commit.Events),
            item => item.Kind == HarnessEventKind.RunNoteAdded && item.SafeCode == "model_tool_call_invalid");
    }

    [Fact]
    public async Task A_provider_transient_failure_after_a_concurrent_writer_still_fails_with_the_provider_code()
    {
        // FailAsync re-reads and retries after a version conflict, so one concurrent writer
        // (/compact, /skill) advancing the run while the provider is exhausted must not turn
        // the provider's named failure into a commit-conflict escape.
        var model = new RecoveryThrowRunner(new StableError("provider_rate_limited"));
        var inner = new InMemoryHarnessEventStore();
        inner.Seed(Run(new HarnessRunStatus(HarnessRunState.Running)));
        var store = new ConflictOnCommitStore(inner, HarnessEventKind.RunFailed);
        var coordinator = Coordinator(model, new FakeToolGateway(), store);

        var result = await coordinator.RunOneStepAsync(RunId(), CancellationToken.None);

        Assert.Equal("provider_rate_limited", result.ErrorCode);
        Assert.Equal(HarnessRunState.Failed, result.Run.State);
        Assert.Equal("provider_rate_limited", result.Run.TerminalErrorCode);
        var current = await inner.GetRunAsync(RunId(), CancellationToken.None);
        Assert.Equal(HarnessRunState.Failed, current!.State);
        Assert.Equal("provider_rate_limited", current.TerminalErrorCode);
        Assert.Contains(inner.Commits.SelectMany(commit => commit.Events),
            item => item.Kind == HarnessEventKind.RunFailed && item.SafeCode == "provider_rate_limited");
    }

    [Fact]
    public async Task A_provider_transient_failure_under_sustained_version_conflicts_redrives_instead_of_escaping()
    {
        // FailAsync re-reads and retries eight times. A writer that keeps advancing the run
        // on every retry (or a store that keeps refusing the failure transition) exhausts
        // that bound and throws run_version_conflict; the coordinator must turn that into a
        // redrive rather than let it escape as a terminal run_commit_conflict, keeping the
        // step from being left open.
        var model = new RecoveryThrowRunner(new StableError("provider_rate_limited"));
        var inner = new InMemoryHarnessEventStore();
        inner.Seed(Run(new HarnessRunStatus(HarnessRunState.Running)));
        var store = new AlwaysConflictOnKindStore(inner, HarnessEventKind.RunFailed);
        var coordinator = Coordinator(model, new FakeToolGateway(), store);

        var result = await coordinator.RunOneStepAsync(RunId(), CancellationToken.None);

        Assert.Equal("run_changed_during_generation", result.ErrorCode);
        Assert.Equal(HarnessRunState.Running, result.Run.State);
        var current = await inner.GetRunAsync(RunId(), CancellationToken.None);
        Assert.Equal(HarnessRunState.Running, current!.State);
        Assert.Null(current.TerminalErrorCode);
        Assert.DoesNotContain(inner.Commits.SelectMany(commit => commit.Events),
            item => item.Kind == HarnessEventKind.RunFailed);
        var started = Assert.Single(inner.Commits.SelectMany(commit => commit.Events),
            item => item.Kind == HarnessEventKind.ModelStepStarted);
        var closed = Assert.Single(inner.Commits.SelectMany(commit => commit.Events),
            item => item.Kind == HarnessEventKind.ModelStepCompleted);
        Assert.Equal(SuppressedModelStep.SafeCode, closed.SafeCode);
        Assert.Equal(started.ModelStepId, closed.ModelStepId);
    }

    private sealed class AlwaysConflictOnKindStore(IHarnessEventStore inner, HarnessEventKind kind) : IHarnessEventStore
    {
        public Task<CreateRunResult> TryCreateRunAsync(NewAgentRun request, CancellationToken cancellationToken) =>
            inner.TryCreateRunAsync(request, cancellationToken);

        public Task<AgentRun?> GetRunAsync(RunId runId, CancellationToken cancellationToken) =>
            inner.GetRunAsync(runId, cancellationToken);

        public IAsyncEnumerable<HarnessEventEnvelope> ReadEventsAsync(RunId runId, long afterSequence, CancellationToken cancellationToken) =>
            inner.ReadEventsAsync(runId, afterSequence, cancellationToken);

        public async Task<HarnessCommitResult> CommitAsync(HarnessCommit commit, CancellationToken cancellationToken)
        {
            if (commit.Events.Any(item => item.Kind == kind))
            {
                var current = await inner.GetRunAsync(commit.RunId, cancellationToken).ConfigureAwait(false);
                return HarnessCommitResult.VersionConflict(current!);
            }

            return await inner.CommitAsync(commit, cancellationToken).ConfigureAwait(false);
        }
    }

    private sealed class RecoveryThrowRunner(Exception failure) : IModelStepRunner
    {
        public List<ModelStepRequest> Requests { get; } = [];

        public Task<ModelStepResult> RunStepAsync(
            ModelStepRequest request,
            Func<AssistantDelta, ValueTask> publishDelta,
            CancellationToken cancellationToken)
        {
            Requests.Add(request);
            throw failure;
        }
    }

    private sealed class StableError : Exception, IStableStepError
    {
        private readonly string _code;

        public StableError(string code) : base(code) => _code = code;

        public string StepErrorCode => _code;
    }
}
