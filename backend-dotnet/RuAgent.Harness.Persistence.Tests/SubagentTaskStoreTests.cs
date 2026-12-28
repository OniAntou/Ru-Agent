using RuAgent.Harness.Core;
using RuAgent.Harness.Persistence.Subagents;
using RuAgent.Protocol.Subagents;
using Xunit;

namespace RuAgent.Harness.Persistence.Tests;

public sealed class SubagentTaskStoreTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 28, 1, 0, 0, TimeSpan.Zero);

    private static async Task<string> SeedSessionAsync(HarnessStoreTestFixture fixture)
    {
        var session = "session_" + Guid.NewGuid().ToString("N");
        await using var connection = fixture.CreateRawConnection();
        await connection.OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO business_sessions(session_id,document,summary,updated_at_utc) VALUES($session,$document,'{}',$now)";
        command.Parameters.AddWithValue("$session", session);
        command.Parameters.AddWithValue("$document", new byte[] { 0x7b, 0x7d });
        command.Parameters.AddWithValue("$now", T0.ToString("O"));
        await command.ExecuteNonQueryAsync();
        return session;
    }

    private static SubagentTaskActor Actor(string session, string id, string root, string name, bool isRoot = false,
        bool canWrite = true) => new(id, "run_" + id, root, session, name, isRoot, canWrite);

    [Fact]
    public async Task Tasks_are_durable_and_dependencies_block_claim_until_completion()
    {
        await using var fixture = await HarnessStoreTestFixture.CreateAsync();
        var session = await SeedSessionAsync(fixture);
        var store = new SqliteSubagentTaskStore(fixture.Options);
        var lead = Actor(session, "lead", "run_lead", "lead", isRoot: true);
        var worker = Actor(session, "agent_w", "run_lead", "worker");
        var first = await store.CreateAsync(session, lead, "Parse", "Parse the inputs", null, ["src/Parser"], null, null, T0, default);
        var second = await store.CreateAsync(session, lead, "Test", "Write tests", [first.TaskId], ["src/parser"], null, null, T0, default);
        Assert.Equal("task-1", first.TaskId);
        Assert.Equal("task-2", second.TaskId);
        Assert.Equal(SubagentTaskAccess.WorkspaceWrite, first.RequiredAccess);
        var claimed = await store.UpdateAsync(session, worker, first.TaskId, 1, SubagentTaskAction.Claim, ct: default, now: T0.AddMinutes(1));
        Assert.Equal(SubagentTaskStatus.InProgress, claimed.Status);
        Assert.Equal(worker.AgentId, claimed.OwnerAgentId);
        var activeTasks = await store.ListAsync(session, default);
        Assert.Contains(SubagentTaskRules.OverlapWarnings(second, activeTasks), warning => warning.Contains("task-1", StringComparison.Ordinal));
        var blocked = await Assert.ThrowsAsync<HarnessStoreException>(() => store.UpdateAsync(
            session, worker, second.TaskId, 1, SubagentTaskAction.Claim, ct: default, now: T0.AddMinutes(1)));
        Assert.Equal("subagent_task_blocked", blocked.Code);
        var stale = await Assert.ThrowsAsync<HarnessStoreException>(() => store.UpdateAsync(
            session, worker, first.TaskId, 1, SubagentTaskAction.Complete, ct: default, now: T0.AddMinutes(2)));
        Assert.Equal("subagent_task_stale_revision", stale.Code);
        var completed = await store.UpdateAsync(session, worker, first.TaskId, 2, SubagentTaskAction.Complete,
            ct: default, now: T0.AddMinutes(2));
        Assert.Equal(SubagentTaskStatus.Completed, completed.Status);
        Assert.NotNull(completed.CompletedAt);
        var secondClaimed = await store.UpdateAsync(session, worker, second.TaskId, 1, SubagentTaskAction.Claim,
            ct: default, now: T0.AddMinutes(3));
        Assert.Equal(SubagentTaskStatus.InProgress, secondClaimed.Status);
        var all = await store.ListAsync(session, default);
        Assert.Equal(2, all.Count);
    }

    [Fact]
    public async Task Creation_is_idempotent_and_conflicts_on_a_reused_key_with_different_content()
    {
        await using var fixture = await HarnessStoreTestFixture.CreateAsync();
        var session = await SeedSessionAsync(fixture);
        var store = new SqliteSubagentTaskStore(fixture.Options);
        var lead = Actor(session, "lead", "run_lead", "lead", isRoot: true);
        var first = await store.CreateAsync(session, lead, "Inspect", "Details", null, null, null, "call-1", T0, default);
        var replay = await store.CreateAsync(session, lead, "Inspect", "Details", null, null, null, "call-1", T0.AddMinutes(1), default);
        Assert.Equal(first.TaskId, replay.TaskId);
        var conflict = await Assert.ThrowsAsync<HarnessStoreException>(() => store.CreateAsync(
            session, lead, "Different", "Details", null, null, null, "call-1", T0.AddMinutes(2), default));
        Assert.Equal("idempotency_conflict", conflict.Code);
    }

    [Fact]
    public async Task Dependency_graph_rejects_cycles_and_dependents_block_deletion()
    {
        await using var fixture = await HarnessStoreTestFixture.CreateAsync();
        var session = await SeedSessionAsync(fixture);
        var store = new SqliteSubagentTaskStore(fixture.Options);
        var lead = Actor(session, "lead", "run_lead", "lead", isRoot: true);
        var a = await store.CreateAsync(session, lead, "A", "", null, null, null, null, T0, default);
        var b = await store.CreateAsync(session, lead, "B", "", [a.TaskId], null, null, null, T0, default);
        var cycle = await Assert.ThrowsAsync<HarnessStoreException>(() => store.UpdateAsync(session, lead, a.TaskId,
            a.Revision, SubagentTaskAction.SetDependencies, blockedBy: [b.TaskId], ct: default, now: T0.AddMinutes(1)));
        Assert.Equal("subagent_task_dependency_cycle", cycle.Code);
        var dependents = await Assert.ThrowsAsync<HarnessStoreException>(() => store.UpdateAsync(session, lead, a.TaskId,
            a.Revision, SubagentTaskAction.Delete, ct: default, now: T0.AddMinutes(1)));
        Assert.Equal("subagent_task_has_dependents", dependents.Code);
        await store.UpdateAsync(session, lead, b.TaskId, b.Revision, SubagentTaskAction.Delete, ct: default, now: T0.AddMinutes(2));
        await store.UpdateAsync(session, lead, a.TaskId, a.Revision, SubagentTaskAction.Delete, ct: default, now: T0.AddMinutes(3));
        Assert.Empty(await store.ListAsync(session, default));
        var tombstone = await store.GetAsync(session, a.TaskId, default);
        Assert.Equal(SubagentTaskStatus.Deleted, tombstone!.Status);
    }

    [Fact]
    public async Task Access_owner_and_lead_rules_are_enforced()
    {
        await using var fixture = await HarnessStoreTestFixture.CreateAsync();
        var session = await SeedSessionAsync(fixture);
        var store = new SqliteSubagentTaskStore(fixture.Options);
        var lead = Actor(session, "lead", "run_lead", "lead", isRoot: true);
        var reader = Actor(session, "agent_r", "run_lead", "reader", canWrite: false);
        var worker = Actor(session, "agent_w", "run_lead", "worker");
        var other = Actor(session, "agent_o", "run_lead", "other");
        var writeTask = await store.CreateAsync(session, lead, "Edit", "Write files", null, ["src"], SubagentTaskAccess.WorkspaceWrite, null, T0, default);
        var denied = await Assert.ThrowsAsync<HarnessStoreException>(() => store.UpdateAsync(
            session, reader, writeTask.TaskId, 1, SubagentTaskAction.Claim, ct: default, now: T0.AddMinutes(1)));
        Assert.Equal("subagent_task_access_denied", denied.Code);
        var readTask = await store.CreateAsync(session, lead, "Review", "Read only", null, null, SubagentTaskAccess.Any, null, T0, default);
        var claimed = await store.UpdateAsync(session, reader, readTask.TaskId, 1, SubagentTaskAction.Claim, ct: default, now: T0.AddMinutes(2));
        Assert.Equal(SubagentTaskStatus.InProgress, claimed.Status);
        var nonOwner = await Assert.ThrowsAsync<HarnessStoreException>(() => store.UpdateAsync(
            session, other, readTask.TaskId, claimed.Revision, SubagentTaskAction.Complete, ct: default, now: T0.AddMinutes(3)));
        Assert.Equal("subagent_task_unauthorized", nonOwner.Code);
        var reassigned = await store.UpdateAsync(session, lead, readTask.TaskId, claimed.Revision, SubagentTaskAction.Reassign,
            owner: new(worker.AgentId, worker.RootRunId, worker.Name, true), ct: default, now: T0.AddMinutes(4));
        Assert.Equal(worker.AgentId, reassigned.OwnerAgentId);
        var childReassign = await Assert.ThrowsAsync<HarnessStoreException>(() => store.UpdateAsync(
            session, worker, readTask.TaskId, reassigned.Revision, SubagentTaskAction.Reassign,
            owner: new(other.AgentId, other.RootRunId, other.Name, true), ct: default, now: T0.AddMinutes(5)));
        Assert.Equal("subagent_task_lead_required", childReassign.Code);
    }

    [Fact]
    public async Task Write_scope_normalization_and_overlap_are_case_insensitive_and_advisory()
    {
        Assert.Equal("src/Parser", SubagentTaskRules.NormalizeWriteScope(" .\\src\\Parser\\ "));
        Assert.Null(SubagentTaskRules.NormalizeWriteScope("../outside"));
        Assert.Null(SubagentTaskRules.NormalizeWriteScope("C:/absolute"));
        Assert.True(SubagentTaskRules.ScopesOverlap("src/Parser", "src/parser/sub"));
        Assert.False(SubagentTaskRules.ScopesOverlap("src/par", "src/parser"));
        Assert.True(SubagentTaskRules.IsReady(
            new("s", "task-1", 1, 1, "t", "", SubagentTaskStatus.Pending, null, null, null, [], [], SubagentTaskAccess.Any, null, null, T0, T0, null),
            [new("s", "task-1", 1, 1, "t", "", SubagentTaskStatus.Pending, null, null, null, [], [], SubagentTaskAccess.Any, null, null, T0, T0, null)]));
    }
}
