using System.Text;
using System.Text.Json;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Core.Subagents;
using RuAgent.Harness.Persistence.Subagents;
using RuAgent.Protocol;
using RuAgent.Protocol.Harness;
using RuAgent.Protocol.Subagents;
using Xunit;

namespace RuAgent.Harness.Persistence.Tests;

public sealed class SubagentIdentityInboxTests
{
    private static SubagentCreateCommand Child(RunId root, string agent, string invocation, NewAgentRun run, string? name = null) =>
        new(agent, root, invocation, SubagentRole.Review, run, Detached: true, Name: name);

    private static async Task<(HarnessStoreTestFixture Fixture, SqliteHarnessEventStore Events, SqliteSubagentStore Agents, NewAgentRun Root)>
        RunningRootAsync(int runNumber = 1, int sessionNumber = 1, char id = 'a', char request = 'b')
    {
        var fixture = await HarnessStoreTestFixture.CreateAsync();
        await fixture.RegisterWorkspaceAsync(1);
        var events = fixture.CreateEventStore();
        var agents = new SqliteSubagentStore(fixture.Options, fixture.PayloadStore);
        var root = fixture.NewRun(runNumber, sessionNumber, 1, id, request);
        await events.TryCreateRunAsync(root, default);
        var admitted = await events.CommitAsync(SubagentAdmission.CreateCommit(root.Run,
            new("evt_" + new string(id, 32)), HarnessStoreTestFixture.Timestamp.AddMilliseconds(1)), default);
        Assert.Equal(HarnessCommitOutcome.Committed, admitted.Outcome);
        return (fixture, events, agents, root);
    }

    private static async Task AdmitChildAsync(SqliteHarnessEventStore events, NewAgentRun child, char id)
    {
        var current = await events.GetRunAsync(child.Run.RunId, default);
        var result = await events.CommitAsync(SubagentAdmission.CreateCommit(current!,
            new("evt_" + new string(id, 30) + "01"), HarnessStoreTestFixture.Timestamp.AddMilliseconds(2)), default);
        Assert.Equal(HarnessCommitOutcome.Committed, result.Outcome);
    }

    [Fact]
    public async Task Spawn_names_are_auto_or_explicit_unique_per_chat_immutable_and_resolvable()
    {
        var (fixture, events, agents, root) = await RunningRootAsync();
        await using var _ = fixture;
        var rootId = root.Run.RunId;
        var a = await agents.CreateAsync(Child(rootId, "agent_a", "inv_a", fixture.NewRun(2, 2, 1)), default);
        var b = await agents.CreateAsync(Child(rootId, "agent_b", "inv_b", fixture.NewRun(3, 3, 1), "researcher"), default);
        var c = await agents.CreateAsync(Child(rootId, "agent_c", "inv_c", fixture.NewRun(4, 4, 1)), default);
        Assert.Equal("agent-1", a.Name);
        Assert.Equal("researcher", b.Name);
        Assert.Equal("agent-2", c.Name);
        // Immutable and persisted: a fresh list read returns the same names.
        var listed = await agents.ListAsync(rootId, default);
        Assert.Equal(new[] { "agent-1", "researcher", "agent-2" }, listed.Select(item => item.Name).ToArray());
        // Id first, then name; both resolve to the canonical row.
        Assert.Equal("agent_b", (await agents.FindVisibleAsync(rootId, "researcher", default))!.AgentId);
        Assert.Equal("researcher", (await agents.FindVisibleAsync(rootId, "agent_b", default))!.Name);
        Assert.Equal("agent_c", (await agents.FindVisibleAsync(rootId, "agent-2", default))!.AgentId);
        Assert.Null(await agents.FindVisibleAsync(rootId, "missing", default));
        // Reserved, malformed and duplicate names fail with named deterministic codes.
        Assert.Equal("subagent_name_reserved", (await Assert.ThrowsAsync<HarnessStoreException>(() =>
            agents.CreateAsync(Child(rootId, "agent_d", "inv_d", fixture.NewRun(5, 5, 1), "lead"), default))).Code);
        Assert.Equal("subagent_name_reserved", (await Assert.ThrowsAsync<HarnessStoreException>(() =>
            agents.CreateAsync(Child(rootId, "agent_d", "inv_d", fixture.NewRun(5, 5, 1), "root"), default))).Code);
        // "tasks" is reserved too: it would shadow the literal /subagents/tasks HTTP route.
        Assert.Equal("subagent_name_reserved", (await Assert.ThrowsAsync<HarnessStoreException>(() =>
            agents.CreateAsync(Child(rootId, "agent_d", "inv_d", fixture.NewRun(5, 5, 1), "tasks"), default))).Code);
        Assert.Equal("subagent_name_invalid", (await Assert.ThrowsAsync<HarnessStoreException>(() =>
            agents.CreateAsync(Child(rootId, "agent_d", "inv_d", fixture.NewRun(5, 5, 1), "BadName"), default))).Code);
        // .NET's $ also matches before a trailing newline; the strict \z anchor rejects it.
        Assert.Equal("subagent_name_invalid", (await Assert.ThrowsAsync<HarnessStoreException>(() =>
            agents.CreateAsync(Child(rootId, "agent_d", "inv_d", fixture.NewRun(5, 5, 1), "researcher\n"), default))).Code);
        Assert.Equal("subagent_name_invalid", (await Assert.ThrowsAsync<HarnessStoreException>(() =>
            agents.CreateAsync(Child(rootId, "agent_d", "inv_d", fixture.NewRun(5, 5, 1), "tasks\n"), default))).Code);
        Assert.Equal("subagent_name_conflict", (await Assert.ThrowsAsync<HarnessStoreException>(() =>
            agents.CreateAsync(Child(rootId, "agent_d", "inv_d", fixture.NewRun(5, 5, 1), "researcher"), default))).Code);
        // The replay of the same spawn returns the stored record instead of colliding with itself.
        var replay = await agents.CreateAsync(Child(rootId, "agent_b", "inv_b", fixture.NewRun(3, 3, 1), "researcher"), default);
        Assert.Equal("researcher", replay.Name);
        // A later root in the same chat shares the name space; another chat does not.
        var completed = await events.CommitAsync(SubagentAdmission.CreateTerminalCommit((await events.GetRunAsync(rootId, default))!,
            HarnessStoreTestFixture.Event(90), false, "root_done", HarnessStoreTestFixture.Timestamp.AddSeconds(1)), default);
        Assert.Equal(HarnessCommitOutcome.Committed, completed.Outcome);
        var later = fixture.NewRun(7, 1, 1, 'e', 'f');
        await events.TryCreateRunAsync(later, default);
        await AdmitChildAsync(events, later, 'e');
        var laterId = later.Run.RunId;
        Assert.Equal("subagent_name_conflict", (await Assert.ThrowsAsync<HarnessStoreException>(() =>
            agents.CreateAsync(Child(laterId, "agent_e", "inv_e", fixture.NewRun(8, 8, 1), "researcher"), default))).Code);
        var laterAuto = await agents.CreateAsync(Child(laterId, "agent_f", "inv_f", fixture.NewRun(9, 9, 1)), default);
        Assert.Equal("agent-3", laterAuto.Name);
        var other = fixture.NewRun(10, 10, 1, 'c', 'd');
        await events.TryCreateRunAsync(other, default);
        await AdmitChildAsync(events, other, 'f');
        var otherNamed = await agents.CreateAsync(Child(other.Run.RunId, "agent_g", "inv_g", fixture.NewRun(11, 11, 1), "researcher"), default);
        Assert.Equal("researcher", otherNamed.Name);
        var otherAuto = await agents.CreateAsync(Child(other.Run.RunId, "agent_h", "inv_h", fixture.NewRun(12, 12, 1)), default);
        Assert.Equal("agent-1", otherAuto.Name);
        // Snapshot exposes the additive name and workspace mode.
        var snapshot = await new SqliteSubagentSnapshotReader(fixture.Options, fixture.PayloadStore).ReadAsync(rootId, default);
        Assert.Equal(new[] { "agent-1", "researcher", "agent-2" }, snapshot.Agents.Select(item => item.Agent.Name).ToArray());
        Assert.All(snapshot.Agents, item => Assert.True(item.Agent.SharedWorkspace == false));
    }

    [Fact]
    public async Task A_live_root_receives_child_mail_at_the_step_boundary_with_typed_attribution()
    {
        var (fixture, events, agents, root) = await RunningRootAsync();
        await using var _ = fixture;
        var childRun = fixture.NewRun(2, 2, 1);
        await agents.CreateAsync(Child(root.Run.RunId, "agent_one", "inv_one", childRun, "researcher"), default);
        await AdmitChildAsync(events, childRun, 'c');
        await agents.AppendRootMessageAsync(root.Run.RunId, "agent_one", "researcher", "lead_msg_one", "Found a blocker in parser", default);
        var deliveredAt = HarnessStoreTestFixture.Timestamp.AddSeconds(1);
        Assert.Equal(1, await agents.DeliverMessagesAsync(root.Run.RunId, deliveredAt, default));
        Assert.Equal(0, await agents.DeliverMessagesAsync(root.Run.RunId, deliveredAt.AddSeconds(1), default));
        HarnessEvent? note = null;
        await foreach (var item in events.ReadEventsAsync(root.Run.RunId, 0, default))
            if (item.Event.Kind == "run.note_added" && item.Event.SafeCode == "subagent_lead_messages_received") note = item.Event;
        Assert.NotNull(note);
        Assert.NotNull(note!.PayloadId);
        var content = await fixture.PayloadStore.ReadForModelAsync(root.Run.RunId, note.PayloadId!.Value, default);
        using var output = JsonDocument.Parse(content.Plaintext);
        Assert.Equal("subagent_lead_messages", output.RootElement.GetProperty("type").GetString());
        var message = Assert.Single(output.RootElement.GetProperty("messages").EnumerateArray());
        Assert.Equal("lead_msg_one", message.GetProperty("message_id").GetString());
        Assert.Equal("researcher", message.GetProperty("from").GetProperty("name").GetString());
        Assert.Equal("agent_one", message.GetProperty("from").GetProperty("agent_id").GetString());
        Assert.Equal("review", message.GetProperty("from").GetProperty("role").GetString());
        Assert.Equal("Found a blocker in parser", message.GetProperty("content").GetString());
        // The child's own follow-up inbox is untouched.
        Assert.Empty(await agents.ReadPendingMessagesAsync(root.Run.RunId, "agent_one", default));
        // Idempotent by message id; a different body under the same id conflicts.
        await agents.AppendRootMessageAsync(root.Run.RunId, "agent_one", "researcher", "lead_msg_one", "Found a blocker in parser", default);
        Assert.Equal("idempotency_conflict", (await Assert.ThrowsAsync<HarnessStoreException>(() =>
            agents.AppendRootMessageAsync(root.Run.RunId, "agent_one", "researcher", "lead_msg_one", "different", default))).Code);
    }

    [Fact]
    public async Task Mail_to_a_non_live_root_waits_for_a_later_root_in_the_same_chat_without_starting_one()
    {
        var (fixture, events, agents, root) = await RunningRootAsync();
        await using var _ = fixture;
        var childRun = fixture.NewRun(2, 2, 1);
        await agents.CreateAsync(Child(root.Run.RunId, "agent_one", "inv_one", childRun, "researcher"), default);
        await AdmitChildAsync(events, childRun, 'c');
        var currentRoot = (await events.GetRunAsync(root.Run.RunId, default))!;
        var completed = await events.CommitAsync(SubagentAdmission.CreateTerminalCommit(currentRoot,
            HarnessStoreTestFixture.Event(91), false, "root_done", HarnessStoreTestFixture.Timestamp.AddSeconds(1)), default);
        Assert.Equal(HarnessCommitOutcome.Committed, completed.Outcome);
        // The detached child still reports to the lead chat after its creating root ended.
        await agents.AppendRootMessageAsync(root.Run.RunId, "agent_one", "researcher", "lead_msg_late", "Report after root ended", default);
        Assert.Equal(0, await agents.DeliverMessagesAsync(root.Run.RunId, HarnessStoreTestFixture.Timestamp.AddSeconds(2), default));
        // No run was started by the message: the chat still has exactly the ended root.
        var chatRuns = await CountRunsAsync(fixture, root.Run.SessionId);
        Assert.Equal(1, chatRuns);
        // A later root in the same chat receives the pending mail at its first step boundary.
        var later = fixture.NewRun(3, 1, 1, 'e', 'f');
        await events.TryCreateRunAsync(later, default);
        await AdmitChildAsync(events, later, 'e');
        Assert.Equal(1, await agents.DeliverMessagesAsync(later.Run.RunId, HarnessStoreTestFixture.Timestamp.AddSeconds(3), default));
        HarnessEvent? note = null;
        await foreach (var item in events.ReadEventsAsync(later.Run.RunId, 0, default))
            if (item.Event.Kind == "run.note_added" && item.Event.SafeCode == "subagent_lead_messages_received") note = item.Event;
        Assert.NotNull(note);
        var content = await fixture.PayloadStore.ReadForModelAsync(later.Run.RunId, note!.PayloadId!.Value, default);
        using var output = JsonDocument.Parse(content.Plaintext);
        Assert.Equal("subagent_lead_messages", output.RootElement.GetProperty("type").GetString());
        Assert.Equal("Report after root ended", Assert.Single(output.RootElement.GetProperty("messages").EnumerateArray()).GetProperty("content").GetString());
        Assert.Equal(0, await agents.DeliverMessagesAsync(later.Run.RunId, HarnessStoreTestFixture.Timestamp.AddSeconds(4), default));
    }

    private static async Task<long> CountRunsAsync(HarnessStoreTestFixture fixture, SessionId session)
    {
        await using var connection = fixture.CreateRawConnection();
        await connection.OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT count(*) FROM agent_runs WHERE session_id=$session";
        command.Parameters.AddWithValue("$session", session.Value);
        return (long)(await command.ExecuteScalarAsync() ?? 0L);
    }

    [Fact]
    public async Task Child_to_sibling_mail_stays_in_the_chat_is_attributed_and_delivered_at_the_target_boundary()
    {
        var (fixture, events, agents, root) = await RunningRootAsync();
        await using var _ = fixture;
        var runA = fixture.NewRun(2, 2, 1);
        var runB = fixture.NewRun(3, 3, 1);
        await agents.CreateAsync(Child(root.Run.RunId, "agent_alpha", "inv_alpha", runA, "alpha"), default);
        await agents.CreateAsync(Child(root.Run.RunId, "agent_beta", "inv_beta", runB, "beta"), default);
        await AdmitChildAsync(events, runA, 'c');
        await AdmitChildAsync(events, runB, 'd');
        await agents.AppendFromAgentAsync(root.Run.RunId, "agent_alpha", "alpha", root.Run.RunId, "agent_beta",
            "sib_msg_one", "Look at the parser edge case", default);
        Assert.Empty(await agents.ReadPendingMessagesAsync(root.Run.RunId, "agent_alpha", default));
        Assert.Equal(1, await agents.DeliverMessagesAsync(runB.Run.RunId, HarnessStoreTestFixture.Timestamp.AddSeconds(2), default));
        HarnessEvent? note = null;
        await foreach (var item in events.ReadEventsAsync(runB.Run.RunId, 0, default))
            if (item.Event.Kind == "run.note_added" && item.Event.SafeCode == "subagent_messages_received") note = item.Event;
        Assert.NotNull(note);
        var content = await fixture.PayloadStore.ReadForModelAsync(runB.Run.RunId, note!.PayloadId!.Value, default);
        using var output = JsonDocument.Parse(content.Plaintext);
        Assert.Equal("untrusted_subagent_messages", output.RootElement.GetProperty("type").GetString());
        var message = Assert.Single(output.RootElement.GetProperty("messages").EnumerateArray());
        Assert.Equal("alpha", message.GetProperty("from").GetProperty("name").GetString());
        Assert.Equal("subagent", message.GetProperty("from").GetProperty("kind").GetString());
        Assert.Equal("agent_alpha", message.GetProperty("from").GetProperty("agent_id").GetString());
        Assert.Equal("Look at the parser edge case", message.GetProperty("content").GetString());
        // No cross-chat sibling mail: a child of another chat is not visible.
        var otherRootRun = fixture.NewRun(4, 4, 1, 'e', 'f');
        await events.TryCreateRunAsync(otherRootRun, default);
        await AdmitChildAsync(events, otherRootRun, 'e');
        var otherChild = fixture.NewRun(5, 5, 1, 'c', 'd');
        await agents.CreateAsync(Child(otherRootRun.Run.RunId, "agent_other", "inv_other", otherChild), default);
        Assert.Equal("subagent_not_found", (await Assert.ThrowsAsync<HarnessStoreException>(() =>
            agents.AppendFromAgentAsync(root.Run.RunId, "agent_alpha", "alpha", otherRootRun.Run.RunId, "agent_other",
                "sib_msg_cross", "cross chat", default))).Code);
    }
    [Fact]
    public async Task User_followup_is_attributed_to_the_user_while_lead_mail_stays_lead()
    {
        var (fixture, events, agents, root) = await RunningRootAsync();
        await using var _ = fixture;
        var childRun = fixture.NewRun(2, 2, 1);
        await agents.CreateAsync(Child(root.Run.RunId, "agent_one", "inv_one", childRun, "researcher"), default);
        await AdmitChildAsync(events, childRun, 'c');
        // The HTTP user route mints a user_ id; the root tool uses its tool-call id.
        await agents.AppendMessageAsync(root.Run.RunId, "agent_one", "user_" + new string('a', 32),
            "A human follow-up", default);
        await agents.AppendMessageAsync(root.Run.RunId, "agent_one", "call_" + new string('b', 32),
            "A lead follow-up", default);
        Assert.Equal(2, await agents.DeliverMessagesAsync(childRun.Run.RunId, HarnessStoreTestFixture.Timestamp.AddSeconds(1), default));
        HarnessEvent? note = null;
        await foreach (var item in events.ReadEventsAsync(childRun.Run.RunId, 0, default))
            if (item.Event.Kind == "run.note_added" && item.Event.SafeCode == "subagent_messages_received") note = item.Event;
        Assert.NotNull(note);
        var content = await fixture.PayloadStore.ReadForModelAsync(childRun.Run.RunId, note!.PayloadId!.Value, default);
        using var output = JsonDocument.Parse(content.Plaintext);
        var messages = output.RootElement.GetProperty("messages").EnumerateArray().ToArray();
        var user = Assert.Single(messages, message => message.GetProperty("message_id").GetString()!.StartsWith("user_", StringComparison.Ordinal));
        Assert.Equal("user", user.GetProperty("from").GetProperty("kind").GetString());
        Assert.Equal("A human follow-up", user.GetProperty("content").GetString());
        var lead = Assert.Single(messages, message => message.GetProperty("message_id").GetString()!.StartsWith("call_", StringComparison.Ordinal));
        Assert.Equal("lead", lead.GetProperty("from").GetProperty("kind").GetString());
    }

    [Fact]
    public async Task A_full_child_followup_queue_refuses_the_next_message_with_named_code()
    {
        var (fixture, events, agents, root) = await RunningRootAsync();
        await using var _ = fixture;
        var childRun = fixture.NewRun(2, 2, 1);
        await agents.CreateAsync(Child(root.Run.RunId, "agent_one", "inv_one", childRun, "researcher"), default);
        await AdmitChildAsync(events, childRun, 'c');
        for (var index = 0; index < 64; index++)
            await agents.AppendMessageAsync(root.Run.RunId, "agent_one", "m" + index, "queued follow-up", default);
        var full = await Assert.ThrowsAsync<HarnessStoreException>(() =>
            agents.AppendMessageAsync(root.Run.RunId, "agent_one", "m64", "one too many", default));
        Assert.Equal("subagent_message_queue_full", full.Code);
        Assert.Equal(64, (await agents.ReadPendingMessagesAsync(root.Run.RunId, "agent_one", default)).Count);
    }

    [Fact]
    public async Task Store_refuses_shared_workspace_for_review_children_and_plan_roots()
    {
        var (fixture, events, agents, root) = await RunningRootAsync();
        await using var _ = fixture;
        var reviewRun = fixture.NewRun(2, 2, 1);
        var review = await Assert.ThrowsAsync<HarnessStoreException>(() => agents.CreateAsync(
            new("agent_review", root.Run.RunId, "inv_review", SubagentRole.Review, reviewRun,
                Detached: true, SharedWorkspace: true), default));
        Assert.Equal("subagent_workspace_denied", review.Code);
        // Under Plan a coding child is already refused by role; a review child asking for shared
        // is refused by workspace mode, while an ordinary read-only child is accepted non-shared.
        var plan = fixture.NewRun(3, 3, 1, 'e', 'f', preset: AgentPermissionPreset.Plan);
        await events.TryCreateRunAsync(plan, default);
        await AdmitChildAsync(events, plan, 'e');
        var planShared = fixture.NewRun(4, 4, 1, 'c', 'd', preset: AgentPermissionPreset.Plan);
        var denied = await Assert.ThrowsAsync<HarnessStoreException>(() => agents.CreateAsync(
            new("agent_plan_review", plan.Run.RunId, "inv_plan_review", SubagentRole.Review, planShared,
                Detached: true, SharedWorkspace: true), default));
        Assert.Equal("subagent_workspace_denied", denied.Code);
        var planReview = fixture.NewRun(5, 5, 1, 'a', 'b', preset: AgentPermissionPreset.Plan);
        var accepted = await agents.CreateAsync(
            new("agent_plain_review", plan.Run.RunId, "inv_plain_review", SubagentRole.Review, planReview,
                Detached: true), default);
        Assert.False(accepted.SharedWorkspace);
    }

    [Fact]
    public async Task Stopping_a_child_settles_queued_followups_as_failed_with_canceled_code()
    {
        var (fixture, events, agents, root) = await RunningRootAsync();
        await using var _ = fixture;
        var childRun = fixture.NewRun(2, 2, 1);
        await agents.CreateAsync(Child(root.Run.RunId, "agent_one", "inv_one", childRun, "researcher"), default);
        await AdmitChildAsync(events, childRun, 'c');
        await agents.AppendMessageAsync(root.Run.RunId, "agent_one", "followup_one", "Queued before stop", default);
        await agents.CancelAsync(root.Run.RunId, "agent_one", default);
        var status = await agents.GetMessageStatusAsync(root.Run.RunId, "agent_one", default);
        Assert.Equal(0, status.Pending);
        Assert.Equal(0, status.Unread);
        Assert.Equal(1, status.Failed);
        Assert.Equal("subagent_canceled", status.LastFailureCode);
    }

    [Fact]
    public async Task Cancelling_the_family_settles_queued_followups_as_failed()
    {
        var (fixture, events, agents, root) = await RunningRootAsync();
        await using var _ = fixture;
        var childRun = fixture.NewRun(2, 2, 1);
        await agents.CreateAsync(Child(root.Run.RunId, "agent_one", "inv_one", childRun, "researcher"), default);
        await AdmitChildAsync(events, childRun, 'c');
        await agents.AppendMessageAsync(root.Run.RunId, "agent_one", "followup_one", "Queued before family cancel", default);
        await agents.CancelFamilyAsync(root.Run.RunId, default);
        var status = await agents.GetMessageStatusAsync(root.Run.RunId, "agent_one", default);
        Assert.Equal(0, status.Pending);
        Assert.Equal(1, status.Failed);
        Assert.Equal("subagent_canceled", status.LastFailureCode);
    }

    [Fact]
    public async Task Normal_root_end_settles_followups_only_for_its_canceled_attached_children()
    {
        var (fixture, events, agents, root) = await RunningRootAsync();
        await using var _ = fixture;
        var attachedRun = fixture.NewRun(2, 2, 1);
        await agents.CreateAsync(new("agent_attached", root.Run.RunId, "inv_attached", SubagentRole.Review, attachedRun), default);
        var detachedRun = fixture.NewRun(3, 3, 1);
        await agents.CreateAsync(Child(root.Run.RunId, "agent_detached", "inv_detached", detachedRun, "kept"), default);
        await agents.AppendMessageAsync(root.Run.RunId, "agent_attached", "m_attached", "Queued for attached child", default);
        await agents.AppendMessageAsync(root.Run.RunId, "agent_detached", "m_detached", "Queued for detached child", default);
        await agents.CancelAttachedAsync(root.Run.RunId, default);
        var attachedStatus = await agents.GetMessageStatusAsync(root.Run.RunId, "agent_attached", default);
        Assert.Equal(0, attachedStatus.Pending);
        Assert.Equal(1, attachedStatus.Failed);
        Assert.Equal("subagent_canceled", attachedStatus.LastFailureCode);
        var detachedStatus = await agents.GetMessageStatusAsync(root.Run.RunId, "agent_detached", default);
        Assert.Equal(1, detachedStatus.Pending);
        Assert.Equal(0, detachedStatus.Failed);
        var records = await agents.ListAsync(root.Run.RunId, default);
        Assert.True(Assert.Single(records, item => item.AgentId == "agent_attached").Canceled);
        Assert.False(Assert.Single(records, item => item.AgentId == "agent_detached").Canceled);
    }
}
