using RuAgent.Harness.Persistence;
using RuBackend.Harness.Subagents;
using Xunit;

namespace RuBackend.Tests.Harness;

public sealed class SubagentControlRetryTests
{
    [Fact]
    public async Task Retry_returns_the_result_of_the_second_attempt()
    {
        var calls = 0;
        var result = await SubagentControlDispatcher.RetryIdempotentAsync(() =>
        {
            calls++;
            return calls == 1 ? Task.FromException<int>(new IOException("locked")) : Task.FromResult(7);
        }, default);

        Assert.Equal(7, result);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task Retry_that_finds_the_reserved_allocation_reports_the_first_failure()
    {
        var calls = 0;
        var error = await Assert.ThrowsAsync<IOException>(() =>
            SubagentControlDispatcher.RetryIdempotentAsync<int>(() =>
            {
                calls++;
                return calls == 1
                    ? Task.FromException<int>(new IOException("worktree copy failed"))
                    : Task.FromException<int>(new HarnessStoreException("subagent_preparation_incomplete"));
            }, default));

        Assert.Equal("worktree copy failed", error.Message);
        Assert.Equal(2, calls);
    }
}
