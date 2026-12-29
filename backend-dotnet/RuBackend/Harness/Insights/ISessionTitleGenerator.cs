using RuAgent.Harness.Core;

namespace RuBackend.Harness.Insights;

public sealed record SessionTitleCallResult(string? Text, ModelUsage? Usage, string? FailureCode, string ModelId);

public interface ISessionTitleGenerator
{
    Task<SessionTitleCallResult> GenerateTitleAsync(
        AgentRun run, string userRequest, string outcome, CancellationToken cancellationToken);
}
