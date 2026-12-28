using System.Text.Json;
using RuAgent.Protocol.Subagents;
using RuApp.Services;
using Xunit;
namespace RuApp.Tests;
public sealed class SubagentPresentationTests
{
    private static SubagentSummary Agent(string status, string? code = null, bool publish = true, bool detached = false) =>
        new("agent_one", "coding", "Fix the parser. Keep existing behavior.", false,
            [new("run_child", 1, status, 3, "provider", "model", "chat_completions", null, null)],
            publish ? [new(1, "run_child", status, code, null, null, false, null)] : [],
            Detached: detached);

    [Theory]
    [InlineData("running", null, true, SubagentGroup.Working, "Working")]
    [InlineData("created", null, false, SubagentGroup.Working, "Queued")]
    [InlineData("completed", null, false, SubagentGroup.Working, "Collecting result")]
    [InlineData("completed", null, true, SubagentGroup.Finished, "Done")]
    [InlineData("cancelled", null, true, SubagentGroup.Finished, "Stopped")]
    [InlineData("failed", "provider_error", true, SubagentGroup.Attention, "Failed")]
    [InlineData("waiting_workspace_trust", null, false, SubagentGroup.Attention, "Waiting on main agent")]
    [InlineData("waiting_input", null, false, SubagentGroup.Attention, "Waiting on main agent")]
    [InlineData("waiting_history_final", null, false, SubagentGroup.Working, "Saving history")]
    [InlineData("waiting_subagents", null, false, SubagentGroup.Attention, "Waiting on delegated work")]
    [InlineData("future_status", null, false, SubagentGroup.Attention, "Status unavailable")]
    [InlineData("completed", "collection_failed", true, SubagentGroup.Attention, "Result unavailable")]
    public void Grouping_keeps_stopped_failed_and_unpublished_work_distinct(string status, string? code,
        bool publish, SubagentGroup group, string label)
    {
        var row = SubagentPresentation.Row(Agent(status, code, publish));
        Assert.Equal(group, row.Group);
        Assert.Equal(label, row.Status);
        Assert.Equal("Fix the parser.", row.Title);
    }

    [Theory]
    [InlineData("running", true, false, "", "Subagent", "")]
    [InlineData("created", false, false, "Queued", "Queued · Subagent", "")]
    [InlineData("failed", true, false, "Failed", "Failed · Subagent", "")]
    [InlineData("completed", true, false, "", "Subagent", "")]
    [InlineData("cancelled", true, false, "Stopped", "Stopped · Subagent", "")]
    [InlineData("completed", true, true, "", "Subagent", "")]
    public void A_row_leads_its_second_line_with_what_the_section_does_not_say(string status, bool publish,
        bool detached, string highlight, string line, string glyph)
    {
        var row = SubagentPresentation.Row(Agent(status, publish: publish, detached: detached));
        Assert.Equal(highlight, row.Highlight);
        Assert.Equal(line, row.Highlight + row.Detail);
        Assert.Equal(glyph, row.StateGlyph);
    }

    [Fact]
    public void An_unavailable_detached_result_reads_as_needing_attention()
    {
        var row = SubagentPresentation.Row(Agent("completed", "collection_failed", detached: true));
        Assert.Equal("Result unavailable", row.Highlight);
        Assert.Equal("attention", row.HighlightTone);
    }

    [Fact]
    public void The_summary_card_lists_every_child_attention_first_then_working_then_finished()
    {
        var agents = new[]
        {
            Agent("completed") with { AgentId = "done_one" },
            Agent("running", publish: false) with { AgentId = "working_one" },
            Agent("failed", "provider_error") with { AgentId = "failed_one" },
            Agent("cancelled") with { AgentId = "stopped_one" },
            Agent("created", publish: false) with { AgentId = "queued_one" },
        };
        var snapshot = new SubagentListResponse("root_run", "running", "snapshot",
            agents, [], 0, new(0, 0, null, null, null, false));

        var rows = SubagentPresentation.CardRows(snapshot);

        Assert.Equal(["failed_one", "working_one", "queued_one", "done_one", "stopped_one"], rows.Select(row => row.AgentId));
        Assert.Equal([false, true, true, false, false], rows.Select(row => row.IsWorking));
        Assert.Empty(SubagentPresentation.CardRows(null));
    }

    [Fact]
    public void A_ticking_row_updates_its_duration_and_counts_in_place()
    {
        var row = SubagentPresentation.Row(Agent("running", publish: false));
        var later = SubagentPresentation.Row(Agent("running", publish: false));
        later.Elapsed = "4s";
        later.Counts = "2 steps";
        var changed = new List<string?>();
        row.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Assert.True(row.SameState(later));
        row.Refresh(later);

        Assert.Equal("4s", row.Elapsed);
        Assert.Equal("Subagent · 2 steps", row.Detail);
        Assert.Contains(nameof(row.Elapsed), changed);
        Assert.Contains(nameof(row.Detail), changed);
    }

    [Fact]
    public void Version_and_root_navigation_reject_stale_result_reads()
    {
        var state = new SubagentTreeModel();
        state.Bind("root_one");
        var agent = Agent("completed") with { Results = [new(1, "run_child", "completed", null, null, null, false, null),
            new(2, "run_child_2", "completed", null, null, null, false, null)] };
        state.Apply(state.BeginRead(), new("root_one", "running", "snapshot", [agent], [], 0, new(0,0,null,null,null,false)));
        Assert.False(state.SelectAgent("agent_other"));
        Assert.True(state.SelectAgent("agent_one"));
        var latest = state.BeginResultRead();
        Assert.True(state.IsCurrent(latest));
        Assert.True(state.SelectVersion(1));
        Assert.False(state.IsCurrent(latest));
        Assert.False(state.SelectVersion(3));
        var old = state.BeginResultRead();
        state.ShowList();
        Assert.False(state.IsCurrent(old));
        state.SelectAgent("agent_one");
        old = state.BeginResultRead();
        state.Bind("root_two");
        Assert.False(state.IsCurrent(old));
        Assert.Null(state.SelectedAgentId);
    }

    [Fact]
    public void A_row_reports_elapsed_time_steps_tokens_and_profile_only_when_supplied()
    {
        var start = new DateTimeOffset(2026, 11, 13, 8, 0, 0, TimeSpan.Zero);
        var running = Agent("running", publish: false) with
        {
            Profile = "builder",
            Attempts = [new("run_child", 1, "running", 3, "provider", "model", "chat_completions", null, null,
                new(12, 12, 30000, 4500, 34500, true), start.AddSeconds(-5), start)],
        };

        var live = SubagentPresentation.Row(running, start.AddSeconds(252));
        Assert.Equal("Fix the parser., Subagent (builder), Working, 4m 12s · 12 steps · 34.5k tokens", live.AutomationLabel);
        // Without a clock a live row is stable, so an unchanged snapshot renders the same text.
        Assert.Equal("Fix the parser., Subagent (builder), Working, 12 steps · 34.5k tokens", SubagentPresentation.Row(running).AutomationLabel);

        var done = Agent("completed") with
        {
            Attempts = [new("run_child", 1, "completed", 3, "provider", "model", "chat_completions", null, null, null,
                start, start, start.AddHours(1).AddMinutes(5))],
        };
        Assert.Equal("Fix the parser., Subagent, Done, 1h 05m", SubagentPresentation.Row(done, start.AddDays(1)).AutomationLabel);
        // An older Host sends no instants: the row falls back to role and state.
        Assert.Equal("Fix the parser., Subagent, Done", SubagentPresentation.Row(Agent("completed")).AutomationLabel);
    }

    [Fact]
    public void A_ticking_duration_updates_the_row_in_place()
    {
        var first = SubagentPresentation.Row(Agent("running", publish: false));
        var second = SubagentPresentation.Row(Agent("running", publish: false));
        var changed = new List<string?>();
        first.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Assert.True(first.SameState(second));
        first.Meta = "5s";

        Assert.Contains(nameof(SubagentRow.AutomationLabel), changed);
        Assert.True(first.SameState(second));
        Assert.False(first.SameState(SubagentPresentation.Row(Agent("failed"))));
    }

    [Fact]
    public void Polling_is_fast_while_work_is_live_slow_while_the_root_may_delegate_and_stops_when_settled()
    {
        static SubagentListResponse Snapshot(string root, params SubagentSummary[] agents) =>
            new("root", root, "snapshot", agents, [], 0, new(0, 0, null, null, null, false));

        Assert.Equal(SubagentPresentation.ActiveRefresh, SubagentPresentation.RefreshInterval(null));
        Assert.Equal(SubagentPresentation.ActiveRefresh, SubagentPresentation.RefreshInterval(Snapshot("running", Agent("running", publish: false))));
        // A finished attempt whose result is not published yet is still changing.
        Assert.Equal(SubagentPresentation.ActiveRefresh, SubagentPresentation.RefreshInterval(Snapshot("completed", Agent("completed", publish: false))));
        Assert.Equal(SubagentPresentation.IdleRefresh, SubagentPresentation.RefreshInterval(Snapshot("running", Agent("completed"))));
        Assert.Equal(SubagentPresentation.IdleRefresh, SubagentPresentation.RefreshInterval(Snapshot("completed", Agent("waiting_approval", publish: false))));
        Assert.Null(SubagentPresentation.RefreshInterval(Snapshot("completed", Agent("completed"), Agent("failed", "provider_error"))));
        // A queued follow-up creates a continuation on a later tick even though the snapshot
        // otherwise looks settled; the tree must not stop polling before that attempt appears.
        Assert.Equal(SubagentPresentation.ActiveRefresh, SubagentPresentation.RefreshInterval(Snapshot("completed",
            Agent("completed") with { Messages = new SubagentMessageSummary(1, 0, 0) })));
        // A failed/unread follow-up no longer starts anything, so the snapshot may settle.
        Assert.Null(SubagentPresentation.RefreshInterval(Snapshot("completed",
            Agent("completed") with { Messages = new SubagentMessageSummary(0, 1, 1, "subagent_attempt_limit") })));
        Assert.Null(SubagentPresentation.RefreshInterval(Snapshot("cancelled")));
        // A failed or cancelled attempt's result is published on a later Host tick.
        Assert.Equal(SubagentPresentation.IdleRefresh, SubagentPresentation.RefreshInterval(Snapshot("cancelled", Agent("cancelled", publish: false))));
        // An interrupted run can be recovered under the same run id.
        Assert.Equal(SubagentPresentation.IdleRefresh, SubagentPresentation.RefreshInterval(Snapshot("interrupted", Agent("completed"))));
        Assert.Equal(SubagentPresentation.IdleRefresh, SubagentPresentation.RefreshInterval(Snapshot("completed", Agent("interrupted"))));
    }

    [Fact]
    public void A_stopped_child_never_takes_the_done_mark()
    {
        Assert.NotEqual(SubagentPresentation.Row(Agent("completed")).StateGlyph,
            SubagentPresentation.Row(Agent("cancelled")).StateGlyph);
    }

    [Theory]
    [InlineData("running", true, false, true)]
    [InlineData("created", false, false, true)]
    [InlineData("waiting_history_final", false, false, true)]
    [InlineData("completed", false, false, false)]
    [InlineData("completed", true, false, false)]
    [InlineData("failed", true, false, false)]
    [InlineData("cancelled", true, false, false)]
    [InlineData("running", true, true, false)]
    public void Only_a_queued_or_working_child_that_is_not_cancelled_can_be_stopped(string status, bool publish, bool canceled, bool stoppable)
    {
        var agent = Agent(status, publish: publish, detached: true) with { Canceled = canceled };
        Assert.Equal(stoppable, SubagentPresentation.CanStop(agent));
    }

    [Fact]
    public void A_finished_detached_child_reads_as_done_with_no_background_label_or_result_ready()
    {
        var row = SubagentPresentation.Row(Agent("completed", detached: true));
        Assert.Equal("Fix the parser., Subagent, Done", row.AutomationLabel);
        Assert.Equal("", row.Highlight);
    }

    [Fact]
    public void A_child_waiting_on_approval_carries_its_tool_and_a_bounded_read_only_arguments_preview()
    {
        var arguments = JsonDocument.Parse("{\"command\":\"cargo test --all\",\"note\":\"" + new string('x', 400) + "\"}")
            .RootElement.Clone();
        var attempt = new SubagentAttemptSummary("run_child", 1, "waiting_approval", 3, "provider", "model",
            "chat_completions", null, new SubagentApprovalSummary("apr_1", "terminal_command", arguments));
        var agent = Agent("waiting_approval", publish: false) with { Attempts = [attempt] };

        var row = SubagentPresentation.Row(agent);
        Assert.Equal("Waiting on main agent", row.Status);
        Assert.True(row.HasApproval);
        Assert.StartsWith("terminal_command: ", row.Approval, StringComparison.Ordinal);
        Assert.Contains("cargo test --all", row.Approval, StringComparison.Ordinal);
        Assert.True(row.Approval.Length <= "terminal_command: ".Length + SubagentPresentation.MaxApprovalPreviewCharacters + 1);
        Assert.Contains("terminal_command", row.AutomationLabel, StringComparison.Ordinal);
        var cause = SubagentPresentation.ApprovalCause(agent);
        Assert.NotNull(cause);
        Assert.Contains("terminal_command", cause, StringComparison.Ordinal);
        // Truncated details never pretend to be the arguments, and a child with no pending
        // approval carries no approval line at all.
        var truncated = new SubagentApprovalSummary("apr_2", "apply_patch",
            JsonDocument.Parse("{\"error_code\":\"subagent_approval_details_too_large\"}").RootElement.Clone(), true);
        Assert.Equal("apply_patch: details too large to preview", SubagentPresentation.ApprovalDetail(truncated));
        Assert.Null(SubagentPresentation.ApprovalCause(Agent("waiting_approval", publish: false)));
        Assert.False(SubagentPresentation.Row(Agent("waiting_approval", publish: false)).HasApproval);
    }
}
