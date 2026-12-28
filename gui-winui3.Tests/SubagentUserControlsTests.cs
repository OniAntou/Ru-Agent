using System.Globalization;
using RuAgent.Protocol.Subagents;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

/// <summary>
/// Level-2 user controls over a subagent: a soft Interrupt turn, a terminal Stop, a durable
/// follow-up composer and the read-only Shared work board. Each control has one job, and none
/// applies a result, answers an approval or edits a task.
/// </summary>
public sealed class SubagentUserControlsTests
{
    private static SubagentAttemptSummary Attempt(int number, string status = "running") =>
        new($"run_{number}", number, status, 1, "anthropic", $"model-{number}", "messages", null, null,
            Backend: "Anthropic");

    private static SubagentSummary Agent(string status, bool canceled = false, bool detached = false,
        int attempts = 1, string? workspace = null) =>
        new("agent_one", "coding", "Fix the parser.", canceled,
            Enumerable.Range(1, attempts).Select(n => Attempt(n, n == attempts ? status : "completed")).ToArray(), [],
            Detached: detached, Workspace: workspace);

    [Fact]
    public void Followup_is_offered_while_the_child_can_still_run()
    {
        // A working child takes a follow-up even on its last attempt: the Host reads it at the
        // next step boundary and only refuses once that final attempt has ended.
        Assert.True(SubagentPresentation.CanFollowUp(Agent("running", attempts: 3), "running"));
        Assert.True(SubagentPresentation.CanFollowUp(Agent("completed"), "running"));
        Assert.True(SubagentPresentation.CanFollowUp(Agent("interrupted", attempts: 2), "running"));
        Assert.True(SubagentPresentation.CanFollowUp(Agent("completed", detached: true), "completed"));
        Assert.False(SubagentPresentation.CanFollowUp(Agent("completed"), "completed"));
        Assert.False(SubagentPresentation.CanFollowUp(Agent("completed"), "interrupted"));
        Assert.False(SubagentPresentation.CanFollowUp(Agent("completed", detached: true), "cancelled"));
        Assert.True(SubagentPresentation.CanFollowUp(Agent("completed", detached: true), "interrupted"));
        Assert.False(SubagentPresentation.CanFollowUp(Agent("interrupted", canceled: true), "running"));
        Assert.False(SubagentPresentation.CanFollowUp(Agent("interrupted", attempts: 3), "running"));
    }

    [Fact]
    public void Followup_placeholder_explains_why_the_child_takes_no_message()
    {
        Assert.Equal("Send a follow-up to this subagent",
            SubagentPresentation.FollowUpPlaceholder(Agent("running"), "running"));
        Assert.Equal("Send a follow-up to this subagent",
            SubagentPresentation.FollowUpPlaceholder(Agent("completed", detached: true), "completed"));
        Assert.Equal("This subagent was stopped and can't be continued.",
            SubagentPresentation.FollowUpPlaceholder(Agent("cancelled", canceled: true), "running"));
        Assert.Equal("This subagent has used all of its runs.",
            SubagentPresentation.FollowUpPlaceholder(Agent("completed", attempts: 3), "running"));
        Assert.Equal("The main run has ended; this subagent can't continue.",
            SubagentPresentation.FollowUpPlaceholder(Agent("completed"), "completed"));
        Assert.Equal("The main run has ended; this subagent can't continue.",
            SubagentPresentation.FollowUpPlaceholder(Agent("completed"), "interrupted"));
        Assert.Equal("The main run was cancelled; this subagent can't continue.",
            SubagentPresentation.FollowUpPlaceholder(Agent("completed", detached: true), "cancelled"));
    }

    [Fact]
    public void Interrupt_soft_stop_shares_the_live_window_with_terminal_stop()
    {
        var working = Agent("running");
        Assert.True(SubagentPresentation.CanInterrupt(working));
        Assert.True(SubagentPresentation.CanStop(working));
        Assert.False(SubagentPresentation.CanInterrupt(Agent("running", canceled: true)));
        Assert.False(SubagentPresentation.CanInterrupt(Agent("completed")));
        Assert.False(SubagentPresentation.CanInterrupt(Agent("failed")));
        // A queued child is still in the live window: interrupting it ends the queued attempt.
        Assert.True(SubagentPresentation.CanInterrupt(Agent("created")));
    }

    [Theory]
    [InlineData("subagent_attempt_limit", "This subagent has no runs left.")]
    [InlineData("subagent_canceled", "This subagent was stopped and can't be continued.")]
    [InlineData("subagent_root_inactive", "The main run has ended; this subagent can't continue.")]
    [InlineData("subagent_message_queue_full", "This subagent already has as many queued follow-ups as it can hold.")]
    [InlineData("subagent_message_invalid", "That follow-up couldn't be sent. Write a shorter message.")]
    [InlineData("subagent_not_found", "This subagent is no longer listed.")]
    [InlineData("something_new", "Couldn't send the follow-up. Try again.")]
    public void Followup_refusals_read_as_sentences(string code, string sentence) =>
        Assert.Equal(sentence, SubagentPresentation.FollowUpFailure(code));

    [Theory]
    [InlineData("subagent_canceled", "This subagent was stopped and can't be interrupted.")]
    [InlineData("subagent_root_inactive", "The main run has ended; this subagent can't be interrupted.")]
    [InlineData("subagent_not_found", "This subagent is no longer listed.")]
    [InlineData("subagent_interrupt_conflict", "Couldn't interrupt the turn. Try again.")]
    [InlineData("something_new", "Couldn't interrupt the turn. Try again.")]
    public void Interrupt_refusals_read_as_sentences(string code, string sentence) =>
        Assert.Equal(sentence, SubagentPresentation.InterruptFailure(code));

    [Fact]
    public void Shared_workspace_is_labelled_only_when_the_summary_says_shared()
    {
        var shared = Agent("running", workspace: "shared");
        var row = SubagentPresentation.Row(shared);
        Assert.Equal("Subagent · shared workspace", row.RoleLabel);
        Assert.Contains("shared workspace", row.AutomationLabel, StringComparison.Ordinal);
        Assert.Equal("Shared workspace", SubagentPresentation.WorkspaceLabel(shared));
        var profiled = shared with { Profile = "builder" };
        Assert.Equal("Subagent (builder) · shared workspace", SubagentPresentation.Row(profiled).RoleLabel);
        // A private copy or an older Host that sends no workspace reads as before.
        Assert.Equal("Subagent", SubagentPresentation.Row(Agent("running", workspace: "private")).RoleLabel);
        Assert.Equal("Subagent", SubagentPresentation.Row(Agent("running")).RoleLabel);
        Assert.Equal("", SubagentPresentation.WorkspaceLabel(Agent("running")));
    }

    [Fact]
    public void The_composer_sends_queued_followups_and_keeps_interrupt_and_stop_distinct()
    {
        var document = GuiSource.Xml("Views", "SubagentTreeView.xaml");
        var input = GuiSource.Require(document, "SubagentComposerInput");
        Assert.Equal("False", GuiSource.AttributeValue(input, "IsReadOnly"));
        Assert.Equal("OnSubagentComposerTextChanged", GuiSource.AttributeValue(input, "TextChanged"));
        Assert.Equal("Follow-up message to this subagent", GuiSource.AttributeValue(input, "AutomationProperties.Name"));
        var send = GuiSource.Require(document, "SubagentSendButton");
        Assert.Equal("OnSubagentSendClick", GuiSource.AttributeValue(send, "Click"));
        Assert.Equal("Send follow-up", GuiSource.AttributeValue(send, "AutomationProperties.Name"));
        var interrupt = GuiSource.Require(document, "SubagentInterruptButton");
        Assert.Equal("OnSubagentInterruptClick", GuiSource.AttributeValue(interrupt, "Click"));
        Assert.Equal("Interrupt turn", GuiSource.AttributeValue(interrupt, "AutomationProperties.Name"));
        var stop = GuiSource.Require(document, "SubagentStopButton");
        Assert.Equal("OnSubagentStopClick", GuiSource.AttributeValue(stop, "Click"));
        Assert.Equal("Stop subagent permanently", GuiSource.AttributeValue(stop, "AutomationProperties.Name"));
        // The visible caption and the tooltip keep the two stops from being mistaken for each other.
        Assert.Contains("stays available for follow-ups", GuiSource.AttributeValue(interrupt, "ToolTipService.ToolTip")!, StringComparison.Ordinal);
        Assert.Contains("permanently", GuiSource.AttributeValue(stop, "ToolTipService.ToolTip")!, StringComparison.Ordinal);
        Assert.Contains("Interrupt turn", GuiSource.Text("Views", "SubagentTreeView.xaml"), StringComparison.Ordinal);

        var composer = GuiSource.Text("Views", "SubagentTreeView.Composer.cs");
        var sendClick = GuiSource.MethodBody(composer, "OnSubagentSendClick");
        Assert.Contains("client.SendSubagentMessageAsync(_root, agent.AgentId, text", sendClick, StringComparison.Ordinal);
        Assert.Contains("result.Delivery == \"queued\"", sendClick, StringComparison.Ordinal);
        Assert.Contains("Follow-up queued. The subagent reads it at its next step.", sendClick, StringComparison.Ordinal);
        Assert.Contains("SubagentPresentation.FollowUpFailure(error.ErrorCode)", sendClick, StringComparison.Ordinal);
        Assert.DoesNotContain("CancelSubagentAsync", sendClick, StringComparison.Ordinal);
        Assert.DoesNotContain("InterruptSubagentAsync", sendClick, StringComparison.Ordinal);
        var interruptClick = GuiSource.MethodBody(composer, "OnSubagentInterruptClick");
        Assert.Contains("client.InterruptSubagentAsync(_root, agent.AgentId", interruptClick, StringComparison.Ordinal);
        Assert.Contains("SubagentPresentation.InterruptFailure(error.ErrorCode)", interruptClick, StringComparison.Ordinal);
        Assert.Contains("SubagentPresentation.CanInterrupt(agent)", interruptClick, StringComparison.Ordinal);
        Assert.DoesNotContain("CancelSubagentAsync", interruptClick, StringComparison.Ordinal);
        var stopClick = GuiSource.MethodBody(composer, "OnSubagentStopClick");
        Assert.Contains("client.CancelSubagentAsync(_root, agent.AgentId", stopClick, StringComparison.Ordinal);
        Assert.Contains("SubagentPresentation.CanStop(agent)", stopClick, StringComparison.Ordinal);
        Assert.Contains("Subagent stopped. It can't be continued.", stopClick, StringComparison.Ordinal);

        // The box and Send follow the typed text and the child's ability to receive it; a busy
        // action disables its own control, and the turn controls appear only while work is live.
        var render = GuiSource.MethodBody(composer, "RenderComposer");
        Assert.Contains("SubagentComposerInput.IsEnabled = available", render, StringComparison.Ordinal);
        Assert.Contains("SubagentPresentation.FollowUpPlaceholder(agent, rootStatus)", render, StringComparison.Ordinal);
        Assert.Contains("FollowUpAvailable(agent)", render, StringComparison.Ordinal);
        var available = GuiSource.MethodBody(composer, "FollowUpAvailable");
        Assert.Contains("SubagentPresentation.CanFollowUp(agent, _model.Snapshot?.RootStatus)", available, StringComparison.Ordinal);
        Assert.Contains("_client is not null && !_sending && !_stopping && !_interrupting", available, StringComparison.Ordinal);
        var renderSend = GuiSource.MethodBody(composer, "RenderSendButton");
        Assert.Contains("SubagentSendButton.IsEnabled = available && !string.IsNullOrWhiteSpace(SubagentComposerInput.Text)", renderSend, StringComparison.Ordinal);
        var renderTurn = GuiSource.MethodBody(composer, "RenderTurnControls");
        Assert.Contains("SubagentInterruptButton.IsEnabled = canInterrupt && _client is not null && !_interrupting", renderTurn, StringComparison.Ordinal);
        Assert.Contains("SubagentStopButton.IsEnabled = canStop && _client is not null && !_stopping", renderTurn, StringComparison.Ordinal);
        Assert.Contains("SubagentTurnControls.Visibility = canInterrupt || canStop ? Visibility.Visible : Visibility.Collapsed", renderTurn, StringComparison.Ordinal);

        // A queued follow-up's note survives the successful snapshot refresh that clears stale
        // errors; the box is emptied only after acceptance and only on a selection change otherwise.
        var view = GuiSource.Text("Views", "SubagentTreeView.xaml.cs");
        Assert.Contains("ShowFeedback(_actionNote);", view, StringComparison.Ordinal);
        Assert.Contains("SetActionNote(", view, StringComparison.Ordinal);
        Assert.Contains("SubagentComposerInput.Text = \"\";", sendClick, StringComparison.Ordinal);
        var detail = GuiSource.Text("Views", "SubagentTreeView.Detail.cs");
        Assert.Contains("_actionNote = \"\";", GuiSource.MethodBody(detail, "OpenAgentAsync"), StringComparison.Ordinal);
        Assert.Contains("SubagentComposerInput.Text = \"\";", GuiSource.MethodBody(detail, "OpenAgentAsync"), StringComparison.Ordinal);
    }

    private static SubagentTaskItem Item(string status = "pending", string? owner = null, string? ownerAgent = null,
        string[]? blockedBy = null, string[]? scopes = null, string[]? warnings = null, bool ready = false,
        string? completed = null, string id = "task-1") =>
        new(id, 2, "Inspect parser", "Read the parser and report.", status, owner, ownerAgent,
            blockedBy ?? [], scopes ?? [], "workspace_write", ready, warnings ?? [],
            "2026-12-27T00:00:00.0000000Z", "2026-12-27T00:01:00.0000000Z", completed);

    [Fact]
    public void A_task_row_shows_every_read_only_fact_the_board_carries()
    {
        var pending = SubagentTaskPresentation.Row(Item("pending", blockedBy: ["task-0"], scopes: ["src/parser"],
            warnings: ["write scopes overlap with task-9"]));
        Assert.Equal("task-1", pending.TaskId);
        Assert.Equal(2, pending.Revision);
        Assert.Equal("Inspect parser", pending.Subject);
        Assert.Equal("Read the parser and report.", pending.Description);
        Assert.Equal("Pending", pending.StatusLabel);
        Assert.Equal("muted", pending.StatusTone);
        Assert.Equal("Unowned · Blocked by task-0", pending.StateText);
        Assert.Equal("Write scopes: src/parser", pending.ScopeText);
        Assert.Equal("write scopes overlap with task-9", pending.WarningText);
        Assert.Equal("Created " + SubagentTaskPresentation.FormatTimestamp("2026-12-27T00:00:00.0000000Z")
            + " · Updated " + SubagentTaskPresentation.FormatTimestamp("2026-12-27T00:01:00.0000000Z"), pending.TimingText);
        Assert.True(pending.HasState);
        Assert.True(pending.HasScopes);
        Assert.True(pending.HasWarnings);
        Assert.True(pending.HasTiming);
        Assert.Contains("Inspect parser, Pending, Unowned · Blocked by task-0, Write scopes: src/parser", pending.AutomationLabel, StringComparison.Ordinal);

        var ready = SubagentTaskPresentation.Row(Item("pending", ready: true));
        Assert.Equal("Unowned · Ready", ready.StateText);
        Assert.False(ready.HasScopes);
        Assert.False(ready.HasWarnings);

        var done = SubagentTaskPresentation.Row(Item("completed", owner: "lead", ownerAgent: "lead",
            completed: "2026-12-27T00:02:00.0000000Z"));
        Assert.Equal("Done", done.StatusLabel);
        Assert.Equal("done", done.StatusTone);
        Assert.Equal("Owner: lead", done.StateText);
        Assert.Contains("Completed " + SubagentTaskPresentation.FormatTimestamp("2026-12-27T00:02:00.0000000Z"),
            done.TimingText, StringComparison.Ordinal);

        var running = SubagentTaskPresentation.Row(Item("in_progress", owner: "builder", ownerAgent: "agent_two"));
        Assert.Equal("In progress", running.StatusLabel);
        Assert.Equal("working", running.StatusTone);
        Assert.Equal("Owner: builder", running.StateText);
        Assert.Equal("Deleted", SubagentTaskPresentation.StatusLabel("deleted"));
        Assert.Equal("Status unavailable", SubagentTaskPresentation.StatusLabel("future"));
        Assert.Equal("attention", SubagentTaskPresentation.StatusTone("future"));
    }

    [Fact]
    public void Task_timestamps_format_locally_and_keep_unreadable_values()
    {
        var raw = "2026-12-27T00:00:00.0000000Z";
        var expected = DateTimeOffset.Parse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
            .ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        Assert.Equal(expected, SubagentTaskPresentation.FormatTimestamp(raw));
        Assert.Equal("", SubagentTaskPresentation.FormatTimestamp(null));
        Assert.Equal("", SubagentTaskPresentation.FormatTimestamp("  "));
        Assert.Equal("not-a-date", SubagentTaskPresentation.FormatTimestamp(" not-a-date "));
        Assert.Empty(SubagentTaskPresentation.Rows(null));
        var page = new SubagentTaskListResponse([Item(id: "task-1"), Item(id: "task-2")], 2, null);
        Assert.Equal(["task-1", "task-2"], SubagentTaskPresentation.Rows(page).Select(row => row.TaskId));
    }

    [Fact]
    public void Shared_work_panel_is_read_only_and_shows_every_task_fact()
    {
        var document = GuiSource.Xml("Views", "SubagentTreeView.xaml");
        var named = GuiSource.NamedElements(document);
        foreach (var part in new[] { "SharedWorkGroup", "SharedWorkList", "SharedWorkFailed", "SharedWorkCount" })
            Assert.True(named.ContainsKey(part), $"{part} should be rendered in the subagent view");
        var list = named["SharedWorkList"];
        Assert.Contains("TaskRows", GuiSource.AttributeValue(list, "ItemsSource"), StringComparison.Ordinal);
        Assert.Equal("{StaticResource SharedTaskRowTemplate}", GuiSource.AttributeValue(list, "ItemTemplate"));
        Assert.Null(GuiSource.AttributeValue(list, "ItemClick"));
        Assert.Null(GuiSource.AttributeValue(list, "SelectionMode"));
        var template = document.Descendants().Single(element =>
            (string?)element.Attribute(GuiSource.Xaml + "Key") == "SharedTaskRowTemplate");
        var bound = template.Descendants().SelectMany(element => element.Attributes())
            .Select(attribute => attribute.Value)
            .Where(value => value.StartsWith("{x:Bind ", StringComparison.Ordinal)).ToArray();
        foreach (var field in new[] { "Subject", "StatusLabel", "StatusTone", "StateText", "ScopeText", "WarningText", "TimingText", "AutomationLabel" })
            Assert.Contains(bound, value => value.Contains(field + ",", StringComparison.Ordinal)
                || value.Contains(field + "}", StringComparison.Ordinal));

        // Read-only: no claim, edit, complete, delete, apply or approval control exists in the view.
        var handlers = GuiSource.ClickHandlers(document);
        foreach (var forbidden in new[] { "Claim", "Complete", "Delete", "Edit", "Apply", "Approve", "Deny", "Reassign", "Release" })
            Assert.DoesNotContain(handlers, handler => handler.Contains(forbidden, StringComparison.Ordinal));
        var view = GuiSource.ViewText("SubagentTreeView");
        Assert.Contains("client.ListSubagentTasksAsync(root, null, null, null, null, TaskPageSize, cursor, ct)", GuiSource.Text("Views", "SubagentTreeView.Tasks.cs"), StringComparison.Ordinal);
        foreach (var forbidden in new[] { "UpdateTask", "ClaimTask", "CompleteTask", "DeleteTask", "ApplySubagentAsync", "RespondSubagentApprovalAsync" })
            Assert.DoesNotContain(forbidden, view, StringComparison.Ordinal);
        // A failed board read is reported inside the panel without failing the subagent refresh.
        var refresh = GuiSource.MethodBody(view, "RefreshAsync");
        Assert.Contains("ReadTasksAsync(_client, _root, ct)", refresh, StringComparison.Ordinal);
        Assert.Contains("_taskReadFailed = tasks.Failed;", refresh, StringComparison.Ordinal);
        Assert.Contains("RenderSnapshot();", refresh, StringComparison.Ordinal);
        var snapshot = GuiSource.MethodBody(view, "RenderSnapshot");
        Assert.Contains("ApplyTaskRows();", snapshot, StringComparison.Ordinal);
        Assert.Contains("SharedWorkGroup.Visibility = hasTasks || _taskReadFailed", snapshot, StringComparison.Ordinal);
        Assert.Contains("SharedWorkFailed.Visibility = _taskReadFailed", snapshot, StringComparison.Ordinal);
        Assert.Contains("SharedWorkList.Visibility = hasTasks", snapshot, StringComparison.Ordinal);
        var tasks = GuiSource.Text("Views", "SubagentTreeView.Tasks.cs");
        Assert.Contains("return (null, true);", tasks, StringComparison.Ordinal);
        Assert.Contains("catch (Exception error)", tasks, StringComparison.Ordinal);
    }
}
