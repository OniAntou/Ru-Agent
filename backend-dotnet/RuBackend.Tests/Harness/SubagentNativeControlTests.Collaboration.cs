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
    public async Task Named_children_list_send_both_directions_and_deliver_lead_mail_through_the_gateway()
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
        var summaries = new SubagentPublicService(
            new SqliteSubagentSnapshotReader(storage.Options, storage.PayloadStore),
            new SubagentFamilyUsageReader(storage.Options, storage.PayloadStore),
            new SqliteSubagentUserApplyStore(storage.Options),
            changes,
            SubagentConcurrencyOptions.FromEnvironment(_ => null),
            null!, null!, storage.EventStore, storage.PayloadStore, roots);
        dispatch = new(storage.EventStore, agents, children, cancel, apply, summaries: summaries);

        static ToolProposal Proposal(RunId runId, string tool, object arguments, char call) => new(runId,
            new("step_" + new string('d', 32)), new("call_" + new string(call, 32)), "provider_" + call,
            1, tool, "1.0.0", JsonSerializer.SerializeToElement(arguments));

        async Task<ToolExecutionReceipt> Execute(IToolGateway gateway, ToolProposal proposal, ToolAccessKind kind)
        {
            var decision = await gateway.EvaluateAsync(proposal, default);
            Assert.True(decision.Decision == PolicyDecision.Allow, proposal.ToolId + ": " + decision.SafeCode);
            Assert.Equal(kind, decision.AccessKind);
            var prepared = await gateway.PrepareAsync(new(proposal, new("exec_" + Guid.NewGuid().ToString("N")),
                decision.CanonicalIntentToken!, decision.GatewayGeneration), default);
            return await gateway.ExecuteAsync(prepared, _ => ValueTask.CompletedTask, default);
        }

        async Task<ToolProposalDecision> Deny(IToolGateway gateway, ToolProposal proposal)
        {
            var decision = await gateway.EvaluateAsync(proposal, default);
            Assert.Equal(PolicyDecision.Deny, decision.Decision);
            return decision;
        }

        Task<JsonElement> Note(RunId runId, string safeCode) => ReadNoteAsync(storage.EventStore, storage.PayloadStore, runId, safeCode);

        // Named spawns, auto name, duplicate and reserved refusals.
        var spawned = await Execute(rootGateway, Proposal(root.RunId, "agent_spawn",
            new { task = "Investigate parser", workspace = "shared", name = "researcher" }, 'b'), ToolAccessKind.Mutation);
        Assert.Equal(ToolExecutionOutcome.Succeeded, spawned.Outcome);
        var researcherId = JsonDocument.Parse(spawned.ModelContent).RootElement.GetProperty("agent_id").GetString()!;
        Assert.Equal("researcher", JsonDocument.Parse(spawned.ModelContent).RootElement.GetProperty("name").GetString());
        // Replaying the same named spawn call is idempotent: it returns the stored child and
        // name instead of failing the name-uniqueness preflight with a false conflict.
        var replayed = await Execute(rootGateway, Proposal(root.RunId, "agent_spawn",
            new { task = "Investigate parser", workspace = "shared", name = "researcher" }, 'b'), ToolAccessKind.Mutation);
        Assert.Equal(ToolExecutionOutcome.Succeeded, replayed.Outcome);
        Assert.Equal(researcherId, JsonDocument.Parse(replayed.ModelContent).RootElement.GetProperty("agent_id").GetString());
        Assert.Equal("researcher", JsonDocument.Parse(replayed.ModelContent).RootElement.GetProperty("name").GetString());
        var reviewerSpawn = await Execute(rootGateway, Proposal(root.RunId, "agent_spawn",
            new { task = "Review parser", workspace = "shared", name = "reviewer" }, 'c'), ToolAccessKind.Mutation);
        var reviewerId = JsonDocument.Parse(reviewerSpawn.ModelContent).RootElement.GetProperty("agent_id").GetString()!;
        var autoSpawn = await Execute(rootGateway, Proposal(root.RunId, "agent_spawn",
            new { task = "Check docs", workspace = "shared" }, 'd'), ToolAccessKind.Mutation);
        Assert.Equal("agent-1", JsonDocument.Parse(autoSpawn.ModelContent).RootElement.GetProperty("name").GetString());
        var records = await agents.ListAsync(root.RunId, default);
        Assert.Equal(new[] { "agent-1", "researcher", "reviewer" }, records.Select(item => item.Name).OrderBy(name => name, StringComparer.Ordinal).ToArray());
        Assert.Equal("subagent_name_conflict", (await Deny(rootGateway, Proposal(root.RunId, "agent_spawn",
            new { task = "Dup", workspace = "shared", name = "researcher" }, 'e'))).SafeCode);
        Assert.Equal("subagent_name_reserved", (await Deny(rootGateway, Proposal(root.RunId, "agent_spawn",
            new { task = "Lead", workspace = "shared", name = "lead" }, 'e'))).SafeCode);

        // agent_list is read-only, paged, and resolves full state with names, workspace and ownership.
        var listed = await Execute(rootGateway, Proposal(root.RunId, "agent_list", new { limit = 10 }, 'f'), ToolAccessKind.ReadOnly);
        Assert.Equal("subagent_listed", listed.Code);
        using (var list = JsonDocument.Parse(listed.ModelContent))
        {
            Assert.Equal(3, list.RootElement.GetProperty("total").GetInt32());
            Assert.Equal(JsonValueKind.Null, list.RootElement.GetProperty("next_cursor").ValueKind);
            var entries = list.RootElement.GetProperty("agents").EnumerateArray().ToArray();
            Assert.Equal(3, entries.Length);
            Assert.All(entries, entry =>
            {
                Assert.Equal("shared", entry.GetProperty("workspace").GetString());
                Assert.True(entry.GetProperty("owned").GetBoolean());
                Assert.False(string.IsNullOrEmpty(entry.GetProperty("name").GetString()));
            });
            Assert.Contains(entries, entry => entry.GetProperty("name").GetString() == "researcher");
        }
        var paged = await Execute(rootGateway, Proposal(root.RunId, "agent_list", new { limit = 1 }, '9'), ToolAccessKind.ReadOnly);
        using (var page = JsonDocument.Parse(paged.ModelContent))
        {
            Assert.Equal(1, page.RootElement.GetProperty("agents").GetArrayLength());
            Assert.Equal(1, page.RootElement.GetProperty("next_cursor").GetInt32());
        }

        // Admit and bind two shared-workspace children so they can act through their own gateway.
        Assert.True(await agents.TryAdmitAsync(researcherId, DateTimeOffset.UtcNow, default));
        Assert.True(await agents.TryAdmitAsync(reviewerId, DateTimeOffset.UtcNow, default));
        var attemptA = (await agents.GetLatestAttemptAsync(root.RunId, researcherId, default))!;
        var attemptB = (await agents.GetLatestAttemptAsync(root.RunId, reviewerId, default))!;
        var scopeA = (await scopes.GetAsync(attemptA.Run.RunId, default))!;
        var scopeB = (await scopes.GetAsync(attemptB.Run.RunId, default))!;
        var binder = new SubagentRuntimeBinder(storage.EventStore, agents, scopes, execution.Factory);
        var childPolicyA = PolicySnapshotMapper.FromWire(BrokerPolicyContracts.ReadSnapshot(JsonNode.Parse(scopeA.PolicySnapshotJson)!.AsObject()));
        var childPolicyB = PolicySnapshotMapper.FromWire(BrokerPolicyContracts.ReadSnapshot(JsonNode.Parse(scopeB.PolicySnapshotJson)!.AsObject()));
        var childGatewayA = await execution.Factory.CreateAsync(scopeA.WorkspaceRoot, childPolicyA, attemptA.Run.RunId, attemptA.Run.SessionId.Value, default);
        _ = await execution.Factory.CreateAsync(scopeB.WorkspaceRoot, childPolicyB, attemptB.Run.RunId, attemptB.Run.SessionId.Value, default);
        Assert.True(await binder.BindAsync(attemptA.Run.RunId, scopeA.WorkspaceRoot, childPolicyA, default));
        Assert.True(await binder.BindAsync(attemptB.Run.RunId, scopeB.WorkspaceRoot, childPolicyB, default));

        // Lead -> child by name: queued to the child's inbox and delivered at its step boundary.
        var leadToChild = await Execute(rootGateway, Proposal(root.RunId, "agent_send",
            new { agent_id = "researcher", message = "Please share the parser finding" }, '8'), ToolAccessKind.Mutation);
        Assert.Contains(researcherId, JsonDocument.Parse(leadToChild.ModelContent).RootElement.GetProperty("agent_id").GetString());
        Assert.Equal(1, await agents.DeliverMessagesAsync(attemptA.Run.RunId, DateTimeOffset.UtcNow, default));
        using (var inbox = JsonDocument.Parse((await Note(attemptA.Run.RunId, "subagent_messages_received")).GetRawText()))
        {
            Assert.Equal("untrusted_subagent_messages", inbox.RootElement.GetProperty("type").GetString());
            var from = inbox.RootElement.GetProperty("messages")[0].GetProperty("from");
            Assert.Equal("lead", from.GetProperty("kind").GetString());
        }

        // Child -> lead: inferred from the live child run; arrives as typed lead mail at the root boundary.
        var toLead = await Execute(childGatewayA, Proposal(attemptA.Run.RunId, "agent_send",
            new { agent_id = "lead", message = "Blocked on schema version" }, 'a'), ToolAccessKind.Mutation);
        Assert.Equal("lead", JsonDocument.Parse(toLead.ModelContent).RootElement.GetProperty("target").GetString());
        Assert.Equal(1, await agents.DeliverMessagesAsync(root.RunId, DateTimeOffset.UtcNow, default));
        using (var leadMail = JsonDocument.Parse((await Note(root.RunId, "subagent_lead_messages_received")).GetRawText()))
        {
            Assert.Equal("subagent_lead_messages", leadMail.RootElement.GetProperty("type").GetString());
            var message = leadMail.RootElement.GetProperty("messages")[0];
            Assert.Equal("researcher", message.GetProperty("from").GetProperty("name").GetString());
            Assert.Equal("coding", message.GetProperty("from").GetProperty("role").GetString());
            Assert.Equal("Blocked on schema version", message.GetProperty("content").GetString());
        }
        Assert.Equal(0, await agents.DeliverMessagesAsync(root.RunId, DateTimeOffset.UtcNow, default));

        // Child -> sibling in the same chat is attributed to the sender child.
        var toSibling = await Execute(childGatewayA, Proposal(attemptA.Run.RunId, "agent_send",
            new { agent_id = "reviewer", message = "Check the empty input edge" }, 'b'), ToolAccessKind.Mutation);
        Assert.Equal(reviewerId, JsonDocument.Parse(toSibling.ModelContent).RootElement.GetProperty("agent_id").GetString());
        Assert.Equal(1, await agents.DeliverMessagesAsync(attemptB.Run.RunId, DateTimeOffset.UtcNow, default));
        using (var siblingMail = JsonDocument.Parse((await Note(attemptB.Run.RunId, "subagent_messages_received")).GetRawText()))
        {
            var from = siblingMail.RootElement.GetProperty("messages")[0].GetProperty("from");
            Assert.Equal("subagent", from.GetProperty("kind").GetString());
            Assert.Equal("researcher", from.GetProperty("name").GetString());
            Assert.Equal(researcherId, from.GetProperty("agent_id").GetString());
        }

        // Children cannot message themselves or use root-only controls; they can list their family.
        Assert.Equal("subagent_self_send_denied", (await Deny(childGatewayA, Proposal(attemptA.Run.RunId, "agent_send",
            new { agent_id = "researcher", message = "self" }, 'c'))).SafeCode);
        Assert.Equal("subagent_depth_denied", (await Deny(childGatewayA, Proposal(attemptA.Run.RunId, "agent_spawn",
            new { task = "Nested delegation" }, 'd'))).SafeCode);
        Assert.Equal("subagent_depth_denied", (await Deny(childGatewayA, Proposal(attemptA.Run.RunId, "agent_wait",
            new { agent_ids = new[] { "reviewer" }, timeout_ms = 0 }, 'e'))).SafeCode);
        Assert.Equal("subagent_depth_denied", (await Deny(childGatewayA, Proposal(attemptA.Run.RunId, "agent_cancel",
            new { agent_id = "reviewer" }, 'f'))).SafeCode);
        var childList = await Execute(childGatewayA, Proposal(attemptA.Run.RunId, "agent_list", new { limit = 10 }, '9'), ToolAccessKind.ReadOnly);
        using (var list = JsonDocument.Parse(childList.ModelContent))
        {
            Assert.Equal(3, list.RootElement.GetProperty("total").GetInt32());
            Assert.Contains(list.RootElement.GetProperty("agents").EnumerateArray(),
                entry => entry.GetProperty("name").GetString() == "researcher" && entry.GetProperty("owned").GetBoolean());
        }

        // The root cancels a child by its short name; the action and receipt use the canonical id.
        var canceled = await Execute(rootGateway, Proposal(root.RunId, "agent_cancel", new { agent_id = "reviewer" }, '3'), ToolAccessKind.Mutation);
        Assert.Equal(ToolExecutionOutcome.Succeeded, canceled.Outcome);
        using var cancelJson = JsonDocument.Parse(canceled.ModelContent);
        Assert.Equal(reviewerId, cancelJson.RootElement.GetProperty("agent_id").GetString());
        Assert.True((await agents.FindVisibleAsync(root.RunId, reviewerId, default))!.Canceled);
    }

    private static async Task<JsonElement> ReadNoteAsync(SqliteHarnessEventStore events, HarnessPayloadStore payloads, RunId runId, string safeCode)
    {
        HarnessEvent? note = null;
        await foreach (var item in events.ReadEventsAsync(runId, 0, default))
            if (item.Event.Kind == "run.note_added" && item.Event.SafeCode == safeCode) note = item.Event;
        Assert.NotNull(note);
        var content = await payloads.ReadForModelAsync(runId, note!.PayloadId!.Value, default);
        using var document = JsonDocument.Parse(content.Plaintext);
        return document.RootElement.Clone();
    }
}
