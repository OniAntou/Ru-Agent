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
    public async Task Followup_is_accepted_while_attempt_three_runs_refused_once_terminal_and_failure_is_visible()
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
        // A message queued while attempt 2 is still live waits for the next attempt.
        await agents.AppendMessageAsync(root.Run.RunId, "agent_one", "message_two", "Second follow-up", default);
        await events.CommitAsync(SubagentAdmission.CreateTerminalCommit(second.Run, new("evt_" + new string('e', 32)),
            false, "fixture_failure", HarnessStoreTestFixture.Timestamp), default);
        var third = fixture.NewRun(4, 2, 1, idempotencyHashCharacter: 'e', requestHashCharacter: 'f');
        await agents.CreateContinuationAsync(root.Run.RunId, "agent_one", second.Run.RunId, third, default);
        Assert.False(await agents.IsAttemptLimitExhaustedAsync(root.Run.RunId, "agent_one", default));
        // The final attempt may still read a message at a step boundary, so queue while it is live.
        await agents.AppendMessageAsync(root.Run.RunId, "agent_one", "message_three", "Third follow-up", default);
        Assert.Equal(new SubagentMessageStatus(2, 1, 0), await agents.GetMessageStatusAsync(root.Run.RunId, "agent_one", default));

        await events.CommitAsync(SubagentAdmission.CreateTerminalCommit(third.Run, new("evt_" + new string('1', 32)),
            false, "fixture_failure", HarnessStoreTestFixture.Timestamp), default);
        Assert.True(await agents.IsAttemptLimitExhaustedAsync(root.Run.RunId, "agent_one", default));
        Assert.Equal(new SubagentMessageStatus(1, 2, 0), await agents.GetMessageStatusAsync(root.Run.RunId, "agent_one", default));
        var refused = await Assert.ThrowsAsync<HarnessStoreException>(() => agents.AppendMessageAsync(
            root.Run.RunId, "agent_one", "message_four", "One too many", default));
        Assert.Equal("subagent_attempt_limit", refused.Code);
        Assert.DoesNotContain(await agents.ReadPendingMessagesAsync(root.Run.RunId, "agent_one", default),
            message => message.MessageId == "message_four");

        var candidate = Assert.Single(await agents.ListContinuationCandidatesAsync(null, default));
        await agents.RecordContinuationFailureAsync(candidate, "subagent_attempt_limit", default);
        var failed = new SubagentMessageStatus(0, 2, 1, "subagent_attempt_limit");
        Assert.Equal(failed, await agents.GetMessageStatusAsync(root.Run.RunId, "agent_one", default));
        Assert.Empty(await agents.ListContinuationCandidatesAsync(null, default));
        var pending = await agents.ReadPendingMessagesAsync(root.Run.RunId, "agent_one", default);
        Assert.Null(Assert.Single(pending, message => message.MessageId == "message_one").ContinuationErrorCode);
        Assert.Null(Assert.Single(pending, message => message.MessageId == "message_two").ContinuationErrorCode);
        Assert.Equal("subagent_attempt_limit",
            Assert.Single(pending, message => message.MessageId == "message_three").ContinuationErrorCode);
        Assert.Equal(failed, Assert.Single((await new SqliteSubagentSnapshotReader(fixture.Options, fixture.PayloadStore)
            .ReadAsync(root.Run.RunId, default)).Agents).Messages);
    }
}
