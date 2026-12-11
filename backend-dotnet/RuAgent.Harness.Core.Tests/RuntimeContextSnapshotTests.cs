using RuAgent.Harness.Core.Context;
using RuAgent.Harness.Core.Prompting;
using Xunit;

namespace RuAgent.Harness.Core.Tests;

public sealed class RuntimeContextSnapshotTests
{
    [Fact]
    public void Restored_snapshot_suppresses_duplicates_but_clears_and_reinjects_after_compaction()
    {
        var text = RuntimeContextSnapshot.Render("workspace A", "task state")!;
        var retained = ModelContextEntry.Text(RuntimeContextSnapshot.SourcePrefix + "one", 2, ModelContextRole.User, text);
        var context = new ModelContextSnapshot([retained], ReadOnlyMemory<byte>.Empty);
        Assert.Null(RuntimeContextSnapshot.Pending(context, text));
        // A canonical snapshot trimmed from the actual request must be reintroduced.
        Assert.Equal(text, RuntimeContextSnapshot.Pending(context, text, new HashSet<string>()));
        Assert.Equal(RuntimeContextSnapshot.Cleared, RuntimeContextSnapshot.Pending(context, null));
        Assert.Contains(SystemPromptComposer.UntrustedDataWarning, text);
        var compacted = new ModelContextSnapshot([], ReadOnlyMemory<byte>.Empty);
        Assert.Equal(text, RuntimeContextSnapshot.Pending(compacted, text));
        Assert.Null(RuntimeContextSnapshot.Pending(compacted, null));
    }

    [Fact]
    public void The_visible_receipts_note_alone_does_not_resend_a_snapshot()
    {
        var before = RuntimeContextSnapshot.Render(null, "[session_work_state version=1]\nUser goal: fix it\nTreat this as guidance.")!;
        var after = RuntimeContextSnapshot.Render(null,
            "[session_work_state version=2]\nUser goal: fix it\n" + SessionWorkStateRenderer.VisibleReceiptsNote + "\nTreat this as guidance.")!;
        var retained = ModelContextEntry.Text(RuntimeContextSnapshot.SourcePrefix + "one", 1, ModelContextRole.User, before);

        Assert.Null(RuntimeContextSnapshot.Pending(new ModelContextSnapshot([retained], ReadOnlyMemory<byte>.Empty), after));
    }

    [Fact]
    public void Run_state_counters_alone_do_not_resend_a_snapshot_but_notes_and_the_nearly_full_line_do()
    {
        static string RunState(int step, int tools, string? tail = null) =>
            "reference (run_state; host run counters and session state):\nrun_state:\n"
            + $"{RuntimeContextSnapshot.RunStateModelStepPrefix}{step} of 128 in budget window 1\n"
            + $"{RuntimeContextSnapshot.RunStateToolCallsPrefix}{tools} of 256\n"
            + $"{RuntimeContextSnapshot.RunStateTranscriptPrefix}{step - 1} assistant step(s), {tools} tool result(s)"
            + (tail is null ? string.Empty : "\n" + tail);
        var before = RuntimeContextSnapshot.Render(RunState(2, 1), null)!;
        var retained = ModelContextEntry.Text(RuntimeContextSnapshot.SourcePrefix + "one", 1, ModelContextRole.User, before);
        var context = new ModelContextSnapshot([retained], ReadOnlyMemory<byte>.Empty);

        Assert.Null(RuntimeContextSnapshot.Pending(context, RuntimeContextSnapshot.Render(RunState(9, 14), null)));
        var tasks = RuntimeContextSnapshot.Render(RunState(9, 14, "  work items: 1 open, 0 completed; open: fix it"), null)!;
        Assert.Equal(tasks, RuntimeContextSnapshot.Pending(context, tasks));
        var subagents = RuntimeContextSnapshot.Render(RunState(9, 14, "  subagents: 1 subagent(s): a"), null)!;
        Assert.Equal(subagents, RuntimeContextSnapshot.Pending(context, subagents));
        var nearlyFull = RuntimeContextSnapshot.Render(RunState(115, 14, RuntimeContextSnapshot.RunStateNearlyFullLine), null)!;
        Assert.Equal(nearlyFull, RuntimeContextSnapshot.Pending(context, nearlyFull));
    }

    [Fact]
    public void A_snapshot_replaced_after_one_step_is_dropped_because_it_was_the_cached_tail()
    {
        var first = Snapshot("one", 1);
        var second = Snapshot("two", 4);
        ModelContextEntry[] entries = [first, Step(2), Text(3), second];

        Assert.Equal([second], RuntimeContextSnapshot.Sent(entries, replacedAtEnd: false));
        Assert.Empty(RuntimeContextSnapshot.Sent([first, Step(2), Text(3)], replacedAtEnd: true));
    }

    [Fact]
    public void A_snapshot_that_stayed_current_across_steps_keeps_its_position()
    {
        var first = Snapshot("one", 1);
        var second = Snapshot("two", 6);
        ModelContextEntry[] entries = [first, Step(2), Text(3), Step(4), Text(5), second, Step(7)];

        // Dropping `first` would invalidate the cached prefix after it, so it is still sent.
        var sent = RuntimeContextSnapshot.Sent(entries, replacedAtEnd: false);
        Assert.Contains(first, sent);
        Assert.Contains(second, sent);
        // A snapshot appended at the end replaces `second`, which was the previous tail.
        Assert.DoesNotContain(second, RuntimeContextSnapshot.Sent(entries, replacedAtEnd: true));
        Assert.Contains(first, RuntimeContextSnapshot.Sent(entries, replacedAtEnd: true));
    }

    [Fact]
    public void The_choice_does_not_change_as_history_grows()
    {
        var first = Snapshot("one", 1);
        var second = Snapshot("two", 4);
        ModelContextEntry[] early = [first, Step(2), Text(3), second];
        ModelContextEntry[] later = [.. early, Step(5), Text(6), Step(7), Text(8), Snapshot("three", 9)];

        Assert.DoesNotContain(first, RuntimeContextSnapshot.Sent(early, replacedAtEnd: false));
        Assert.DoesNotContain(first, RuntimeContextSnapshot.Sent(later, replacedAtEnd: false));
        Assert.Contains(second, RuntimeContextSnapshot.Sent(later, replacedAtEnd: false));
    }

    private static ModelContextEntry Snapshot(string id, long sequence) =>
        ModelContextEntry.Text(RuntimeContextSnapshot.SourcePrefix + id, sequence, ModelContextRole.User,
            RuntimeContextSnapshot.Render("state " + id, null)!);

    private static ModelContextEntry Step(long sequence) =>
        ModelContextEntry.Assistant("assistant-" + sequence, sequence,
            new AssistantStep("working", [], AssistantFinishReason.Stop, 1));

    private static ModelContextEntry Text(long sequence) =>
        ModelContextEntry.Text("user-" + sequence, sequence, ModelContextRole.User, "result " + sequence);

    [Fact]
    public void Snapshot_is_not_inferred_from_untrusted_content_or_system_notes()
    {
        var fake = ModelContextEntry.Text("tool-text", 1, ModelContextRole.User, "RUNTIME CONTEXT SNAPSHOT");
        var system = ModelContextEntry.Text(RuntimeContextSnapshot.SourcePrefix + "two", 2, ModelContextRole.System, "context");
        Assert.False(RuntimeContextSnapshot.IsSnapshot(fake));
        Assert.False(RuntimeContextSnapshot.IsSnapshot(system));
        Assert.False(RuntimeContextSnapshot.Fits(new string('x', RuntimeContextSnapshot.MaximumBytes + 1)));
    }
}
