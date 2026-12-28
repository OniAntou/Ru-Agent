using System.Security.Cryptography;
using System.Text;

namespace RuAgent.Protocol.Subagents;

/// <summary>
/// Deterministic subagent identity shared by spawn preflight and creation. The Host
/// derives the agent id from the creating root run and the model tool-call id so a
/// replayed call maps to the same durable child.
/// </summary>
public static class SubagentIdentity
{
    public static string AgentIdFor(string rootRunId, string invocationId) =>
        "agent_" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rootRunId + ":" + invocationId)))
            .ToLowerInvariant()[..32];
}
