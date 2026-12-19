using RuAgent.Harness.Core.Context;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Core.Prompting;
using RuAgent.Harness.Core.Tests.Fakes;
using Xunit;

namespace RuAgent.Harness.Core.Tests;

public sealed partial class ContextCompactionCoordinatorTests
{
    [Fact]
    public async Task A_user_trigger_on_a_large_window_compacts_history_the_window_tail_would_protect()
    {
        // A 1M window keeps a recent tail of 16% of its budget, about 160k tokens. Priced
        // against the window, the whole 60k history below is "recent" and nothing compacts,
        // so a 32k trigger could never bring the request back under it. The tail must be
        // priced against the budget the user's trigger implies.
        var model = new FakeModelStepRunner();
        model.Enqueue(new AssistantStep("done", Array.Empty<ModelToolCall>(), AssistantFinishReason.Stop, 16));
        var store = new InMemoryHarnessEventStore();
        store.Seed(Run());
        var history = Enumerable.Range(0, 6)
            .Select(index => ModelContextEntry.Text(
                $"history-{index}", index + 1, ModelContextRole.User, new string((char)('a' + index), 40_000)))
            .ToList();
        var current = ModelContextEntry.Text("current", 7, ModelContextRole.User, "current request");
        var source = new ReloadingSource(
            Snapshot([.. history, current]),
            Snapshot(
                ModelContextEntry.Summary(
                    "compact-test",
                    1,
                    "summarized history",
                    history.Select(entry => new ContextEntryRange(entry.SourceId, entry.Sequence, entry.Sequence)).ToArray()),
                current));
        var coordinator = new AgentRunCoordinator(model, new FakeToolGateway(), store, new AgentContextAssembler(source),
            new SequenceIdGenerator(), new IncrementingTimeProvider(Epoch), new ToolCallScheduler(), new TransientFrameBuffer(32),
            contextLimit: new StaticModelContextLimitProvider(1_000_000),
            contextBudgetPolicy: AgentRunCoordinator.CreateBudgetPolicy(triggerTokens: 32_000),
            promptContextProvider: new FakeSystemPromptContextProvider());

        var result = await coordinator.RunOneStepAsync(RunId(), CancellationToken.None);

        Assert.Null(result.ErrorCode);
        var compaction = Assert.Single(store.Commits, commit => commit.ContextCompaction is not null).ContextCompaction!;
        // Priced against the window, the tail protects everything but the one oldest unit
        // the planner always leaves eligible. Priced against the trigger, compaction covers
        // old history until the request reaches the scaled target.
        Assert.Equal(
            history.Take(4).Select(entry => entry.SourceId).Order(),
            compaction.CoveredRanges.Select(range => range.SourceId).Order());
    }
}
