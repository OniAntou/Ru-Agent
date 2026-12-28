extern alias Broker;

using System.Text;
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
    public async Task Shared_workspace_child_writes_the_root_checkout_and_publishes_without_change_set()
    {
        await using var storage = await BackendHarnessTestFixture.CreateAsync();
        using var files = new FixtureFileAttributes(storage.RootPath);
        var repo = Path.Combine(storage.RootPath, "repo");
        Directory.CreateDirectory(repo);
        await File.WriteAllTextAsync(Path.Combine(repo, "a.txt"), "parent");
        await InitializeRepoAsync(repo);
        SubagentControlDispatcher? dispatch = null;
        using var execution = new InProcessExecutionFixture(repo, subagentControls: true,
            subagents: new Lazy<SubagentControlDispatcher>(() => dispatch!));
        var seeded = await storage.SeedRunWithEncryptedWorkspaceAsync(new(HarnessRunState.Running),
            "run_" + new string('a', 32), new string('a', 32), repo, preset: AgentPermissionPreset.Standard);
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
        using var publisher = new SubagentCodingResultPublisher(storage.EventStore, agents, scopes, changes, results,
            journal, roots, execution.Factory, paths);
        dispatch = new(storage.EventStore, agents, children, cancel, apply);

        static ToolProposal Proposal(RunId rootId, string tool, object arguments, char call) => new(rootId,
            new("step_" + new string('d', 32)), new("call_" + new string(call, 32)), "provider_" + call,
            1, tool, "1.0.0", JsonSerializer.SerializeToElement(arguments));

        var spawn = Proposal(root.RunId, "agent_spawn", new { task = "Edit the shared checkout", workspace = "shared" }, 'b');
        var spawnDecision = await gateway.EvaluateAsync(spawn, default);
        Assert.Equal(PolicyDecision.Allow, spawnDecision.Decision);
        var spawnPrepared = await gateway.PrepareAsync(new(spawn, new("exec_" + Guid.NewGuid().ToString("N")),
            spawnDecision.CanonicalIntentToken!, spawnDecision.GatewayGeneration), default);
        var spawned = await gateway.ExecuteAsync(spawnPrepared, _ => ValueTask.CompletedTask, default);
        Assert.Equal(ToolExecutionOutcome.Succeeded, spawned.Outcome);
        using var output = JsonDocument.Parse(spawned.ModelContent);
        var agentId = output.RootElement.GetProperty("agent_id").GetString()!;
        var record = Assert.Single(await agents.ListAsync(root.RunId, default));
        Assert.True(await agents.IsSharedWorkspaceAsync(agentId, default));
        Assert.True(await agents.TryAdmitAsync(agentId, DateTimeOffset.UtcNow, default));
        var attempt = (await agents.GetLatestAttemptAsync(root.RunId, agentId, default))!;
        var scope = (await scopes.GetAsync(attempt.Run.RunId, default))!;
        Assert.True(scope.SharedWorkspace);
        Assert.Equal(repo, scope.WorkspaceRoot, ignoreCase: true);
        Assert.Equal(repo, scope.ParentRoot, ignoreCase: true);
        Assert.Null(scope.WorktreeManifestJson);
        Assert.Empty(await allocations.ListAsync(root.RunId, default));

        var childPolicy = PolicySnapshotMapper.FromWire(BrokerPolicyContracts.ReadSnapshot(JsonNode.Parse(scope.PolicySnapshotJson)!.AsObject()));
        var childGateway = await execution.Factory.CreateAsync(scope.WorkspaceRoot, childPolicy, attempt.Run.RunId, attempt.Run.SessionId.Value, default);
        Assert.True(await new SubagentRuntimeBinder(storage.EventStore, agents, scopes, execution.Factory)
            .BindAsync(attempt.Run.RunId, scope.WorkspaceRoot, childPolicy, default));
        var write = Proposal(attempt.Run.RunId, "write_file", new { path = "shared.txt", content = "from shared child", overwrite = true }, 'c');
        var allowed = await childGateway.EvaluateAsync(write, default);
        Assert.Equal(PolicyDecision.Allow, allowed.Decision);
        var prepared = await childGateway.PrepareAsync(new(write, new("exec_" + Guid.NewGuid().ToString("N")),
            allowed.CanonicalIntentToken!, allowed.GatewayGeneration), default);
        var written = await childGateway.ExecuteAsync(prepared, _ => ValueTask.CompletedTask, default);
        Assert.Equal(ToolExecutionOutcome.Succeeded, written.Outcome);
        Assert.Equal("from shared child", await File.ReadAllTextAsync(Path.Combine(repo, "shared.txt")));

        var active = (await storage.EventStore.GetRunAsync(attempt.Run.RunId, default))!;
        var now = DateTimeOffset.UtcNow;
        var completed = new AgentRun(active.RunId, active.SessionId, active.WorkspaceId, new(HarnessRunState.Completed),
            active.Version + 1, active.LastSequence + 1, active.BudgetWindow, active.ModelStepsInWindow, active.ToolCallsInWindow,
            active.Preset, active.PolicySnapshotVersion, active.PolicySnapshotSha256, active.CreatedAt, now, terminalAt: now);
        var payload = new PayloadId("payload_" + Guid.NewGuid().ToString("N"));
        var text = Encoding.UTF8.GetBytes("Finished shared work");
        await storage.EventStore.CommitAsync(new(active.RunId, active.Version, completed,
            [new(new("evt_" + Guid.NewGuid().ToString("N")), HarnessEventKind.ModelStepCompleted,
                modelStepId: new("step_" + Guid.NewGuid().ToString("N")), payloadId: payload)],
            [new(payload, HarnessPayloadKind.AssistantText, HarnessPayloadAudience.AuthenticatedClient | HarnessPayloadAudience.ModelContext,
                HarnessPayloadEncoding.Utf8Text, text.Length, text)], []), default);
        await execution.Factory.CloseSessionAsync(active.SessionId.Value, default);
        Assert.True(await publisher.PublishAsync(new(record.AgentId, record.RootRunId, active.RunId, SubagentRole.Coding, HarnessRunState.Completed), default));
        var result = Assert.Single(await results.ListAsync(root.RunId, agentId, default));
        Assert.Equal(1, result.Version);
        Assert.Equal(HarnessRunState.Completed, result.State);
        Assert.Null(result.Code);
        Assert.Null(await changes.GetAsync(root.RunId, agentId, active.RunId, default));

        // A shared child already wrote the real checkout: there is no change set to apply,
        // and the refusal names the reason instead of a generic missing-changes code.
        var applyProposal = Proposal(root.RunId, "agent_apply", new { agent_id = agentId, result_version = 1 }, 'e');
        var applied = await gateway.EvaluateAsync(applyProposal, default);
        Assert.Equal(PolicyDecision.Deny, applied.Decision);
        Assert.Equal("subagent_apply_shared_workspace", applied.SafeCode);

        // A completed shared child can still take a follow-up: the continuation gate accepts its
        // published result without a change set (the private coding path still requires one).
        var followUp = Proposal(root.RunId, "agent_send", new { agent_id = agentId, message = "Continue shared work" }, 'f');
        var followUpDecision = await gateway.EvaluateAsync(followUp, default);
        Assert.Equal(PolicyDecision.Allow, followUpDecision.Decision);
        var followUpPrepared = await gateway.PrepareAsync(new(followUp, new("exec_" + Guid.NewGuid().ToString("N")),
            followUpDecision.CanonicalIntentToken!, followUpDecision.GatewayGeneration), default);
        var queued = await gateway.ExecuteAsync(followUpPrepared, _ => ValueTask.CompletedTask, default);
        Assert.Equal(ToolExecutionOutcome.Succeeded, queued.Outcome);
        using var continuation = new SubagentContinuationFactory(storage.EventStore, agents, pins, storage.PayloadStore,
            scopes, new SystemTimeProvider(), storage.Options);
        var next = await continuation.ContinueAsync(root.RunId, agentId, default);
        Assert.NotNull(next);
        Assert.Equal(2, next!.AttemptNumber);
        Assert.Equal(HarnessRunState.Created, next.Run.State);
    }

    [Fact]
    public async Task Plan_root_accepts_shared_workspace_as_readonly_and_refuses_private_workspace()
    {
        await using var storage = await BackendHarnessTestFixture.CreateAsync();
        using var files = new FixtureFileAttributes(storage.RootPath);
        var repo = Path.Combine(storage.RootPath, "repo");
        Directory.CreateDirectory(repo);
        await File.WriteAllTextAsync(Path.Combine(repo, "a.txt"), "parent");
        await InitializeRepoAsync(repo);
        SubagentControlDispatcher? dispatch = null;
        using var execution = new InProcessExecutionFixture(repo, subagentControls: true,
            subagents: new Lazy<SubagentControlDispatcher>(() => dispatch!));
        var seeded = await storage.SeedRunWithEncryptedWorkspaceAsync(new(HarnessRunState.Running),
            "run_" + new string('a', 32), new string('a', 32), repo, preset: AgentPermissionPreset.Plan);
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
        dispatch = new(storage.EventStore, agents, children, cancel, apply);

        static ToolProposal Proposal(RunId rootId, string tool, object arguments, char call) => new(rootId,
            new("step_" + new string('d', 32)), new("call_" + new string(call, 32)), "provider_" + call,
            1, tool, "1.0.0", JsonSerializer.SerializeToElement(arguments));

        async Task<ToolExecutionReceipt> Execute(ToolProposal proposal)
        {
            var decision = await gateway.EvaluateAsync(proposal, default);
            Assert.Equal(PolicyDecision.Allow, decision.Decision);
            var prepared = await gateway.PrepareAsync(new(proposal, new("exec_" + Guid.NewGuid().ToString("N")),
                decision.CanonicalIntentToken!, decision.GatewayGeneration), default);
            return await gateway.ExecuteAsync(prepared, _ => ValueTask.CompletedTask, default);
        }

        // Under Plan a review child cannot ask for a private workspace; shared is a read-only no-op.
        var denied = await Execute(Proposal(root.RunId, "agent_spawn", new { task = "Review privately", workspace = "private" }, 'b'));
        Assert.Equal(ToolExecutionOutcome.Failed, denied.Outcome);
        Assert.Equal("subagent_workspace_denied", denied.Code);
        Assert.Empty(await agents.ListAsync(root.RunId, default));

        var spawned = await Execute(Proposal(root.RunId, "agent_spawn", new { task = "Review in shared view", workspace = "shared" }, 'c'));
        Assert.True(spawned.Outcome == ToolExecutionOutcome.Succeeded,
            $"{spawned.Code} {System.Text.Encoding.UTF8.GetString(spawned.ModelContent.Span)}");
        var record = Assert.Single(await agents.ListAsync(root.RunId, default));
        Assert.Equal(SubagentRole.Review, record.Role);
        Assert.False(record.SharedWorkspace);
        Assert.True(await agents.TryAdmitAsync(record.AgentId, DateTimeOffset.UtcNow, default));
        var attempt = (await agents.GetLatestAttemptAsync(root.RunId, record.AgentId, default))!;
        var scope = (await scopes.GetAsync(attempt.Run.RunId, default))!;
        Assert.False(scope.SharedWorkspace);
        Assert.Equal(repo, scope.WorkspaceRoot, ignoreCase: true);
        Assert.Null(scope.WorktreeManifestJson);
        Assert.Empty(await allocations.ListAsync(root.RunId, default));
    }
}