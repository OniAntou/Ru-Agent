using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Core.Tests.Fakes;
using Xunit;

namespace RuAgent.Harness.Core.Tests;

/// <summary>
/// The Host captures the workspace baseline while the first model step runs. Tools wait
/// for it before they are prepared, and a stop during that wait records no request.
/// </summary>
public sealed partial class AgentRunCoordinatorTests
{
    [Fact]
    public async Task A_tool_is_not_prepared_until_the_dispatch_barrier_completes()
    {
        var model = new FakeModelStepRunner();
        model.Enqueue(ToolStep());
        var gateway = new FakeToolGateway();
        var store = new InMemoryHarnessEventStore();
        store.Seed(Run(new HarnessRunStatus(HarnessRunState.Running)));
        var coordinator = Coordinator(model, gateway, store);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        coordinator.SetToolDispatchBarrier(async token =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(token);
        });

        var step = coordinator.RunOneStepAsync(RunId(), CancellationToken.None);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // The model step finished while the barrier held; nothing was prepared or requested.
        Assert.Single(model.Requests);
        Assert.Empty(gateway.PreparedExecutions);
        Assert.DoesNotContain(store.Commits.SelectMany(commit => commit.Events),
            item => item.Kind == HarnessEventKind.ToolExecutionRequested);

        release.SetResult();
        var result = await step.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(HarnessRunState.Running, result.Run.State);
        Assert.Single(gateway.ExecuteAttempts);
    }

    [Fact]
    public async Task A_stop_while_waiting_for_the_dispatch_barrier_records_no_tool_request()
    {
        var model = new FakeModelStepRunner();
        model.Enqueue(ToolStep());
        var gateway = new FakeToolGateway();
        var store = new InMemoryHarnessEventStore();
        store.Seed(Run(new HarnessRunStatus(HarnessRunState.Running)));
        var coordinator = Coordinator(model, gateway, store);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        coordinator.SetToolDispatchBarrier(async token =>
        {
            entered.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
        });
        using var stop = new CancellationTokenSource();

        var step = coordinator.RunOneStepAsync(RunId(), stop.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        stop.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => step.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Empty(gateway.PreparedExecutions);
        Assert.Empty(gateway.ExecuteAttempts);
        Assert.DoesNotContain(store.Commits.SelectMany(commit => commit.Events),
            item => item.Kind == HarnessEventKind.ToolExecutionRequested);
    }
}
