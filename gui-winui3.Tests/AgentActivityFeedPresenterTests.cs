using RuAgent.Client;
using RuAgent.Protocol.Harness;
using RuApp.Models;
using RuApp.Services;
using System.Collections.ObjectModel;
using Xunit;

namespace RuApp.Tests;

public sealed class AgentActivityFeedPresenterTests
{
    [Fact]
    public void New_activity_is_appended_in_arrival_order_and_replays_update_the_same_item()
    {
        var presenter = new AgentActivityFeedPresenter();
        var rows = new List<AgentActivityItem>();

        var first = presenter.Apply(Activity("first"), rows);
        var second = presenter.Apply(Activity("second"), rows);
        var replay = presenter.Apply(Activity("first") with { State = AgentActivityState.Completed }, rows);

        Assert.Equal(new[] { "first", "second" }, rows.Select(item => item.ActivityId));
        Assert.True(first!.Value.Added);
        Assert.True(second!.Value.Added);
        Assert.False(replay!.Value.Added);
        Assert.Same(first.Value.Item, replay.Value.Item);
        presenter.Apply(Activity("first") with { State = AgentActivityState.Completed }, rows);
        Assert.Equal(2, rows.Count);
    }

    [Fact]
    public void Replayed_history_items_are_registered_for_live_updates_without_reordering_rows()
    {
        var presenter = new AgentActivityFeedPresenter();
        var restored = new AgentActivityItem(Activity("restored"));
        var rows = new List<AgentActivityItem> { restored };
        presenter.RegisterExisting(restored);

        var update = presenter.Apply(Activity("restored") with { State = AgentActivityState.Completed }, rows);

        Assert.Single(rows);
        Assert.False(update!.Value.Added);
        Assert.Same(restored, update.Value.Item);
        Assert.Equal(AgentActivityState.Completed, restored.State);
    }

    [Fact]
    public void Replay_registration_seeds_identity_from_message_attached_rows()
    {
        var presenter = new AgentActivityFeedPresenter();
        var restored = new AgentActivityItem(Activity("restored"));
        var messages = new[]
        {
            new ChatMessageItem
            {
                Role = "assistant",
                AgentActivities = new ObservableCollection<AgentActivityItem> { restored },
            },
        };
        var rows = new List<AgentActivityItem> { restored };

        Assert.Null(presenter.RegisterReplayedMessages(messages));
        var update = presenter.Apply(Activity("restored") with { State = AgentActivityState.Completed }, rows);

        Assert.False(update!.Value.Added);
        Assert.Same(restored, update.Value.Item);
    }

    [Fact]
    public void Todo_panel_state_tracks_the_newest_activity_that_supplies_a_plan()
    {
        var presenter = new AgentActivityFeedPresenter();
        var rows = new List<AgentActivityItem>();

        var first = presenter.Apply(Activity("first") with
        {
            Todos = [new AgentTodoWire("First task", "pending")],
        }, rows);
        var unrelated = presenter.Apply(Activity("unrelated"), rows);
        var newest = presenter.Apply(Activity("newest") with
        {
            Todos = [new AgentTodoWire("Latest task", "in_progress")],
        }, rows);

        Assert.Equal("First task", Assert.Single(first!.Value.TodoPanelItems!).Content);
        Assert.Null(unrelated!.Value.TodoPanelItems);
        Assert.Equal("Latest task", Assert.Single(newest!.Value.TodoPanelItems!).Content);
    }

    [Fact]
    public void A_thinking_preview_routes_to_its_activity_row_without_creating_one()
    {
        var presenter = new AgentActivityFeedPresenter();
        var rows = new List<AgentActivityItem>();
        var item = presenter.Apply(Activity("act_preview1"), rows)!.Value.Item;

        Assert.True(presenter.ApplyThinkingPreview("act_preview1", "Investigating"));
        Assert.Equal("Investigating", item.ThinkingPreview);

        Assert.False(presenter.ApplyThinkingPreview("act_unknown", "line"));
        Assert.Single(rows);
    }

    [Fact]
    public void A_settled_row_absorbs_the_preview_without_showing_it()
    {
        var presenter = new AgentActivityFeedPresenter();
        var rows = new List<AgentActivityItem>();
        var item = presenter.Apply(Activity("act_preview2"), rows)!.Value.Item;
        presenter.Apply(Activity("act_preview2") with { State = AgentActivityState.Completed }, rows);

        Assert.True(presenter.ApplyThinkingPreview("act_preview2", "late line"));

        Assert.Equal(string.Empty, item.ThinkingPreview);
    }

    [Fact]
    public void A_missed_thinking_row_is_recovered_from_its_first_preview_and_settled_by_the_real_completion()
    {
        var preview = new AgentReasoningPreviewModel(
            "act_recovered", "step_0123456789abcdef0123456789abcdef", "Inspecting the running step", 4, IsReset: false);
        var run = RunningRun();

        var recovered = AgentActivityFeedPresenter.ThinkingFromPreview(preview, run, "sess_1");

        Assert.NotNull(recovered);
        Assert.Equal("act_recovered", recovered!.ActivityId);
        Assert.Equal(AgentActivityKind.Thinking, recovered.Kind);
        Assert.Equal(AgentActivityState.Started, recovered.State);
        Assert.Equal("in_progress", recovered.SafeCode);
        Assert.Null(recovered.Detail);
        Assert.Null(recovered.DurableSequence);
        Assert.Null(recovered.TransientSequence);

        var presenter = new AgentActivityFeedPresenter();
        var rows = new List<AgentActivityItem>();
        var added = presenter.Apply(recovered, rows)!.Value;
        Assert.True(added.Added);
        Assert.True(presenter.ApplyThinkingPreview(recovered.ActivityId, "Inspecting the running step"));
        Assert.Equal("Inspecting the running step", added.Item.ThinkingPreview);

        var completed = presenter.Apply(new AgentActivityModel(
            "act_recovered", AgentActivityKind.Thinking, AgentActivityState.Completed,
            null, null, null, null, null, null, null, 42, "succeeded", null, null, null,
            Detail: "Inspected the running step") with { DurableSequence = 7 }, rows)!.Value;

        Assert.False(completed.Added);
        Assert.True(completed.Changed);
        Assert.Same(added.Item, Assert.Single(rows));
        Assert.Equal(AgentActivityState.Completed, added.Item.State);
        Assert.False(added.Item.IsRunning);
        Assert.Equal("Inspected the running step", added.Item.Detail);
        Assert.Equal(42, added.Item.DurationMs);
    }

    [Fact]
    public void A_newer_live_row_settles_a_stale_thinking_row_but_a_real_completion_still_enriches_it()
    {
        var presenter = new AgentActivityFeedPresenter();
        var rows = new List<AgentActivityItem>();
        var thinking = presenter.Apply(Activity("act_stale_think"), rows)!.Value.Item;
        Assert.True(presenter.ApplyThinkingPreview("act_stale_think", "line that was running"));

        // The completion frame was lost before this retry row arrived.
        Assert.True(presenter.Apply(
            OtherActivity("act_retry", AgentActivityKind.Retry, AgentActivityState.Completed), rows)!.Value.Added);

        Assert.Equal(AgentActivityState.Completed, thinking.State);
        Assert.False(thinking.IsRunning);
        Assert.Equal("succeeded", thinking.SafeCode);
        Assert.Equal(string.Empty, thinking.ThinkingPreview);
        Assert.False(thinking.IsSettledInterruption);
        Assert.Null(thinking.DurationMs);
        Assert.Null(thinking.Detail);

        // A real Completed frame following a retry row remains free to fill it in.
        var completed = presenter.Apply(Activity("act_stale_think") with
        {
            State = AgentActivityState.Completed,
            DurationMs = 2200,
            Detail = "weighed the retry",
        }, rows)!.Value;

        Assert.True(completed.Changed);
        Assert.False(completed.Added);
        Assert.Same(thinking, completed.Item);
        Assert.Equal(2, rows.Count);
        Assert.Equal(2200, thinking.DurationMs);
        Assert.Equal("weighed the retry", thinking.Detail);
        Assert.Equal("succeeded", thinking.SafeCode);
    }

    [Fact]
    public void A_newer_row_settles_open_thinking_but_never_a_parallel_running_tool_row()
    {
        var presenter = new AgentActivityFeedPresenter();
        var rows = new List<AgentActivityItem>();
        var first = presenter.Apply(Activity("act_think_1"), rows)!.Value.Item;
        var tool = presenter.Apply(
            OtherActivity("act_tool_1", AgentActivityKind.Terminal, AgentActivityState.Started), rows)!.Value.Item;

        var second = presenter.Apply(Activity("act_think_2"), rows)!.Value.Item;

        Assert.Equal(AgentActivityState.Completed, first.State);
        Assert.Equal(AgentActivityState.Started, second.State);
        Assert.Equal(AgentActivityState.Started, tool.State);
        Assert.True(tool.IsRunning);
    }

    [Fact]
    public void Durable_step_completion_settles_only_its_still_running_thinking_row()
    {
        var presenter = new AgentActivityFeedPresenter();
        var rows = new List<AgentActivityItem>();
        var settled = presenter.Apply(Activity("act_durable_settled"), rows)!.Value.Item;
        presenter.Apply(Activity("act_durable_settled") with
        {
            State = AgentActivityState.Completed,
            DurationMs = 88,
            Detail = "kept completion detail",
        }, rows);
        var running = presenter.Apply(Activity("act_durable_running"), rows)!.Value.Item;

        Assert.False(presenter.SettleThinking("act_unknown", rows));
        Assert.True(presenter.SettleThinking("act_durable_running", rows));
        Assert.Equal(AgentActivityState.Completed, running.State);
        Assert.False(running.IsRunning);
        Assert.Equal("succeeded", running.SafeCode);

        // Never overwrite an already-completed row's real duration/detail.
        Assert.False(presenter.SettleThinking("act_durable_settled", rows));
        Assert.Equal(88, settled.DurationMs);
        Assert.Equal("kept completion detail", settled.Detail);
        Assert.False(presenter.SettleThinking("act_durable_running", new List<AgentActivityItem>()));
    }

    [Fact]
    public void The_newest_running_terminal_row_is_found_for_reattached_output()
    {
        var finished = new AgentActivityItem(OtherActivity("act_term_done", AgentActivityKind.Terminal, AgentActivityState.Completed));
        var running = new AgentActivityItem(OtherActivity("act_term_run", AgentActivityKind.Terminal, AgentActivityState.Started));
        var thinking = new AgentActivityItem(Activity("act_not_terminal"));
        var newest = new AgentActivityItem(OtherActivity("act_term_new", AgentActivityKind.Terminal, AgentActivityState.Started));

        Assert.Same(newest, AgentActivityFeedPresenter.RunningTerminalRow([finished, running, thinking, newest]));
        Assert.Same(running, AgentActivityFeedPresenter.RunningTerminalRow([finished, running, thinking]));
        Assert.Null(AgentActivityFeedPresenter.RunningTerminalRow([finished, thinking]));
        Assert.Null(AgentActivityFeedPresenter.RunningTerminalRow([]));
    }

    [Theory]
    [InlineData("completed")]
    [InlineData("failed")]
    [InlineData("cancelled")]
    [InlineData("interrupted")]
    public void A_terminal_run_never_recreates_a_live_thinking_row(string status)
    {
        var preview = new AgentReasoningPreviewModel(
            "act_stale", "step_0123456789abcdef0123456789abcdef", "late line", 5, IsReset: false);

        Assert.Null(AgentActivityFeedPresenter.ThinkingFromPreview(preview, RunningRun(status), "sess_1"));
    }

    [Theory]
    [InlineData("waiting_approval")]
    [InlineData("waiting_user")]
    [InlineData("waiting_subagents")]
    [InlineData("waiting_history")]
    [InlineData("created")]
    public void A_parked_run_never_recreates_a_live_thinking_row(string status)
    {
        var preview = new AgentReasoningPreviewModel(
            "act_stale", "step_0123456789abcdef0123456789abcdef", "late line", 5, IsReset: false);

        Assert.Null(AgentActivityFeedPresenter.ThinkingFromPreview(preview, RunningRun(status), "sess_1"));
    }

    [Fact]
    public void Thinking_recovery_requires_the_active_session_run_and_row_identity()
    {
        var preview = new AgentReasoningPreviewModel(
            "act_row", "step_0123456789abcdef0123456789abcdef", "line", 1, IsReset: false);
        var run = RunningRun();

        Assert.Null(AgentActivityFeedPresenter.ThinkingFromPreview(preview, run, "sess_other"));
        Assert.Null(AgentActivityFeedPresenter.ThinkingFromPreview(preview, run, null));
        Assert.Null(AgentActivityFeedPresenter.ThinkingFromPreview(preview, null, "sess_1"));
        Assert.Null(AgentActivityFeedPresenter.ThinkingFromPreview(preview with { ActivityId = " " }, run, "sess_1"));
        Assert.Null(AgentActivityFeedPresenter.ThinkingFromPreview(
            preview with { IsReset = true, Text = "" }, run, "sess_1"));
    }

    private static AgentRunModel RunningRun(string status = "running") => AgentRunModel.FromCreateResponse(
        new CreateAgentRunResponse("run_12345678901234567890123456789012", "sess_1", "ws_1", status,
            "standard", "2026", "2026"));

    private static AgentActivityModel Activity(string id, AgentActivityState state = AgentActivityState.Started) => new(
        id, AgentActivityKind.Thinking, state, null, null, null, null, null, null, null,
        null, "succeeded", null, null, null);

    private static AgentActivityModel OtherActivity(string id, AgentActivityKind kind, AgentActivityState state) => new(
        id, kind, state, null, null, null, null, null, null, null,
        null, "succeeded", null, null, null);
}
