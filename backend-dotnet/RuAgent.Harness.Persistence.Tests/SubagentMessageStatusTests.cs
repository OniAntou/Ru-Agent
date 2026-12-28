using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Core.Subagents;
using RuAgent.Harness.Persistence.Subagents;
using RuAgent.Protocol.Subagents;
using Xunit;

namespace RuAgent.Harness.Persistence.Tests;

public sealed class SubagentMessageStatusTests
{
    [Fact]
    public async Task Queued_and_bound_followups_are_pending_until_a_terminal_attempt_leaves_them_unread()
    {
        await using var fixture = await HarnessStoreTestFixture.CreateAsync();
        await fixture.RegisterWorkspaceAsync(1);
        var events = fixture.CreateEventStore();
        var root = fixture.NewRun(1, 1, 1);
        await events.TryCreateRunAsync(root, default);
        var agents = new SqliteSubagentStore(fixture.Options, fixture.PayloadStore);
        var child = fixture.NewRun(2, 2, 1);
        await agents.CreateAsync(new("agent_one", root.Run.RunId, "spawn_one", SubagentRole.Review, child), default);
        await new SqliteAgentRunProviderSelectionStore(fixture.Options).PinAsync(child.Run.RunId,
            new("Custom OpenAI", "custom", "chat_completions", "https://example.invalid/v1/", "fixture", null, "{}", null), default);
        Assert.Equal(SubagentMessageStatus.Empty, await agents.GetMessageStatusAsync(root.Run.RunId, "agent_one", default));
        await agents.AppendMessageAsync(root.Run.RunId, "agent_one", "message_one", "First follow-up", default);
        Assert.Equal(new SubagentMessageStatus(1, 0, 0), await agents.GetMessageStatusAsync(root.Run.RunId, "agent_one", default));
        await events.CommitAsync(SubagentAdmission.CreateTerminalCommit(child.Run, new("evt_" + new string('f', 32)),
            false, "fixture_failure", HarnessStoreTestFixture.Timestamp), default);
        await agents.AppendMessageAsync(root.Run.RunId, "agent_one", "message_two", "Second follow-up", default);
        Assert.Equal(new SubagentMessageStatus(2, 0, 0), await agents.GetMessageStatusAsync(root.Run.RunId, "agent_one", default));

        var next = fixture.NewRun(3, 2, 1, idempotencyHashCharacter: 'c', requestHashCharacter: 'd');
        var continuation = await agents.CreateContinuationAsync(root.Run.RunId, "agent_one", child.Run.RunId, next, default);
        Assert.Equal(2, continuation!.AttemptNumber);
        // Both messages are now scheduled onto the live continuation attempt.
        Assert.Equal(new SubagentMessageStatus(2, 0, 0), await agents.GetMessageStatusAsync(root.Run.RunId, "agent_one", default));

        await events.CommitAsync(SubagentAdmission.CreateTerminalCommit(next.Run, new("evt_" + new string('e', 32)),
            false, "fixture_failure", HarnessStoreTestFixture.Timestamp), default);
        var unread = new SubagentMessageStatus(0, 2, 0);
        Assert.Equal(unread, await agents.GetMessageStatusAsync(root.Run.RunId, "agent_one", default));
        Assert.Empty(await agents.ListContinuationCandidatesAsync(null, default));
        var snapshot = await new SqliteSubagentSnapshotReader(fixture.Options, fixture.PayloadStore).ReadAsync(root.Run.RunId, default);
        Assert.Equal(unread, Assert.Single(snapshot.Agents).Messages);
    }

    [Fact]
    public async Task Followups_after_three_attempts_keep_creating_attempts_and_cancel_is_revived_by_a_followup()
    {
        await using var fixture = await HarnessStoreTestFixture.CreateAsync();
        await fixture.RegisterWorkspaceAsync(1);
        var events = fixture.CreateEventStore();
        var root = fixture.NewRun(1, 1, 1);
        await events.TryCreateRunAsync(root, default);
        var agents = new SqliteSubagentStore(fixture.Options, fixture.PayloadStore);
        var first = fixture.NewRun(2, 2, 1);
        await agents.CreateAsync(new("agent_one", root.Run.RunId, "spawn_one", SubagentRole.Review, first), default);
        await new SqliteAgentRunProviderSelectionStore(fixture.Options).PinAsync(first.Run.RunId,
            new("Custom OpenAI", "custom", "chat_completions", "https://example.invalid/v1/", "fixture", null, "{}", null), default);
        await events.CommitAsync(SubagentAdmission.CreateTerminalCommit(first.Run, new("evt_" + new string('b', 32)),
            false, "fixture_failure", HarnessStoreTestFixture.Timestamp), default);
        await agents.AppendMessageAsync(root.Run.RunId, "agent_one", "message_one", "First follow-up", default);
        var second = fixture.NewRun(3, 2, 1, idempotencyHashCharacter: 'c', requestHashCharacter: 'd');
        await agents.CreateContinuationAsync(root.Run.RunId, "agent_one", first.Run.RunId, second, default);
        await agents.AppendMessageAsync(root.Run.RunId, "agent_one", "message_two", "Second follow-up", default);
        await events.CommitAsync(SubagentAdmission.CreateTerminalCommit(second.Run, new("evt_" + new string('e', 32)),
            false, "fixture_failure", HarnessStoreTestFixture.Timestamp), default);
        var third = fixture.NewRun(4, 2, 1, idempotencyHashCharacter: 'e', requestHashCharacter: 'f');
        await agents.CreateContinuationAsync(root.Run.RunId, "agent_one", second.Run.RunId, third, default);
        await agents.AppendMessageAsync(root.Run.RunId, "agent_one", "message_three", "Third follow-up", default);
        await events.CommitAsync(SubagentAdmission.CreateTerminalCommit(third.Run, new("evt_" + new string('1', 32)),
            false, "fixture_failure", HarnessStoreTestFixture.Timestamp), default);
        Assert.Equal(new SubagentMessageStatus(1, 2, 0), await agents.GetMessageStatusAsync(root.Run.RunId, "agent_one", default));

        // The third attempt ending is no longer an exhaustion wall: a follow-up queues and a
        // fourth attempt is created with the result version matching the attempt number.
        await agents.AppendMessageAsync(root.Run.RunId, "agent_one", "message_four", "Fourth follow-up", default);
        var candidate = Assert.Single(await agents.ListContinuationCandidatesAsync(null, default));
        Assert.Equal(third.Run.RunId, candidate.PreviousRunId);
        var fourth = fixture.NewRun(5, 2, 1, idempotencyHashCharacter: '1', requestHashCharacter: '2');
        var next = await agents.CreateContinuationAsync(root.Run.RunId, "agent_one", third.Run.RunId, fourth, default);
        Assert.Equal(4, next!.AttemptNumber);
        Assert.Equal(new SubagentMessageStatus(2, 2, 0), await agents.GetMessageStatusAsync(root.Run.RunId, "agent_one", default));

        // Stopping the child settles its queued follow-ups, and a later follow-up revives it.
        await agents.CancelAsync(root.Run.RunId, "agent_one", default);
        await events.CommitAsync(SubagentAdmission.CreateTerminalCommit(fourth.Run, new("evt_" + new string('3', 32)),
            true, "subagent_canceled", HarnessStoreTestFixture.Timestamp), default);
        Assert.True((await agents.FindVisibleAsync(root.Run.RunId, "agent_one", default))!.Canceled);
        Assert.Equal(new SubagentMessageStatus(0, 0, 4, "subagent_canceled"),
            await agents.GetMessageStatusAsync(root.Run.RunId, "agent_one", default));
        await agents.AppendMessageAsync(root.Run.RunId, "agent_one", "message_five", "Continue after stop", default);
        candidate = Assert.Single(await agents.ListContinuationCandidatesAsync(null, default));
        Assert.Equal(fourth.Run.RunId, candidate.PreviousRunId);
        var fifth = fixture.NewRun(6, 2, 1, idempotencyHashCharacter: '3', requestHashCharacter: '4');
        next = await agents.CreateContinuationAsync(root.Run.RunId, "agent_one", fourth.Run.RunId, fifth, default);
        Assert.Equal(5, next!.AttemptNumber);
        Assert.False((await agents.FindVisibleAsync(root.Run.RunId, "agent_one", default))!.Canceled);
        Assert.Equal(new SubagentMessageStatus(1, 0, 4, "subagent_canceled"),
            await agents.GetMessageStatusAsync(root.Run.RunId, "agent_one", default));
        var snapshot = await new SqliteSubagentSnapshotReader(fixture.Options, fixture.PayloadStore).ReadAsync(root.Run.RunId, default);
        var listed = Assert.Single(snapshot.Agents);
        Assert.Equal(5, listed.Attempts.Count);
        Assert.False(listed.Agent.Canceled);
    }

    [Fact]
    public async Task A_failed_continuation_is_visible_on_the_pending_message()
    {
        await using var fixture = await HarnessStoreTestFixture.CreateAsync();
        await fixture.RegisterWorkspaceAsync(1);
        var events = fixture.CreateEventStore();
        var root = fixture.NewRun(1, 1, 1);
        await events.TryCreateRunAsync(root, default);
        var agents = new SqliteSubagentStore(fixture.Options, fixture.PayloadStore);
        var first = fixture.NewRun(2, 2, 1);
        await agents.CreateAsync(new("agent_one", root.Run.RunId, "spawn_one", SubagentRole.Review, first), default);
        await new SqliteAgentRunProviderSelectionStore(fixture.Options).PinAsync(first.Run.RunId,
            new("Custom OpenAI", "custom", "chat_completions", "https://example.invalid/v1/", "fixture", null, "{}", null), default);
        await events.CommitAsync(SubagentAdmission.CreateTerminalCommit(first.Run, new("evt_" + new string('b', 32)),
            false, "fixture_failure", HarnessStoreTestFixture.Timestamp), default);
        await agents.AppendMessageAsync(root.Run.RunId, "agent_one", "message_one", "First follow-up", default);
        var candidate = Assert.Single(await agents.ListContinuationCandidatesAsync(null, default));
        await agents.RecordContinuationFailureAsync(candidate, "subagent_continuation_history_incomplete", default);
        var failed = new SubagentMessageStatus(0, 0, 1, "subagent_continuation_history_incomplete");
        Assert.Equal(failed, await agents.GetMessageStatusAsync(root.Run.RunId, "agent_one", default));
        Assert.Empty(await agents.ListContinuationCandidatesAsync(null, default));
        var pending = await agents.ReadPendingMessagesAsync(root.Run.RunId, "agent_one", default);
        Assert.Equal("subagent_continuation_history_incomplete", Assert.Single(pending).ContinuationErrorCode);
    }
}
