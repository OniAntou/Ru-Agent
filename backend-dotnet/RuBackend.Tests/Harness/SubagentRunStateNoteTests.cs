using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Subagents;
using RuAgent.Protocol.Subagents;
using RuBackend.Harness.Subagents;
using Xunit;

namespace RuBackend.Tests.Harness;

public sealed class SubagentRunStateNoteTests
{
    [Fact]
    public void A_settled_detached_child_names_its_result_version()
    {
        var note = SubagentRunStateNote.Describe(
        [
            new("agent_review", SubagentRole.Review, "completed", 2, HarnessRunState.Completed),
            new("agent_working", SubagentRole.Coding, "working"),
            new("agent_failed", SubagentRole.Review, "failed", 1, HarnessRunState.Failed),
        ]);

        Assert.Equal("detached from earlier runs in this session: "
            + "agent_review (Review, completed, result v2 completed), "
            + "agent_working (Coding, working), "
            + "agent_failed (Review, failed, result v1 failed)", note);
    }

    [Fact]
    public void A_child_without_a_result_keeps_only_its_activity()
    {
        var note = SubagentRunStateNote.Describe(
            [new("agent_one", SubagentRole.Review, "completed")]);

        Assert.Equal("detached from earlier runs in this session: agent_one (Review, completed)", note);
    }

    [Fact]
    public void The_note_is_bounded_and_reports_omitted_children()
    {
        var facts = Enumerable.Range(1, SubagentRunStateNote.MaxFacts + 1)
            .Select(index => new SubagentRunStateFact(
                $"agent_{index:D2}", SubagentRole.Review, "working"))
            .ToArray();

        var note = SubagentRunStateNote.Describe(facts, more: true);

        Assert.NotNull(note);
        Assert.Contains("agent_01", note, StringComparison.Ordinal);
        Assert.DoesNotContain("agent_09", note, StringComparison.Ordinal);
        Assert.EndsWith(", …", note, StringComparison.Ordinal);
    }

    [Fact]
    public void No_detached_child_means_no_note()
    {
        Assert.Null(SubagentRunStateNote.Describe([]));
        Assert.Null(SubagentRunStateNote.Describe(null));
    }

    [Fact]
    public void A_named_child_carries_its_name_next_to_the_agent_id()
    {
        var note = SubagentRunStateNote.Describe(
            [new("agent_one", SubagentRole.Review, "working", Name: "researcher")]);

        Assert.Equal("detached from earlier runs in this session: agent_one (name=researcher, Review, working)", note);
    }

    [Fact]
    public void Followup_failures_and_waiting_counts_are_named_in_the_fact()
    {
        var note = SubagentRunStateNote.Describe(
        [
            new("agent_one", SubagentRole.Coding, "failed", null, null,
                new SubagentMessageStatus(0, 0, 1, "subagent_attempt_limit")),
            new("agent_two", SubagentRole.Review, "completed", null, null,
                new SubagentMessageStatus(1, 2, 0)),
        ]);

        Assert.Equal("detached from earlier runs in this session: "
            + "agent_one (Coding, failed, 1 follow-up failed: subagent_attempt_limit), "
            + "agent_two (Review, completed, 1 pending follow-up, 2 unread follow-ups)", note);
    }

    [Fact]
    public void Empty_or_malformed_followup_state_adds_no_unsafe_text()
    {
        Assert.Null(SubagentRunStateNote.DescribeFollowUps(null));
        Assert.Null(SubagentRunStateNote.DescribeFollowUps(SubagentMessageStatus.Empty));
        Assert.Equal("1 follow-up failed",
            SubagentRunStateNote.DescribeFollowUps(new SubagentMessageStatus(0, 0, 1, "bad code")));
        Assert.Equal("2 pending follow-ups",
            SubagentRunStateNote.DescribeFollowUps(new SubagentMessageStatus(2, 0, 0)));
    }
}
