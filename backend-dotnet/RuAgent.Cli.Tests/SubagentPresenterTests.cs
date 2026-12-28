using RuAgent.Cli.Subagents;
using RuAgent.Protocol.Subagents;
using Xunit;

namespace RuAgent.Cli.Tests;

public sealed class SubagentPresenterTests
{
    [Fact]
    public void Every_child_is_detached_so_none_is_labelled_background_and_its_result_names_apply_state()
    {
        var snapshot = new SubagentListResponse("run_root", "completed", "snap",
            [new("agent_one", "coding", "Fix the parser.", false,
                [new("run_child", 1, "completed", 3, "provider", "model", "chat_completions", null, null)],
                [new(2, "run_child", "completed", null, null, null, false, null)], Detached: true)],
            [], 0, new(0, 0, null, null, null, false));

        var lines = SubagentPresenter.Lines(snapshot).ToArray();

        Assert.Contains(lines, line => line.Contains("agent_one · completed", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.Contains("background", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.Contains("Result 2: completed · apply unapplied", StringComparison.Ordinal));
    }

    [Fact]
    public void An_attached_child_keeps_its_existing_line()
    {
        var snapshot = new SubagentListResponse("run_root", "completed", "snap",
            [new("agent_one", "review", "Check tests.", false,
                [new("run_child", 1, "completed", 3, "provider", "model", "chat_completions", null, null)],
                [new(1, "run_child", "completed", null, null, null, false, null)])],
            [], 0, new(0, 0, null, null, null, false));

        var line = Assert.Single(SubagentPresenter.Lines(snapshot), value => value.Contains("agent_one", StringComparison.Ordinal));

        Assert.Equal("  agent_one · read-only · completed · model", line);
    }

    [Fact]
    public void Named_shared_workspace_child_shows_its_name_and_mode()
    {
        var snapshot = new SubagentListResponse("run_root", "running", "snap",
            [new("agent_one", "coding", "Do work", false,
                [new("run_child", 1, "running", 3, "provider", "model", "chat_completions", null, null)],
                [], Detached: true, Name: "researcher", Workspace: "shared")],
            [], 0, new(0, 0, null, null, null, false));

        var line = Assert.Single(SubagentPresenter.Lines(snapshot), value => value.Contains("agent_one", StringComparison.Ordinal));

        Assert.Equal("  agent_one · researcher · running · model · shared workspace", line);
    }

    [Fact]
    public void Followup_state_is_reported_when_messages_are_pending_or_failed()
    {
        var snapshot = new SubagentListResponse("run_root", "completed", "snap",
            [new("agent_one", "review", "Check tests.", false,
                [new("run_child", 1, "failed", 3, "provider", "model", "chat_completions", null, null)],
                [], Messages: new SubagentMessageSummary(1, 2, 1, "subagent_attempt_limit"))],
            [], 0, new(0, 0, null, null, null, false));

        var line = Assert.Single(SubagentPresenter.Lines(snapshot), value => value.Contains("Follow-ups", StringComparison.Ordinal));

        Assert.Equal("    Follow-ups: 1 pending · 2 unread · 1 failed (subagent_attempt_limit)", line);
    }
}
