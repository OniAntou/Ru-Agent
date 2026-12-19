using RuAgent.Harness.Core.Context;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Core.Prompting;
using RuAgent.Harness.Core.Tests.Fakes;
using RuAgent.Protocol.Harness;
using Xunit;

namespace RuAgent.Harness.Core.Tests;

public sealed partial class ContextCompactionCoordinatorTests
{
    [Fact]
    public async Task An_optional_compaction_waits_three_steps_after_the_latest_checkpoint()
    {
        // 3,200 tokens fits a 4,000 limit but sits over the trigger. Right after a checkpoint
        // that is about one step of growth: compacting again every step summarized the
        // summary and sent the model back to re-read what it had just been working on.
        var store = new InMemoryHarnessEventStore();
        store.Seed(Run());
        var model = new FittingPromptModel(3_200, new ContextTokenBreakdown(2_000, 0, 1_200));
        var source = new GrowingSource(
            ModelContextEntry.Summary("compact-prior", 1, "prior checkpoint", [new ContextEntryRange("h0", 1, 1)]),
            ModelContextEntry.Text("h1", 2, ModelContextRole.User, new string('a', 2_400)),
            ModelContextEntry.Text("h2", 3, ModelContextRole.User, new string('b', 2_400)),
            AssistantEntry("a1", 4),
            ModelContextEntry.Text("current", 5, ModelContextRole.User, "current request"));
        var compaction = SpacingCompaction(model, store, source);

        var waited = await PreflightAsync(compaction, model, source, Run());

        Assert.Null(waited.ErrorCode);
        Assert.Equal(0, model.CheckpointCalls);

        source.Add(AssistantEntry("a2", 6));
        source.Add(AssistantEntry("a3", 7));
        var compacted = await PreflightAsync(compaction, model, source, waited.Run);

        Assert.Null(compacted.ErrorCode);
        Assert.Equal(1, model.CheckpointCalls);
        Assert.Single(store.Commits, commit => commit.ContextCompaction is not null);
    }

    [Fact]
    public async Task A_failed_optional_checkpoint_leaves_its_code_and_waits_three_steps()
    {
        // A proactive checkpoint that cannot be made leaves the run working. It used to be
        // tried again on the next step, two calls each time, and leave no code behind.
        var store = new InMemoryHarnessEventStore();
        store.Seed(Run());
        var model = new FittingPromptModel(3_200, new ContextTokenBreakdown(2_000, 0, 1_200),
            checkpointError: "checkpoint_incomplete");
        var source = new GrowingSource(
            ModelContextEntry.Text("h1", 1, ModelContextRole.User, new string('a', 2_400)),
            ModelContextEntry.Text("h2", 2, ModelContextRole.User, new string('b', 2_400)),
            ModelContextEntry.Text("current", 3, ModelContextRole.User, "current request"));
        var compaction = SpacingCompaction(model, store, source);

        var failed = await PreflightAsync(compaction, model, source, Run());

        Assert.Null(failed.ErrorCode);
        Assert.Equal(2, model.CheckpointCalls);
        Assert.Single(store.Commits.SelectMany(commit => commit.Events),
            evt => evt.Kind == HarnessEventKind.RunNoteAdded && evt.SafeCode == "checkpoint_incomplete");

        source.Add(AssistantEntry("a1", 4));
        var waited = await PreflightAsync(compaction, model, source, failed.Run);

        Assert.Null(waited.ErrorCode);
        Assert.Equal(2, model.CheckpointCalls);

        source.Add(AssistantEntry("a2", 5));
        source.Add(AssistantEntry("a3", 6));
        var retried = await PreflightAsync(compaction, model, source, waited.Run);

        Assert.Null(retried.ErrorCode);
        Assert.Equal(4, model.CheckpointCalls);
        Assert.NotEqual(HarnessRunState.Failed, retried.Run.State);
    }

    private static ModelContextEntry AssistantEntry(string id, long sequence) =>
        ModelContextEntry.Assistant(id, sequence,
            new AssistantStep("working", Array.Empty<ModelToolCall>(), AssistantFinishReason.Stop, 0));

    private static AgentRunCompaction SpacingCompaction(
        FittingPromptModel model, InMemoryHarnessEventStore store, GrowingSource source) =>
        new(store, new AgentContextAssembler(source), new SequenceIdGenerator(), new IncrementingTimeProvider(Epoch),
            new StaticModelContextLimitProvider(4_000), AgentRunCoordinator.CreateBudgetPolicy(),
            summarizer: model, promptContextProvider: new FakeSystemPromptContextProvider());

    private static async Task<AgentRunCompaction.ContextPreflightResult> PreflightAsync(
        AgentRunCompaction compaction, FittingPromptModel model, GrowingSource source, AgentRun run)
    {
        var context = await new AgentContextAssembler(source).AssembleAsync(run.RunId, default);
        var prompts = new FakeSystemPromptContextProvider();
        return await compaction.PreflightContextAsync(run, context, default, async (current, snapshot, ct) =>
        {
            var request = new ModelStepRequest(current.RunId, new ModelStepId("step_" + new string('9', 32)), snapshot,
                await prompts.BuildAsync(current, snapshot, ct), current.Preset, current.PolicySnapshotVersion,
                current.PolicySnapshotSha256);
            return request.WithPreparation(await model.PrepareAsync(request, ct));
        });
    }

    private sealed class GrowingSource(params ModelContextEntry[] entries) : IModelContextSource
    {
        private readonly List<ModelContextEntry> _entries = [.. entries];

        public void Add(ModelContextEntry entry) => _entries.Add(entry);

        public Task<ModelContextSourceSnapshot> LoadAsync(RunId runId, CancellationToken cancellationToken) =>
            Task.FromResult(new ModelContextSourceSnapshot(Array.Empty<ModelContextEntry>(), _entries.ToArray()));
    }
}
