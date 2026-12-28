extern alias Broker;

using System.Text.Json;
using System.Text.Json.Nodes;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Policy;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Persistence;
using RuAgent.Harness.Persistence.Subagents;
using RuAgent.Harness.Persistence.Workspace;
using RuAgent.Protocol.Harness;
using RuAgent.Protocol.Subagents;
using RuBackend.Harness;
using RuBackend.Harness.Broker;
using RuBackend.Harness.Subagents;
using RuBackend.Harness.Workspace;
using Xunit;

namespace RuBackend.Tests.Harness;

public sealed partial class SubagentNativeControlTests
{
    [Fact]
    public async Task Root_and_coding_child_share_the_durable_task_board_through_broker_callbacks()
    {
        await using var storage = await BackendHarnessTestFixture.CreateAsync();
        using var files = new FixtureFileAttributes(storage.RootPath);
        var repo = Path.Combine(storage.RootPath, "repo");
        Directory.CreateDirectory(repo);
        await File.WriteAllTextAsync(Path.Combine(repo, "a.txt"), "parent");
        await InitializeRepoAsync(repo);
        var familySession = new RuBackend.Business.Sessions.SessionStore(
            new RuBackend.Business.DataPaths(Path.Combine(storage.RootPath, "settings.json"),
                Path.Combine(storage.RootPath, "sessions"), Path.Combine(storage.RootPath, "activity.log")),
            TimeProvider.System);
        var sessionId = (await familySession.CreateAsync(default))!;
        SubagentControlDispatcher? dispatch = null;
        using var execution = new InProcessExecutionFixture(repo, subagentControls: true,
            subagents: new Lazy<SubagentControlDispatcher>(() => dispatch!));
        var seeded = await storage.SeedRunWithEncryptedWorkspaceAsync(new(HarnessRunState.Running),
            "run_" + new string('a', 32), sessionId, repo, preset: AgentPermissionPreset.Standard);
        var root = seeded.Run;
        var resolver = new WindowsWorkspaceIdentityResolver();
        var policy = PolicySnapshotCanonicalizer.Create(1, root.Preset, await resolver.ResolveAsync(repo, default), [], BackendHarnessTestFixture.Timestamp);
        var roots = new AgentRuntimeRootRegistry();
        roots.Register(root.RunId, repo, policy);
        var gateway = await execution.Factory.CreateAsync(repo, policy, root.RunId, root.SessionId.Value, default);
        var agents = new SqliteSubagentStore(storage.Options, storage.PayloadStore);
        var protector = new WorkspaceJournalProtector(storage.KeyStore);
        var scopes = new SqliteSubagentScopeStore(storage.Options, protector);
        var pins = new SqliteAgentRunProviderSelectionStore(storage.Options);
        var paths = new SubagentWorkspaceStorage(Path.Combine(storage.RootPath, "workspaces"));
        var allocations = new SqliteSubagentWorkspaceAllocationStore(storage.Options, protector);
        var workspace = new SubagentWorkspaceFactory(execution.Factory,
            new WorkspaceTrustService(resolver, new SqliteWorkspaceStore(storage.Options), new WorkspaceTrustRequestStore(storage.Options), storage.KeyStore),
            paths.Root, allocations);
        using var children = new SubagentRunFactory(storage.EventStore, agents, pins, storage.PayloadStore, scopes,
            roots, new Selection(), workspace, new SystemTimeProvider(), execution.Factory);
        var cancel = new SubagentCancellationCoordinator(storage.EventStore, agents,
            new Cleanup(storage, execution, roots), new SystemTimeProvider());
        var results = new SqliteSubagentResultStore(storage.Options, storage.PayloadStore);
        var changes = new SqliteSubagentChangeSetStore(storage.Options, protector);
        var journal = new SqliteSubagentApplyJournal(storage.Options, protector);
        using var apply = new SubagentApplyService(storage.EventStore, agents, results, changes, journal, execution.Factory);
        var taskStore = new SqliteSubagentTaskStore(storage.Options);
        var taskBoard = new SubagentTaskBoardService(storage.EventStore, agents, taskStore, new SystemTimeProvider());
        dispatch = new(storage.EventStore, agents, children, cancel, apply, taskBoard);

        static ToolProposal Proposal(RunId runId, string tool, object arguments, char call) => new(runId,
            new("step_" + new string('d', 32)), new("call_" + new string(call, 32)), "provider_" + call,
            1, tool, "1.0.0", JsonSerializer.SerializeToElement(arguments));

        async Task<ToolExecutionReceipt> Execute(IToolGateway target, ToolProposal proposal)
        {
            var decision = await target.EvaluateAsync(proposal, default);
            Assert.True(decision.Decision == PolicyDecision.Allow, $"{proposal.ToolId}: {decision.Decision} {decision.SafeCode} {decision.DenyHint}");
            var prepared = await target.PrepareAsync(new(proposal, new("exec_" + Guid.NewGuid().ToString("N")),
                decision.CanonicalIntentToken!, decision.GatewayGeneration), default);
            return await target.ExecuteAsync(prepared, _ => ValueTask.CompletedTask, default);
        }

        var spawn = Proposal(root.RunId, "agent_spawn", new { task = "Do shared task work" }, 'b');
        var spawned = await Execute(gateway, spawn);
        Assert.Equal(ToolExecutionOutcome.Succeeded, spawned.Outcome);
        using var spawnOutput = JsonDocument.Parse(spawned.ModelContent);
        var agentId = spawnOutput.RootElement.GetProperty("agent_id").GetString()!;
        var record = Assert.Single(await agents.ListAsync(root.RunId, default));
        Assert.True(await agents.TryAdmitAsync(agentId, DateTimeOffset.UtcNow, default));
        var attempt = (await agents.GetLatestAttemptAsync(root.RunId, agentId, default))!;
        var scope = (await scopes.GetAsync(attempt.Run.RunId, default))!;
        var childPolicy = PolicySnapshotMapper.FromWire(BrokerPolicyContracts.ReadSnapshot(JsonNode.Parse(scope.PolicySnapshotJson)!.AsObject()));
        var childGateway = await execution.Factory.CreateAsync(scope.WorkspaceRoot, childPolicy, attempt.Run.RunId, attempt.Run.SessionId.Value, default);
        Assert.True(await new SubagentRuntimeBinder(storage.EventStore, agents, scopes, execution.Factory)
            .BindAsync(attempt.Run.RunId, scope.WorkspaceRoot, childPolicy, default));

        var created = await Execute(gateway, Proposal(root.RunId, "team_task_create", new { subject = "Review parser", description = "Inspect bounds" }, 'c'));
        Assert.True(created.Outcome == ToolExecutionOutcome.Succeeded, $"team_task_create failed: {created.Code} {System.Text.Encoding.UTF8.GetString(created.ModelContent.Span)}");
        using var createdJson = JsonDocument.Parse(created.ModelContent);
        var taskId = createdJson.RootElement.GetProperty("task").GetProperty("task_id").GetString()!;
        Assert.Equal("task-1", taskId);

        var claim = await Execute(childGateway, Proposal(attempt.Run.RunId, "team_task_update", new { task_id = taskId, expected_revision = 1, change = "claim" }, 'e'));
        Assert.Equal(ToolExecutionOutcome.Succeeded, claim.Outcome);
        using var claimed = JsonDocument.Parse(claim.ModelContent);
        Assert.Equal("in_progress", claimed.RootElement.GetProperty("task").GetProperty("status").GetString());
        Assert.Equal(agentId, claimed.RootElement.GetProperty("task").GetProperty("owner_agent_id").GetString());
        // The view's owner label is the child's short name (auto agent-1), not the opaque id.
        Assert.Equal("agent-1", claimed.RootElement.GetProperty("task").GetProperty("owner").GetString());
        // Invalid filter combinations are refused by the contract before any traversal.
        var invalidFilter = await gateway.EvaluateAsync(Proposal(root.RunId, "team_task_list",
            new { status = "completed", owner = "lead", unowned = true }, '3'), default);
        Assert.Equal(PolicyDecision.Deny, invalidFilter.Decision);
        Assert.Equal("invalid_subagent_arguments", invalidFilter.SafeCode);
        var complete = await Execute(childGateway, Proposal(attempt.Run.RunId, "team_task_update", new { task_id = taskId, expected_revision = 2, change = "complete" }, 'f'));
        Assert.Equal(ToolExecutionOutcome.Succeeded, complete.Outcome);
        var listed = await Execute(gateway, Proposal(root.RunId, "team_task_list", new { status = "completed", owner = "agent-1" }, 'a'));
        Assert.Equal(ToolExecutionOutcome.Succeeded, listed.Outcome);
        using var listJson = JsonDocument.Parse(listed.ModelContent);
        var listedTask = Assert.Single(listJson.RootElement.GetProperty("tasks").EnumerateArray());
        Assert.Equal("agent-1", listedTask.GetProperty("owner").GetString());
        Assert.Equal(1, listJson.RootElement.GetProperty("total").GetInt32());
        Assert.Equal(JsonValueKind.Null, listJson.RootElement.GetProperty("next_cursor").ValueKind);
        Assert.Equal(agentId, record.AgentId);

        // Only the Lead may reassign; a child attempt is refused with the named code.
        var extra = await Execute(gateway, Proposal(root.RunId, "team_task_create", new { subject = "Reassign me" }, 'd'));
        Assert.Equal(ToolExecutionOutcome.Succeeded, extra.Outcome);
        using var extraJson = JsonDocument.Parse(extra.ModelContent);
        var extraId = extraJson.RootElement.GetProperty("task").GetProperty("task_id").GetString()!;
        var childReassign = await Execute(childGateway, Proposal(attempt.Run.RunId, "team_task_update",
            new { task_id = extraId, expected_revision = 1, change = "reassign", owner = "agent-1" }, '7'));
        Assert.Equal(ToolExecutionOutcome.Failed, childReassign.Outcome);
        Assert.Equal("subagent_task_lead_required", childReassign.Code);
        // The Lead reassigns by short name; owner labels and the owner filter carry the name.
        var reassigned = await Execute(gateway, Proposal(root.RunId, "team_task_update",
            new { task_id = extraId, expected_revision = 1, change = "reassign", owner = "agent-1" }, '8'));
        Assert.Equal(ToolExecutionOutcome.Succeeded, reassigned.Outcome);
        using var reassignedJson = JsonDocument.Parse(reassigned.ModelContent);
        Assert.Equal("agent-1", reassignedJson.RootElement.GetProperty("task").GetProperty("owner").GetString());
        Assert.Equal(agentId, reassignedJson.RootElement.GetProperty("task").GetProperty("owner_agent_id").GetString());
        var fetched = await Execute(gateway, Proposal(root.RunId, "team_task_get", new { task_id = extraId }, '9'));
        Assert.Equal(ToolExecutionOutcome.Succeeded, fetched.Outcome);
        using var fetchedJson = JsonDocument.Parse(fetched.ModelContent);
        Assert.Equal("agent-1", fetchedJson.RootElement.GetProperty("task").GetProperty("owner").GetString());
        var filtered = await Execute(gateway, Proposal(root.RunId, "team_task_list", new { owner = "agent-1", status = "in_progress" }, '1'));
        Assert.Equal(ToolExecutionOutcome.Succeeded, filtered.Outcome);
        using var filteredJson = JsonDocument.Parse(filtered.ModelContent);
        Assert.Equal(extraId, Assert.Single(filteredJson.RootElement.GetProperty("tasks").EnumerateArray()).GetProperty("task_id").GetString());
        Assert.Equal(1, filteredJson.RootElement.GetProperty("total").GetInt32());
        Assert.Equal(JsonValueKind.Null, filteredJson.RootElement.GetProperty("next_cursor").ValueKind);
        // Explicit owner:null unassigns the in-progress task back to unowned pending.
        var unassigned = await Execute(gateway, Proposal(root.RunId, "team_task_update",
            new { task_id = extraId, expected_revision = 2, change = "reassign", owner = (string?)null }, '4'));
        Assert.Equal(ToolExecutionOutcome.Succeeded, unassigned.Outcome);
        using var unassignedJson = JsonDocument.Parse(unassigned.ModelContent);
        var unassignedTask = unassignedJson.RootElement.GetProperty("task");
        Assert.Equal("pending", unassignedTask.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, unassignedTask.GetProperty("owner").ValueKind);
        Assert.Equal(JsonValueKind.Null, unassignedTask.GetProperty("owner_agent_id").ValueKind);
        // The store supports it; the wire contract, schema and dispatcher now accept explicit null too.
        var missing = await Execute(gateway, Proposal(root.RunId, "team_task_get", new { task_id = "task-99" }, '2'));
        Assert.Equal(ToolExecutionOutcome.Failed, missing.Outcome);
        Assert.Equal("subagent_task_not_found", missing.Code);
    }
}
