using System.Text.Json;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Policy;
using RuAgent.Harness.Core.Prompting;
using RuAgent.Harness.Core.Tests.Fakes;
using RuAgent.Harness.Persistence;
using RuAgent.Harness.Persistence.Privacy;
using RuAgent.Harness.Persistence.Subagents;
using RuAgent.Harness.Persistence.Workspace;
using RuAgent.Protocol.Harness;
using RuBackend.Business.Settings;
using RuBackend.Harness;
using RuBackend.Harness.Broker;
using RuBackend.Harness.Policy;
using RuBackend.Harness.Subagents;
using RuBackend.Harness.Workspace;
using Xunit;

namespace RuBackend.Tests.Harness;

public sealed partial class SubagentNativeControlTests
{
    /// <summary>
    /// A four-spawn model step prepares every call before the first executes. The
    /// scheduler runs on its own loop and may admit the first child between two
    /// executions; when a session approval was remembered after the live root
    /// coordinator opened its lease, restoring the parent lease must not rebind
    /// that live gateway and drop the remaining prepared decisions.
    /// </summary>
    [Fact]
    public async Task Prepared_spawn_batch_survives_scheduler_tick_after_session_approval()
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
        try
        {
            var resolver = new WindowsWorkspaceIdentityResolver();
            var policy = PolicySnapshotCanonicalizer.Create(1, root.Preset, await resolver.ResolveAsync(repo, default), [], BackendHarnessTestFixture.Timestamp);
            var roots = new AgentRuntimeRootRegistry();
            roots.Register(root.RunId, repo, policy);
            var rootGateway = await execution.Factory.CreateAsync(repo, policy, root.RunId, root.SessionId.Value, default);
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

            var deps = SubagentCoordinatorFactoryTestDependencies.Create(storage, execution.Factory, agents);
            var coordinatorFactory = new AgentRuntimeCoordinatorFactory(new NeverRunsModel(),
                storage.EventStore, storage.Options, storage.PayloadStore,
                workspaceCoordinatorStore: new WorkspaceCoordinatorStore(storage.Options),
                settings: new BatchSettings(), time: new SystemTimeProvider(),
                contextLimit: new StaticModelContextLimitProvider(100000), brokerGateways: execution.Factory,
                subagentBinder: deps.Binder, familyBudget: deps.FamilyBudget, subagentInbox: deps.Inbox,
                transientRedactor: KnownSecretRedactor.Empty);
            // The live coordinator opened its gateway before the approval was remembered.
            var coordinator = await coordinatorFactory.CreateAsync(repo, policy, root.RunId, root.SessionId.Value, default);
            roots.RegisterCoordinator(root.RunId, coordinator);

            var calls = new[] { ('b', 1, "Alpha"), ('c', 2, "Beta"), ('d', 3, "Gamma"), ('e', 4, "Delta") };
            var prepared = new List<(int Order, PreparedToolExecution Prepared)>();
            foreach (var (ch, order, label) in calls)
            {
                var proposal = new ToolProposal(root.RunId, new("step_" + new string('d', 32)), new("call_" + new string(ch, 32)),
                    "provider_" + ch, order, "agent_spawn", "1.0.0", JsonSerializer.SerializeToElement(new { task = label }));
                var decision = await rootGateway.EvaluateAsync(proposal, default);
                Assert.True(decision.Decision == PolicyDecision.Allow, $"eval {label}: {decision.Decision} {decision.SafeCode}");
                var prep = await rootGateway.PrepareAsync(new(proposal, new("exec_" + new string(ch, 32)),
                    decision.CanonicalIntentToken!, decision.GatewayGeneration), default);
                prepared.Add((order, prep));
            }

            // First spawn commits a child; then the user's approval becomes a
            // session-remembered intent while the remaining three are still prepared.
            var first = await rootGateway.ExecuteAsync(prepared[0].Prepared, _ => ValueTask.CompletedTask, default);
            Assert.Equal(ToolExecutionOutcome.Succeeded, first.Outcome);
            var firstChild = Assert.Single(await agents.ListAsync(root.RunId, default));
            Assert.Null((await agents.GetLatestAttemptAsync(root.RunId, firstChild.AgentId, default))!.AdmittedAt);
            SessionApprovalLedger.Remember(root.SessionId.Value, new PolicyMatcher(ToolId: "list"), DateTimeOffset.UtcNow);
            using var scheduler = new SubagentScheduler(storage.EventStore, agents, scopes, roots, new SystemTimeProvider(), execution.Factory);
            await scheduler.TickAsync(new Cleanup(storage, execution, roots), default);
            var admitted = (await agents.GetLatestAttemptAsync(root.RunId, firstChild.AgentId, default))!;
            Assert.NotNull(admitted.AdmittedAt);
            Assert.True(roots.TryGetRoot(admitted.Run.RunId, out _));

            var failures = new List<string>();
            for (var index = 1; index < prepared.Count; index++)
            {
                var receipt = await rootGateway.ExecuteAsync(prepared[index].Prepared, _ => ValueTask.CompletedTask, default);
                if (receipt.Outcome != ToolExecutionOutcome.Succeeded)
                    failures.Add($"{prepared[index].Order}:{receipt.Outcome}:{receipt.Code}");
            }
            Assert.Empty(failures);
            Assert.Equal(4, (await agents.ListAsync(root.RunId, default)).Count);
        }
        finally
        {
            SessionApprovalLedger.ClearSession(root.SessionId.Value);
        }
    }

    private sealed class NeverRunsModel : IModelStepRunner
    {
        public Task<ModelStepResult> RunStepAsync(ModelStepRequest request, Func<AssistantDelta, ValueTask> publishDelta, CancellationToken cancellationToken) =>
            Task.FromException<ModelStepResult>(new InvalidOperationException("model_should_not_run"));
    }

    private sealed class BatchSettings : ISettingsStore
    {
        public Task<SettingsSnapshot> ReadAsync(CancellationToken ct) => Task.FromResult(new SettingsSnapshot(
            new System.Text.Json.Nodes.JsonObject(), "OpenAI", "fixture-model", "", "http://localhost:8000/v1", "fixture-model", ""));
        public Task SaveAsync(SettingsSnapshot candidate, CancellationToken ct) => Task.CompletedTask;
    }
}
