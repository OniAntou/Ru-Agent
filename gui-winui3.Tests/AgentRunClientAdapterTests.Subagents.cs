using RuApp.Services;
using Xunit;
namespace RuApp.Tests;
public sealed partial class AgentRunClientAdapterTests
{
    [Fact]
    public void Subagent_client_observes_and_only_chooses_the_next_attempt_model()
    {
        // ADR 0022 amendment: the user may choose a child's next model and effort; messaging,
        // cancelling and applying stay the main agent's.
        Assert.Equal(new[] { "ClearSubagentModelAsync", "GetSubagentAsync", "ListChildActivityAsync",
                "ListSubagentsAsync", "SetSubagentModelAsync" },
            typeof(ISubagentClient).GetMethods().Select(m => m.Name).OrderBy(x => x).ToArray());
    }
}
