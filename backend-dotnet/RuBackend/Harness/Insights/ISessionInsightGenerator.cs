using RuAgent.Harness.Core;

namespace RuBackend.Harness.Insights;

public sealed record SessionInsightCallResult(string? Text, ModelUsage? Usage, string? FailureCode, string ModelId);

public interface ISessionInsightGenerator
{
    Task<SessionInsightCallResult> GenerateTitleAsync(
        AgentRun run, string userRequest, string outcome, CancellationToken cancellationToken);

    Task<SessionInsightCallResult> GenerateTurnSummaryAsync(
        AgentRun run, string userRequest, string activityDigest, string replyExcerpt, CancellationToken cancellationToken);
}
