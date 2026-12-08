using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class QuotaCardTargetTests
{
    private const string Selected = "models.dev:openrouter";

    private static AgentRunModel Run(string status, string sessionId = "session") => new(
        "run", sessionId, "workspace", status, null, "standard", 1, "hash", 1, 1, "now", "now", null, null, null, null,
        ProviderBackend: "models.dev:opencode-go");

    [Fact]
    public void A_live_run_keeps_its_pinned_provider_and_its_start_and_end_read_again()
    {
        var before = QuotaCardTarget.For("session", null, Selected);
        var running = QuotaCardTarget.For("session", Run("running"), Selected);
        var ended = QuotaCardTarget.For("session", Run("completed"), Selected);

        Assert.Equal("models.dev:opencode-go", running.Backend);
        Assert.Equal(Selected, ended.Backend);
        Assert.NotEqual(before.Key, running.Key);
        Assert.NotEqual(running.Key, ended.Key);
    }

    [Theory]
    [InlineData("running", true)]
    [InlineData("waiting_subagents", true)]
    [InlineData("waiting_approval", false)]
    [InlineData("waiting_user", false)]
    [InlineData("completed", false)]
    public void It_asks_again_only_while_the_run_is_spending(string status, bool polls)
    {
        Assert.Equal(polls, QuotaCardTarget.For("session", Run(status), Selected).Polls);
    }

    [Fact]
    public void Another_sessions_run_does_not_choose_the_provider()
    {
        Assert.Equal(Selected, QuotaCardTarget.For("session", Run("running", "other"), Selected).Backend);
    }

    [Fact]
    public void Only_a_catalog_provider_is_read()
    {
        Assert.True(QuotaCardTarget.For("session", null, Selected).Reads);
        Assert.False(QuotaCardTarget.For("session", null, "Anthropic").Reads);
    }
}
