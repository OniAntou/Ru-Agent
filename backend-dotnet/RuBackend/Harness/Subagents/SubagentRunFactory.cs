using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Core.Subagents;
using RuAgent.Harness.Persistence;
using RuAgent.Harness.Persistence.Subagents;
using RuAgent.Protocol.Harness;
using RuAgent.Protocol.Subagents;
using RuBackend.Harness.Broker;
using EventId = RuAgent.Harness.Core.EventId;

namespace RuBackend.Harness.Subagents;

/// <summary>Prepares durable child attempts; scheduling and execution stay with the shared runtime.</summary>
public sealed class SubagentRunFactory(IHarnessEventStore events, SqliteSubagentStore agents,
    SqliteAgentRunProviderSelectionStore selections, HarnessPayloadStore payloads, SqliteSubagentScopeStore scopes,
    IAgentRuntimeRootRegistry roots, ISubagentModelSelectionProvider models, ISubagentWorkspaceFactory workspaces,
    ITimeProvider time, IToolGatewayFactory? gateways = null) : IDisposable
{
    // Bound workspace preparation memory and serialize duplicate invocations in this Host.
    private readonly SemaphoreSlim _prepare = new(1, 1);

    public async Task<SubagentRecord> CreateAsync(RunId rootId, string invocationId, SubagentSpawnRequest request, CancellationToken ct)
    {
        if (!SubagentContractValidator.IsValidId(invocationId)) throw new HarnessStoreException("subagent_arguments_invalid");
        var requestHash = Hash(JsonSerializer.SerializeToUtf8Bytes(request));
        var agentId = SubagentIdentity.AgentIdFor(rootId.Value, invocationId);
        var identity = agentId["agent_".Length..];
        await _prepare.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var parent = await events.GetRunAsync(rootId, ct).ConfigureAwait(false)
                ?? throw new HarnessStoreException("subagent_root_not_found");
            if (parent.State != HarnessRunState.Running || await agents.IsInternalSessionAsync(parent.SessionId, ct).ConfigureAwait(false))
                throw new HarnessStoreException("subagent_root_inactive");
            // One general child: the parent's preset, never the model, decides whether it may
            // write. A legacy role argument is accepted and ignored.
            var role = RoleFor(parent.Preset);
            var sharedWorkspace = role == SubagentRole.Coding && string.Equals(request.Workspace, "shared", StringComparison.Ordinal);
            if (request.Workspace is not (null or "private" or "shared") || role == SubagentRole.Review && request.Workspace == "private")
                throw new SubagentControlRejectedException("subagent_workspace_denied");
            if (!roots.TryGetRoot(rootId, out var parentRoot) || parentRoot is null
                || !roots.TryGetPolicySnapshot(rootId, out var parentPolicy) || parentPolicy is null
                || parentPolicy.Version != parent.PolicySnapshotVersion || parentPolicy.Sha256 != parent.PolicySnapshotSha256)
                throw new HarnessStoreException("subagent_parent_scope_missing");
            var replay = await agents.FindSpawnAsync(rootId, invocationId, agentId, role, requestHash, ct).ConfigureAwait(false);
            if (replay is not null)
            {
                var attempt = await agents.GetLatestAttemptAsync(rootId, agentId, ct).ConfigureAwait(false);
                if (attempt is null || await scopes.GetAsync(attempt.Run.RunId, ct).ConfigureAwait(false) is null
                    || (await selections.GetAsync(attempt.Run.RunId, ct).ConfigureAwait(false))?.Selection is null)
                    throw new HarnessStoreException("subagent_preparation_incomplete");
                return replay;
            }
            // A name refusal is a known rejection before any workspace or child exists. The
            // store re-checks uniqueness inside its immediate transaction so two concurrent
            // spawns cannot both claim one name.
            if (request.Name is not null)
            {
                if (!SubagentNames.IsValid(request.Name)) throw new SubagentControlRejectedException("subagent_name_invalid");
                if (SubagentNames.IsReserved(request.Name)) throw new SubagentControlRejectedException("subagent_name_reserved");
                if (!await agents.IsNameAvailableAsync(parent.SessionId, request.Name, ct).ConfigureAwait(false))
                    throw new SubagentControlRejectedException("subagent_name_conflict");
            }

            await RetainParentAsync(rootId, ct).ConfigureAwait(false);
            var profile = ResolveProfile(parentRoot, request.Profile);
            byte[] brief;
            try
            {
                brief = Encoding.UTF8.GetBytes(SubagentContextBuilder.Build(
                    role, request.Task, request.Context, profile?.Instructions, sharedWorkspace));
            }
            catch (SubagentConfigurationException e)
            {
                // The brief is built before any workspace or durable child exists, so an
                // invalid brief is a known refusal, like a selection refusal below.
                throw new SubagentControlRejectedException(e.Code);
            }
            AgentRunProviderSelection selection;
            try { selection = await models.ResolveAsync(rootId, role, ct, request.Model, request.ProviderId).ConfigureAwait(false); }
            catch (SubagentConfigurationException e)
            {
                // Selection is resolved before workspace preparation or durable child creation.
                // Report a known refusal, never an uncertain write requiring reconciliation.
                throw new SubagentControlRejectedException(e.Code);
            }
            var workspace = await workspaces.CreateAsync(parent, parentRoot, parentPolicy, agentId, role, ct, sharedWorkspace).ConfigureAwait(false);
            var now = time.UtcNow;
            var child = new AgentRun(new RunId("run_" + identity), new SessionId(identity), workspace.Policy.Workspace.WorkspaceId,
                new(HarnessRunState.Created), 0, 1, 1, 0, 0, parent.Preset, workspace.Policy.Version, workspace.Policy.Sha256, now, now);
            var promptId = new PayloadId("payload_" + identity);
            var create = new NewAgentRun(child,
                [new(new EventId("evt_" + identity), HarnessEventKind.RunStateChanged, payloadId: promptId)],
                [new(promptId, HarnessPayloadKind.UserPrompt, HarnessPayloadAudience.AuthenticatedClient | HarnessPayloadAudience.ModelContext,
                    HarnessPayloadEncoding.Utf8Text, brief.Length, brief)], [], new(Hash(Encoding.UTF8.GetBytes(invocationId)), requestHash, 1));
            var record = await agents.CreateAsync(new(agentId, rootId, invocationId, role, create, Detached: true,
                SharedWorkspace: sharedWorkspace, Name: request.Name), ct).ConfigureAwait(false);
            await selections.PinAsync(child.RunId, selection, ct).ConfigureAwait(false);
            await payloads.CaptureBaseContextAsync(child.RunId, [], now, ct).ConfigureAwait(false);
            var scope = new SubagentRuntimeScope(parentRoot, workspace.Root, new(parentPolicy.Version, parentPolicy.Sha256),
                BrokerPolicyContracts.WriteSnapshot(PolicySnapshotMapper.ToWire(workspace.Policy)).ToJsonString(), workspace.ManifestJson,
                BrokerPolicyContracts.WriteSnapshot(PolicySnapshotMapper.ToWire(parentPolicy)).ToJsonString(), SharedWorkspace: sharedWorkspace);
            await scopes.SaveAsync(rootId, child.RunId, scope, ct).ConfigureAwait(false);
            return record;
        }
        finally { _prepare.Release(); }
    }

    /// <summary>
    /// Every child is detached (ADR 0045, amended 2026-12-17): the Broker retains the live
    /// parent's snapshot so the child can keep running after its root answers. This happens
    /// before any workspace or durable child exists, so a refusal is a known one, never an
    /// uncertain write; a spawn never falls back to an attached child.
    /// </summary>
    private async Task RetainParentAsync(RunId rootId, CancellationToken ct)
    {
        if (gateways is null) throw new SubagentControlRejectedException("subagent_detached_unavailable");
        try { await gateways.RetainDetachedParentAsync(rootId, ct).ConfigureAwait(false); }
        catch (Exception error) when (error is RuAgent.Protocol.AgentProtocolException or InvalidOperationException)
        {
            throw new SubagentControlRejectedException(error is RuAgent.Protocol.AgentProtocolException { Code: "subagent_delegation_capacity" }
                ? "subagent_delegation_capacity" : "subagent_detached_unavailable");
        }
    }

    private static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    /// <summary>Under the Plan preset a child only reads the parent workspace; otherwise it may write in its own copy.</summary>
    internal static SubagentRole RoleFor(AgentPermissionPreset preset) =>
        preset == AgentPermissionPreset.Plan ? SubagentRole.Review : SubagentRole.Coding;

    private static SubagentProfile? ResolveProfile(string parentRoot, string? profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId)) return null;
        return SubagentProfileCatalog.Find(parentRoot, profileId)
            ?? throw new SubagentControlRejectedException("subagent_profile_not_found");
    }

    public void Dispose() => _prepare.Dispose();
}
