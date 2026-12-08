using Xunit;

namespace RuAgent.Client.Tests;

public sealed class OpenRouterSignInCopyTests
{
    [Theory]
    [InlineData("signed_in", null, "daily request limit")]
    [InlineData("canceled", null, "canceled or timed out")]
    [InlineData("failed", "openrouter_sign_in_denied", "declined")]
    [InlineData("failed", "openrouter_sign_in_rejected", "refused")]
    [InlineData("failed", "openrouter_key_not_saved", "could not be saved")]
    [InlineData("failed", "openrouter_sign_in_unavailable", "could not be reached")]
    public void Every_outcome_says_what_happened(string state, string? code, string expected) =>
        Assert.Contains(expected, SettingsApiClient.DescribeOpenRouterSignIn(new BrowserSignInResult(state, code, null)));
}
