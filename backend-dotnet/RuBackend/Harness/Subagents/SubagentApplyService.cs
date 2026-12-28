using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Persistence;
using RuAgent.Harness.Persistence.Subagents;
using RuAgent.Protocol.Subagents;
using RuBackend.Harness.Broker;

namespace RuBackend.Harness.Subagents;

/// <summary>Loads exact persisted coding results; execution and approval remain with the single Broker authority.</summary>
public sealed partial class SubagentApplyService(IHarnessEventStore events, SqliteSubagentStore agents,
    SqliteSubagentResultStore results, SqliteSubagentChangeSetStore changes, SqliteSubagentApplyJournal journal,
    IToolGatewayFactory gateways) : IDisposable
{
    private readonly KeyedAsyncLock<RunId> _operations = new();

    public async Task<ToolProposalDecision> EvaluateAsync(ToolProposal proposal, CancellationToken ct)
    {
        using var operation = await _operations.AcquireAsync(proposal.RunId, ct).ConfigureAwait(false);
        var (frozen, normalized) = await LoadAsync(proposal, ct).ConfigureAwait(false);
        return await gateways.EvaluateSubagentApplyAsync(normalized, frozen, ct).ConfigureAwait(false);
    }

    public async Task<SubagentApplyOutcome> ApplyAsync(ToolProposal proposal, string canonicalIntentToken,
        long? gatewayGeneration, CancellationToken ct)
    {
        using var operation = await _operations.AcquireAsync(proposal.RunId, ct).ConfigureAwait(false);
        var (frozen, normalized) = await LoadAsync(proposal, ct).ConfigureAwait(false);
        return await gateways.ApplySubagentChangesAsync(normalized, frozen, canonicalIntentToken,
            gatewayGeneration, journal, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Loads the frozen coding result for the visible child, accepting an agent id or a name.
    /// The returned proposal is normalized to the canonical agent id so the Broker binding,
    /// approval args key and apply journal all key on identity, never on the name token.
    /// </summary>
    private async Task<(SubagentChangeSet Changes, ToolProposal Proposal)> LoadAsync(ToolProposal proposal, CancellationToken ct, bool inspection = false)
    {
        if (proposal.ToolId != "agent_apply" || proposal.ToolVersion != "1.0.0"
            || !SubagentContractValidator.Validate(proposal.ToolId, proposal.Arguments).IsValid)
            throw new HarnessStoreException("invalid_subagent_arguments");
        var root = await events.GetRunAsync(proposal.RunId, ct).ConfigureAwait(false)
            ?? throw new HarnessStoreException("subagent_apply_root_inactive");
        if (root.State is not (HarnessRunState.Running or HarnessRunState.WaitingApproval
            or HarnessRunState.WaitingUser or HarnessRunState.WaitingSubagents)
            && !(inspection && root.State == HarnessRunState.ReconciliationRequired))
            throw new HarnessStoreException("subagent_apply_root_inactive");
        if (await agents.IsInternalSessionAsync(root.SessionId, ct).ConfigureAwait(false))
            throw new HarnessStoreException("subagent_apply_ownership_denied");
        var agentId = proposal.Arguments.GetProperty("agent_id").GetString()!;
        var version = proposal.Arguments.GetProperty("result_version").GetInt64();
        // An owned child, or a detached child of an earlier root in this session (ADR 0045).
        // Its result and journal stay keyed by the creating root; the applying root's own
        // policy and approval still govern the write.
        var owner = await agents.FindVisibleAsync(root.RunId, agentId, ct).ConfigureAwait(false);
        if (owner is null || owner.Role != SubagentRole.Coding)
            throw new HarnessStoreException("subagent_apply_ownership_denied");
        // A shared-workspace child writes directly in the parent checkout: its result has no
        // change set to integrate, so apply is refused before any journal work with a named code.
        if (await agents.IsSharedWorkspaceAsync(owner.AgentId, ct).ConfigureAwait(false))
            throw new HarnessStoreException("subagent_apply_shared_workspace");
        var result = (await results.ListAsync(owner.RootRunId, owner.AgentId, ct).ConfigureAwait(false)).SingleOrDefault(r => r.Version == version);
        if (result is null || result.State != HarnessRunState.Completed || result.Code is not null)
            throw new HarnessStoreException("subagent_apply_result_unavailable");
        var frozen = await changes.GetAsync(owner.RootRunId, owner.AgentId, result.RunId, ct).ConfigureAwait(false)
            ?? throw new HarnessStoreException("subagent_changes_missing");
        if (frozen.ResultVersion != version) throw new HarnessStoreException("subagent_apply_result_unavailable");
        return (frozen, NormalizeAgentId(proposal, owner.AgentId));
    }

    private static ToolProposal NormalizeAgentId(ToolProposal proposal, string agentId)
    {
        if (string.Equals(proposal.Arguments.GetProperty("agent_id").GetString(), agentId, StringComparison.Ordinal))
            return proposal;
        var arguments = System.Text.Json.Nodes.JsonNode.Parse(proposal.Arguments.GetRawText())!.AsObject();
        arguments["agent_id"] = agentId;
        return new ToolProposal(proposal.RunId, proposal.ModelStepId, proposal.ToolCallId, proposal.ProviderCallId,
            proposal.ModelOrder, proposal.ToolId, proposal.ToolVersion, System.Text.Json.JsonSerializer.SerializeToElement(arguments));
    }

    public void Dispose() => _operations.Dispose();
}
