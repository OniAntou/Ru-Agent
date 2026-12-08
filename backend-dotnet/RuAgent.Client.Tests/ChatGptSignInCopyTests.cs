using Xunit;

namespace RuAgent.Client.Tests;

public sealed class ChatGptSignInCopyTests
{
    [Fact]
    public void A_refused_code_mentions_that_a_free_plan_cannot_be_used()
    {
        var message = SettingsApiClient.DescribeChatGptSignIn(
            new BrowserSignInResult("failed", "chatgpt_sign_in_rejected", null, "invalid_grant"));

        Assert.Contains("Free plan", message);
        Assert.Contains("Plus or Pro", message);
    }

    [Fact]
    public void Other_refusals_name_their_detail_without_the_free_plan_guess()
    {
        var message = SettingsApiClient.DescribeChatGptSignIn(
            new BrowserSignInResult("failed", "chatgpt_sign_in_rejected", null, "invalid_request"));

        Assert.Contains("(invalid_request)", message);
        Assert.DoesNotContain("Free plan", message);
    }
}
