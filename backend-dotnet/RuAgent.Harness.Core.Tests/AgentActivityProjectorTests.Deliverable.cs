using RuAgent.Protocol.Harness;
using Xunit;

namespace RuAgent.Harness.Core.Tests;

/// <summary>
/// A presented file (ADR 0070) and the session goal (ADR 0069) as transcript rows.
/// </summary>
public sealed partial class AgentActivityProjectorTests
{
    [Fact]
    public void A_presented_file_is_a_deliverable_row_with_its_name_path_and_one_line_description()
    {
        var activity = AgentActivityProjector.ProjectTool(
            Proposal("present", "{\"path\":\"out/q3/report.xlsx\",\"description\":\"Q3 sales\\n\\tby region\"}"),
            AgentActivityState.Completed);

        Assert.Equal(AgentActivityKind.Deliverable, activity.Kind);
        Assert.Equal("Present", activity.ToolDisplay);
        Assert.Equal("report.xlsx", activity.FileName);
        Assert.Equal("out/q3/report.xlsx", activity.RelativePath);
        Assert.Equal("Q3 sales by region", activity.Detail);
    }

    [Fact]
    public void A_presented_path_that_is_not_safe_and_relative_gives_the_row_no_path()
    {
        var activity = AgentActivityProjector.ProjectTool(
            Proposal("present", "{\"path\":\"C:\\\\Users\\\\me\\\\secret.txt\"}"), AgentActivityState.Failed);

        Assert.Equal(AgentActivityKind.Deliverable, activity.Kind);
        Assert.Null(activity.RelativePath);
        Assert.Null(activity.Detail);
    }

    [Theory]
    [InlineData("{\"action\":\"set\",\"objective\":\"Ship the client\"}", "set: Ship the client")]
    [InlineData("{\"action\":\"complete\"}", "completed")]
    [InlineData("{\"action\":\"clear\"}", "cleared")]
    public void A_goal_row_says_what_the_call_did(string arguments, string expected)
    {
        var activity = AgentActivityProjector.ProjectTool(Proposal("goal", arguments), AgentActivityState.Completed);

        Assert.Equal("Goal", activity.ToolDisplay);
        Assert.Equal(expected, activity.Detail);
    }
}
