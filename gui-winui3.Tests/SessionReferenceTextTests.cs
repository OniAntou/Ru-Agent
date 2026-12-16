using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class SessionReferenceTextTests
{
    [Fact]
    public void A_copied_reference_is_the_mention_the_Host_resolves()
    {
        // ADR 0071: a root session id after "@session:", nothing else.
        Assert.Equal("@session:0123456789abcdef0123456789abcdef",
            SessionReferenceText.For(" 0123456789abcdef0123456789abcdef "));
    }
}
