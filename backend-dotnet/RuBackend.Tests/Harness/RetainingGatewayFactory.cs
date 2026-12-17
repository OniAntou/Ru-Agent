extern alias Broker;

using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Policy;
using RuBackend.Harness.Broker;

namespace RuBackend.Tests.Harness;

/// <summary>A Broker seam that only counts parent retention: every spawn retains its parent (ADR 0045).</summary>
internal sealed class RetainingGatewayFactory : IToolGatewayFactory
{
    public int Retained;
    /// <summary>When set, retention fails like the Broker does (for example at capacity).</summary>
    public Exception? RetainFailure;
    public bool IsConfigured => true;
    public Task RetainDetachedParentAsync(RunId parentRunId, CancellationToken cancellationToken)
    {
        if (RetainFailure is not null) return Task.FromException(RetainFailure);
        Retained++;
        return Task.CompletedTask;
    }
    public Task<IToolGateway> CreateAsync(string workspaceRoot, PolicySnapshot policySnapshot,
        RunId runId, string? agentSessionId, CancellationToken cancellationToken) =>
        Task.FromException<IToolGateway>(new InvalidOperationException("test_gateway_unavailable"));
    public Task<System.Text.Json.Nodes.JsonObject> ListSessionTasksAsync(string runId, RuAgent.Protocol.SessionTaskRequest request,
        CancellationToken cancellationToken) =>
        Task.FromException<System.Text.Json.Nodes.JsonObject>(new InvalidOperationException("test_gateway_unavailable"));
    public Task<(bool Authorized, string? AuthorizationToken, Broker::RuAgent.Broker.Policy.ApprovalRememberPlan? RememberPlan)> RespondApprovalAsync(string runId, string hostApprovalId,
        string command, CancellationToken cancellationToken) =>
        Task.FromException<(bool Authorized, string? AuthorizationToken, Broker::RuAgent.Broker.Policy.ApprovalRememberPlan? RememberPlan)>(new InvalidOperationException("test_gateway_unavailable"));
    public Task<bool> RevokeSessionGrantsAsync(string sessionId, CancellationToken cancellationToken) => Task.FromResult(true);
    public Task CloseSessionAsync(string sessionId, CancellationToken cancellationToken) => Task.CompletedTask;
    public Task CloseRunAsync(string runId) => Task.CompletedTask;
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
