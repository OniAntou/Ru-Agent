using RuApp.Models;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class SidePanelSummaryTests
{
    [Fact]
    public void Bounded_preview_keeps_running_processes_first_without_changing_full_observation()
    {
        AgentTaskRow[] rows = [new("done", "exited", 0), new("one", "running", null),
            new("two", "running", null), new("three", "running", null), new("last", "exited", 1)];
        Assert.Equal(["one", "two", "three"], SidePanelSummary.PreviewTasks(rows).Select(row => row.ExecutionId));
        Assert.Equal(5, rows.Length);
        Assert.Empty(SidePanelSummary.PreviewTasks([]));
    }

    [Fact]
    public void Summary_counts_changed_files_and_says_how_many_of_them_are_shown()
    {
        Assert.Equal("No file changes", SidePanelSummary.ChangesLabel(0, 0));
        Assert.Equal("1 file changed", SidePanelSummary.ChangesLabel(1, 1));
        Assert.Equal("2 files changed", SidePanelSummary.ChangesLabel(2, 2));
        // A capped list (or hidden scratch rows) names how many of the session's files
        // it shows instead of pretending the visible rows are all the files changed.
        Assert.Equal("Showing 2 of 5 files", SidePanelSummary.ChangesLabel(2, 5));
        Assert.Equal("Showing 0 of 7 files", SidePanelSummary.ChangesLabel(0, 7));
        Assert.Equal("1 file hidden", SidePanelSummary.ChangesLabel(0, 1));
    }

    [Fact]
    public void Stop_state_notifies_the_bound_action_without_changing_task_observation()
    {
        var row = new AgentTaskRow("task", "running", null, "npm test");
        var updates = new List<string?>();
        row.PropertyChanged += (_, e) => updates.Add(e.PropertyName);
        row.IsStopping = true;
        Assert.False(row.CanStop);
        Assert.Equal("Stopping…", row.StopText);
        Assert.Contains(nameof(AgentTaskRow.CanStop), updates);
        Assert.Contains(nameof(AgentTaskRow.StopText), updates);
        Assert.True(row.HasSameObservation(new("task", "running", null, "npm test")));
        row.IsStopping = false;
        Assert.True(row.CanStop);
        Assert.False(new AgentTaskRow("done", "exited", 0).CanStop);
    }

    [Theory]
    [InlineData("running", null, true, false, false, false)]
    [InlineData("exited", 0, false, true, false, false)]
    [InlineData("exited", null, false, true, false, false)]
    [InlineData("exited", 2, false, false, true, false)]
    [InlineData("exited", -1, false, false, true, false)]
    [InlineData("failed", null, false, false, true, false)]
    [InlineData("killed", null, false, false, false, true)]
    [InlineData("expired", null, false, false, false, true)]
    [InlineData("unknown", null, false, false, false, false)]
    public void Task_icon_flags_follow_the_task_state(string state, int? exitCode, bool running, bool succeeded, bool failed, bool stopped)
    {
        var row = new AgentTaskRow("task", state, exitCode);
        Assert.Equal(running, row.IsRunning);
        Assert.Equal(succeeded, row.ShowSucceeded);
        Assert.Equal(failed, row.ShowFailed);
        Assert.Equal(stopped, row.ShowStopped);
    }

    [Fact]
    public void Task_output_display_falls_back_to_loading_until_output_arrives()
    {
        var row = new AgentTaskRow("task", "exited", 0);
        Assert.False(row.IsExpanded);
        Assert.Null(row.OutputText);
        Assert.Equal("Loading output…", row.OutputDisplayText);

        var updates = new List<string?>();
        row.PropertyChanged += (_, e) => updates.Add(e.PropertyName);
        row.IsExpanded = true;
        row.OutputText = "hello";
        Assert.Equal("hello", row.OutputDisplayText);
        Assert.Contains(nameof(AgentTaskRow.IsExpanded), updates);
        Assert.Contains(nameof(AgentTaskRow.OutputDisplayText), updates);
    }
}
