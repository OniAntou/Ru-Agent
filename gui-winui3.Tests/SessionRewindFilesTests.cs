using System.Text.Json;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class SessionRewindFilesTests
{
    [Fact]
    public void A_preview_lists_what_each_file_would_do_and_the_notes()
    {
        var report = Parse("""
            {"files":[
              {"path":"src/a.cs","action":"restore","status":"ready"},
              {"path":"src/new.cs","action":"delete","status":"ready"},
              {"path":"src/b.cs","action":"restore","status":"skipped","code":"changed_since_agent"}],
             "outside_workspace_count":2,"incomplete":true,"run_active":false}
            """);

        Assert.True(report.CanRestore);
        Assert.True(report.NeedsChoice);
        Assert.Equal(
            [
                "src/a.cs — will be restored",
                "src/new.cs — will be deleted (the agent created it)",
                "src/b.cs — left unchanged: changed outside the agent since",
                "2 files outside the workspace can't be restored.",
                "Some changes from these turns weren't recorded and can't be restored.",
            ],
            report.PreviewLines());
    }

    [Fact]
    public void A_rewind_that_touched_no_files_needs_no_choice()
    {
        var report = Parse("""{"files":[],"outside_workspace_count":0,"incomplete":false,"run_active":false}""");

        Assert.False(report.NeedsChoice);
        Assert.False(report.CanRestore);
        Assert.Null(report.ResultSummary());
    }

    [Fact]
    public void A_long_preview_is_capped()
    {
        var files = string.Join(",", Enumerable.Range(0, 11).Select(index =>
            $$"""{"path":"f{{index}}.txt","action":"restore","status":"ready"}"""));
        var report = Parse($$"""{"files":[{{files}}]}""");

        var lines = report.PreviewLines();
        Assert.Equal(RewindFileReport.MaxPreviewLines + 1, lines.Count);
        Assert.Equal("…and 3 more", lines[^1]);
    }

    [Fact]
    public void The_result_summary_counts_restored_files_and_names_the_first_one_left_alone()
    {
        Assert.Equal("Rewound. 2 files restored.", Parse("""
            {"files":[{"path":"a","status":"restored"},{"path":"b","status":"restored"}]}
            """).ResultSummary());
        Assert.Equal("Rewound. 1 file restored; 2 left unchanged (b: changed outside the agent since, …); 1 outside the workspace not restored.",
            Parse("""
                {"files":[{"path":"a","status":"restored"},
                          {"path":"b","status":"skipped","code":"changed_since_agent"},
                          {"path":"c","status":"skipped","code":"checkpoint_expired"}],
                 "outside_workspace_count":1}
                """).ResultSummary());
    }

    [Fact]
    public void Malformed_reports_are_not_read_as_files()
    {
        Assert.Null(RewindFileReport.Parse(JsonDocument.Parse("[]").RootElement));
        var report = Parse("""{"files":[3,{"path":null}],"outside_workspace_count":-4}""");
        Assert.Equal(0, report.OutsideWorkspaceCount);
        Assert.Equal("skipped", Assert.Single(report.Files).Status);
    }

    private static RewindFileReport Parse(string json) =>
        RewindFileReport.Parse(JsonDocument.Parse(json).RootElement)!;
}
