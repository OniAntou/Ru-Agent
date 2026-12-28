extern alias Broker;

using System.Text.Json;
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
    public async Task Soft_interrupt_ends_the_attempt_without_canceling_the_child_and_a_followup_continues()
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
        dispatch = new(storage.EventStore, agents, children, cancel, apply);

        static ToolProposal Proposal(RunId rootId, string tool, object arguments, char call) => new(rootId,
            new("step_" + new string('d', 32)), new("call_" + new string(call, 32)), "provider_" + call,
            1, tool, "1.0.0", JsonSerializer.SerializeToElement(arguments));

        async Task<ToolExecutionReceipt> Execute(ToolProposal proposal)
        {
            var decision = await gateway.EvaluateAsync(proposal, default);
            Assert.True(decision.Decision == PolicyDecision.Allow, $"{proposal.ToolId}: {decision.Decision} {decision.SafeCode}");
            var prepared = await gateway.PrepareAsync(new(proposal, new("exec_" + Guid.NewGuid().ToString("N")),
                decision.CanonicalIntentToken!, decision.GatewayGeneration), default);
            return await gateway.ExecuteAsync(prepared, _ => ValueTask.CompletedTask, default);
        }

        var spawned = await Execute(Proposal(root.RunId, "agent_spawn", new { task = "Interrupt me", name = "worker" }, 'b'));
        Assert.Equal(ToolExecutionOutcome.Succeeded, spawned.Outcome);
        using var output = JsonDocument.Parse(spawned.ModelContent);
        var agentId = output.RootElement.GetProperty("agent_id").GetString()!;
        Assert.True(await agents.TryAdmitAsync(agentId, DateTimeOffset.UtcNow, default));
        var attempt = (await agents.GetLatestAttemptAsync(root.RunId, agentId, default))!;

        // A short name resolves to the canonical child before the attempt lookup.
        Assert.True(await cancel.InterruptAsync(root.RunId, "worker", default));
        var interrupted = (await storage.EventStore.GetRunAsync(attempt.Run.RunId, default))!;
        Assert.Equal(HarnessRunState.Interrupted, interrupted.State);
        Assert.Equal("subagent_interrupted", interrupted.TerminalErrorCode);
        var visible = await agents.FindVisibleAsync(root.RunId, agentId, default);
        Assert.NotNull(visible);
        Assert.False(visible!.Canceled);
        Assert.Equal("worker", visible.Name);
        Assert.False(await agents.IsFamilyCanceledAsync(root.RunId, default));
        // An already terminal attempt is an accepted no-op, not an error or a tombstone.
        Assert.False(await cancel.InterruptAsync(root.RunId, agentId, default));

        // The normal terminal publisher (wait coordinator tick) turns the interrupted attempt into
        // a terminal, non-applyable result row; it is not a completed coding result with a change
        // set to integrate, and no coding collection is required or attempted.
        using var waits = new SubagentWaitCoordinator(storage.EventStore, results, new SystemTimeProvider());
        await waits.TickAsync(default);
        var interruptedResult = Assert.Single(await results.ListAsync(root.RunId, agentId, default));
        Assert.Equal(1, interruptedResult.Version);
        Assert.Equal(HarnessRunState.Interrupted, interruptedResult.State);
        Assert.Equal("subagent_interrupted", interruptedResult.Code);
        Assert.Null(await changes.GetAsync(root.RunId, agentId, attempt.Run.RunId, default));
        var applyProposal = Proposal(root.RunId, "agent_apply", new { agent_id = agentId, result_version = 1 }, 'e');
        var applyDecision = await gateway.EvaluateAsync(applyProposal, default);
        Assert.Equal(PolicyDecision.Deny, applyDecision.Decision);
        Assert.Equal("subagent_apply_result_unavailable", applyDecision.SafeCode);

        // A follow-up is accepted after a soft interrupt and schedules the next attempt.
        var sent = await Execute(Proposal(root.RunId, "agent_send", new { agent_id = agentId, message = "Continue after interrupt" }, 'c'));
        Assert.Equal(ToolExecutionOutcome.Succeeded, sent.Outcome);
        var candidate = Assert.Single(await agents.ListContinuationCandidatesAsync(null, default));
        Assert.Equal(agentId, candidate.AgentId);
        using var continuation = new SubagentContinuationFactory(storage.EventStore, agents, pins, storage.PayloadStore,
            scopes, new SystemTimeProvider(), storage.Options);
        var next = await continuation.ContinueAsync(root.RunId, agentId, default);
        Assert.NotNull(next);
        Assert.Equal(2, next!.AttemptNumber);
        Assert.Equal(HarnessRunState.Created, next.Run.State);
        Assert.True(await agents.TryAdmitAsync(agentId, DateTimeOffset.UtcNow, default));
        Assert.Equal(2, (await agents.GetLatestAttemptAsync(root.RunId, agentId, default))!.AttemptNumber);
    }
}
