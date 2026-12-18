using RuApp.Services;
using Xunit;
namespace RuApp.Tests;
public sealed partial class AgentRunClientAdapterTests
{
    [Fact]
    public void Subagent_client_observes_chooses_the_next_attempt_model_and_stops_a_child()
    {
        // ADR 0022 amendment: the user may choose a child's next model and effort, and stop a
        // working child; messaging and applying stay the main agent's.
        Assert.Equal(new[] { "CancelSubagentAsync", "ClearSubagentModelAsync", "GetChildContextAsync", "GetSubagentAsync", "ListChildActivityAsync",
                "ListSubagentsAsync", "SetSubagentModelAsync" },
            typeof(ISubagentClient).GetMethods().Select(m => m.Name).OrderBy(x => x).ToArray());
    }
}
