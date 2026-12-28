using System.Text.Json;
using RuAgent.Protocol;
using RuAgent.Protocol.Subagents;

namespace RuAgent.Harness.Core.Subagents;

/// <summary>
/// Written with the parked projection, referencing the already authorized original tool call.
/// <see cref="RequestedAgentIds"/> keeps the model's exact tokens (ids or names) so the
/// persisted arguments still validate; <see cref="AgentIds"/> carries the canonical agent ids
/// the Host resolved before parking, and is what results and wake checks query.
/// </summary>
public sealed class SubagentWaitIntent
{
    public SubagentWaitIntent(ModelStepId stepId, ToolCallId callId, ExecutionId executionId, string providerCallId, JsonElement arguments)
        : this(stepId, callId, executionId, providerCallId, arguments, null) { }

    internal SubagentWaitIntent(ModelStepId stepId, ToolCallId callId, ExecutionId executionId, string providerCallId,
        JsonElement arguments, IReadOnlyList<string>? resolvedAgentIds)
    {
        _ = stepId.Value;
        _ = callId.Value;
        _ = executionId.Value;
        if (!ProviderCallIdContract.IsValid(providerCallId) || !SubagentContractValidator.Validate("agent_wait", arguments).IsValid)
            throw new ArgumentException("subagent_wait_invalid");
        var requested = Array.AsReadOnly(arguments.GetProperty("agent_ids").EnumerateArray().Select(value => value.GetString()!).ToArray());
        var resolved = resolvedAgentIds is null ? requested : Array.AsReadOnly(resolvedAgentIds.ToArray());
        if (resolved.Count != requested.Count || resolved.Any(id => !SubagentContractValidator.IsValidId(id)))
            throw new ArgumentException("subagent_wait_invalid");
        ModelStepId = stepId;
        ToolCallId = callId;
        ExecutionId = executionId;
        ProviderCallId = providerCallId;
        RequestedAgentIds = requested;
        AgentIds = resolved;
        TimeoutMs = arguments.TryGetProperty("timeout_ms", out var timeout) ? timeout.GetInt32() : 30000;
    }

    private SubagentWaitIntent(ModelStepId stepId, ToolCallId callId, ExecutionId executionId, string providerCallId,
        IReadOnlyList<string> requestedAgentIds, IReadOnlyList<string> agentIds, int timeoutMs)
    {
        foreach (var id in agentIds)
            if (!SubagentContractValidator.IsValidId(id)) throw new ArgumentException("subagent_wait_invalid");
        if (agentIds.Count != requestedAgentIds.Count) throw new ArgumentException("subagent_wait_invalid");
        ModelStepId = stepId;
        ToolCallId = callId;
        ExecutionId = executionId;
        ProviderCallId = providerCallId;
        RequestedAgentIds = requestedAgentIds;
        AgentIds = agentIds;
        TimeoutMs = timeoutMs;
    }

    public ModelStepId ModelStepId { get; }
    public ToolCallId ToolCallId { get; }
    public ExecutionId ExecutionId { get; }
    public string ProviderCallId { get; }
    public IReadOnlyList<string> RequestedAgentIds { get; }
    public IReadOnlyList<string> AgentIds { get; }
    public int TimeoutMs { get; }

    /// <summary>Same wait with Host-resolved canonical agent ids; the raw arguments stay unchanged.</summary>
    public SubagentWaitIntent WithResolvedAgentIds(IReadOnlyList<string> agentIds) =>
        new(ModelStepId, ToolCallId, ExecutionId, ProviderCallId, RequestedAgentIds, agentIds, TimeoutMs);
}
