using System.Text.Json;
using Xunit;

namespace RuAgent.Protocol.Tests;

public sealed class ToolArgumentDiagnosticsTests
{
    [Theory]
    [InlineData("write_file", "{\"path\":\"file\",\"content\":42}", "content")]
    [InlineData("write_file", "{\"path\":42,\"content\":\"private content\"}", "path")]
    [InlineData("powershell", "{\"script\":42}", "script")]
    [InlineData("run_process", "{\"executable\":\"node\",\"arguments\":\"private content\"}", "arguments")]
    public void Feedback_names_the_schema_field_without_echoing_scripts_or_file_content(string tool, string args, string field)
    {
        using var json = JsonDocument.Parse(args);
        var issue = Assert.IsType<ToolArgumentIssue>(ToolArgumentDiagnostics.Find(tool, "1.0.0", json.RootElement));
        Assert.Equal(field, issue.Field);
        Assert.DoesNotContain("private content", issue.Hint);
        Assert.Contains(field, issue.Hint);
    }

    [Fact]
    public void A_valid_escaped_enum_is_not_a_malformed_argument()
    {
        using var json = JsonDocument.Parse("""{"purpose":"\u0076erification","script":"dotnet test"}""");
        Assert.Null(ToolArgumentDiagnostics.Find("powershell", "1.0.0", json.RootElement));
    }

    [Fact]
    public void A_missing_required_field_gets_a_short_hint_without_quoting_advice()
    {
        using var json = JsonDocument.Parse("""{"arguments":["-c","print(1)"],"purpose":"inspection"}""");
        var issue = Assert.IsType<ToolArgumentIssue>(ToolArgumentDiagnostics.Find("run_process", "1.0.0", json.RootElement));

        Assert.Equal("Missing required argument executable.", issue.Hint);
    }

    [Theory]
    [InlineData("grep", "{\"query\":\"x\",\"context_lines\":-1}", "context_lines", "from 0 to 10", "-1")]
    [InlineData("grep", "{\"query\":\"x\",\"context_lines\":11}", "context_lines", "from 0 to 10", "11")]
    [InlineData("grep", "{\"query\":\"x\",\"max_results\":513}", "max_results", "from 1 to 512", "513")]
    [InlineData("read", "{\"path\":\"a.txt\",\"offset\":-1}", "offset", "at least 0", "-1")]
    public void An_integer_outside_the_schema_range_names_the_field_and_bounds_without_echoing_content(
        string tool, string args, string field, string bounds, string received)
    {
        using var json = JsonDocument.Parse(args);
        var issue = Assert.IsType<ToolArgumentIssue>(ToolArgumentDiagnostics.Find(tool, "1.0.0", json.RootElement));

        Assert.Equal(field, issue.Field);
        Assert.Contains(field, issue.Hint);
        Assert.Contains(bounds, issue.Hint);
        Assert.Contains($"received {received}", issue.Hint);
    }

    [Fact]
    public void A_grep_output_mode_outside_the_enum_is_a_named_field_issue()
    {
        using var json = JsonDocument.Parse("""{"query":"x","output_mode":"lines"}""");
        var issue = Assert.IsType<ToolArgumentIssue>(ToolArgumentDiagnostics.Find("grep", "1.0.0", json.RootElement));

        Assert.Equal("output_mode", issue.Field);
        Assert.Contains("\"files\"", issue.Hint);
        Assert.Contains("received \"lines\"", issue.Hint);
    }

    [Fact]
    public void In_range_grep_mode_and_context_arguments_have_no_issue()
    {
        using var json = JsonDocument.Parse("""{"query":"x","context_lines":10,"output_mode":"count"}""");
        Assert.Null(ToolArgumentDiagnostics.Find("grep", "1.0.0", json.RootElement));
    }
}
