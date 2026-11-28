using RuAgent.Harness.Core.Prompting;
using RuAgent.Protocol;
using RuAgent.Protocol.Harness;
using Xunit;

namespace RuAgent.Harness.Core.Tests;

/// <summary>
/// Pins the bounds the harness and the wire contract must share, so an edit on one side fails
/// here instead of in a client at runtime.
/// </summary>
public sealed class ContractBoundInvariantsTests
{
    /// <summary>
    /// The waiting steer list is returned whole and JSON escapes one text character to at most
    /// six bytes. The worst-case serialized text plus the per-steer envelope slack must stay
    /// below the client's 8 MiB response bound
    /// (<c>RuAgent.Client/BoundedHttpResponseReader.MaximumBytes</c>).
    /// </summary>
    [Fact]
    public void Pending_steer_byte_budget_stays_under_the_client_response_bound()
    {
        const long clientResponseBound = 8L * 1024 * 1024;
        Assert.True(AgentSteerLimits.MaxPendingBytes * 6L + (64L * 1024) < clientResponseBound);
    }

    /// <summary>
    /// One tool-call argument bound: the harness step model, and everything derived from it
    /// (the provider continuation, the payload policy), uses the protocol constant.
    /// </summary>
    [Fact]
    public void Harness_tool_argument_bound_is_the_protocol_bound()
    {
        Assert.Equal(AgentToolArgumentLimits.MaximumArgumentBytes, ModelToolCall.MaximumArgumentBytes);
        Assert.Equal(AgentToolArgumentLimits.MaximumArgumentBytes, ProviderContinuation.MaximumFunctionArgumentsBytes);
    }
}
