using RuAgent.Harness.Core.Context;
using RuAgent.Harness.Core.Prompting;
using Xunit;

namespace RuAgent.Harness.Core.Tests;

public sealed class AgentRecoveryWindowTests
{
    private static readonly RunId Run = new("run_" + new string('a', 32));

    [Fact]
    public async Task Inherited_base_larger_than_the_window_does_not_hide_the_runs_own_notes()
    {
        var notes = Notes();
        var inherited = Enumerable.Range(0, 600)
            .Select(i => ModelContextEntry.Text($"inherited-{i}", i + 10, ModelContextRole.User, "earlier history"))
            .ToArray();
        var source = new SnapshotSource(inherited, notes, newestRunLocal: notes[^1].Sequence);

        var context = await new AgentContextAssembler(source).AssembleAsync(Run, CancellationToken.None);

        Assert.Equal(notes[^1].Sequence, context.NewestRunLocalSequence);
        Assert.Equal(3, AgentRecoveryNotes.ConsecutiveNoteCount(context, AgentRecoveryKind.OutputTruncated));
        Assert.False(AgentRecoveryNotes.CanAdvise(context, AgentRecoveryKind.OutputTruncated));
    }

    [Fact]
    public void Without_a_run_local_anchor_the_largest_entry_sequence_sets_the_window()
    {
        var notes = Notes();
        var inherited = Enumerable.Range(0, 600)
            .Select(i => ModelContextEntry.Text($"inherited-{i}", i + 10, ModelContextRole.User, "earlier history"))
            .ToArray();
        var context = new ModelContextSnapshot(notes.Concat(inherited).ToArray(), ReadOnlyMemory<byte>.Empty);

        // A constructed snapshot keeps the historical rule; only a source that names the run's
        // own sequence domain moves the anchor.
        Assert.True(AgentRecoveryNotes.CanAdvise(context, AgentRecoveryKind.OutputTruncated));
    }

    private static ModelContextEntry[] Notes() =>
        Enumerable.Range(0, AgentRecoveryNotes.MaximumTruncatedNotes)
            .Select(i => ModelContextEntry.Text($"note-{i}", i + 1, ModelContextRole.System,
                AgentRecoveryNotes.BuildTruncatedNote()))
            .ToArray();

    private sealed class SnapshotSource(ModelContextEntry[] sessionBase, ModelContextEntry[] runLocal,
        long newestRunLocal) : IModelContextSource
    {
        public Task<ModelContextSourceSnapshot> LoadAsync(RunId runId, CancellationToken cancellationToken) =>
            Task.FromResult(new ModelContextSourceSnapshot(sessionBase, runLocal,
                newestRunLocalSequence: newestRunLocal));
    }
}
