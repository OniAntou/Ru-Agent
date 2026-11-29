using RuAgent.Harness.Core.Context;

namespace RuAgent.Harness.Core.Tests.Fakes;

/// <summary>
/// Fixed model context window for coordinator/compaction tests: the size is known
/// up front, so no provider lookup or estimator is involved.
/// </summary>
internal sealed class StaticModelContextLimitProvider(long? limitTokens) : IModelContextLimitProvider
{
    public ValueTask<long?> MaxPromptTokensAsync(RunId runId, CancellationToken cancellationToken) =>
        ValueTask.FromResult(limitTokens);
}
