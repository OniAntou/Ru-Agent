using RuAgent.Protocol.Subagents;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class SubagentTreeModelTests
{
    [Fact]
    public void Disposed_tree_releases_visual_lifecycle_callbacks_before_token_disposal()
    {
        var source = GuiSource.ViewText("SubagentTreeView");
        var dispose = source[source.IndexOf("public void Dispose()", StringComparison.Ordinal)..];
        // The parent disposes the tree before WinUI is guaranteed to raise Unloaded.
        Assert.Contains("Loaded -= OnLoaded", dispose, StringComparison.Ordinal);
        Assert.Contains("Unloaded -= OnUnloaded", dispose, StringComparison.Ordinal);
        Assert.True(dispose.IndexOf("Unloaded -=", StringComparison.Ordinal)
            < dispose.IndexOf("_lifetime.Dispose()", StringComparison.Ordinal));
    }

    private static SubagentListResponse Snapshot(string root, string id, string status = "running") =>
        new(root, status, id, [], [], 0, new(0, 0, null, null, null, false));

    private static SubagentSummary Child(string id) => new(id, "coding", $"Task {id}.", false,
        [new($"run_{id}", 1, "completed", 1, "provider", "model", "chat_completions", null, null)],
        [new(1, $"run_{id}", "completed", null, null, null, true, null)]);

    [Theory]
    [InlineData(9)]
    [InlineData(64)]
    public void Snapshots_with_more_than_eight_children_are_applied_and_every_child_is_preserved(int count)
    {
        var model = new SubagentTreeModel();
        model.Bind("root_one");
        var children = Enumerable.Range(1, count).Select(index => Child($"agent_{index:00}")).ToArray();
        var snapshot = new SubagentListResponse("root_one", "running", $"snapshot_{count}", children, [], 0,
            new(0, 0, null, null, null, false));

        Assert.True(model.Apply(model.BeginRead(), snapshot));
        Assert.Equal(count, model.Snapshot!.Agents.Count);
        // The summary card and list draw every child; no family-size cap drops the snapshot.
        Assert.Equal(count, SubagentPresentation.CardRows(model.Snapshot).Length);
        Assert.True(model.SelectAgent($"agent_{count:00}"));
        Assert.Equal($"agent_{count:00}", model.Selected!.AgentId);
        // A newer snapshot still applies and stale ones still lose.
        var newer = snapshot with { SnapshotId = $"snapshot_{count}_next" };
        var old = model.BeginRead();
        var current = model.BeginRead();
        Assert.True(model.Apply(current, newer));
        Assert.False(model.Apply(old, snapshot with { SnapshotId = "stale" }));
    }

    [Fact]
    public void Root_changes_replays_and_out_of_order_responses_preserve_current_ownership()
    {
        var model = new SubagentTreeModel();
        model.Bind("root_one");
        var old = model.BeginRead();
        var current = model.BeginRead();
        Assert.True(model.Apply(current, Snapshot("root_one", "new")));
        Assert.False(model.Apply(old, Snapshot("root_one", "old")));
        Assert.False(model.Apply(model.BeginRead(), Snapshot("root_one", "new")));
        model.Bind("root_two");
        Assert.False(model.Apply(current, Snapshot("root_one", "stale")));
        Assert.Null(model.Snapshot);
        Assert.True(model.Apply(model.BeginRead(), Snapshot("root_two", "two", "completed")));
    }

    [Fact]
    public void Tree_exposes_user_controls_but_no_apply_or_approval_controls()
    {
        var source = GuiSource.ViewText("SubagentTreeView");
        // The user can follow up, read outcomes and read the shared task board; applying a
        // child's result or answering its approvals remains the main agent's action.
        foreach (var action in new[]
        {
            "ApplySubagentAsync", "RespondSubagentApprovalAsync", "OnSend(", "OnApply(", "OnApprove(", "OnDeny(",
        })
            Assert.DoesNotContain(action, source, StringComparison.Ordinal);
        foreach (var control in new[] { "SendSubagentMessageAsync", "ListSubagentTasksAsync" })
            Assert.Contains(control, source, StringComparison.Ordinal);
        Assert.DoesNotContain("CancelSubagentAsync", source, StringComparison.Ordinal);
        Assert.DoesNotContain("InterruptSubagentAsync", source, StringComparison.Ordinal);
        Assert.DoesNotContain("SubagentModels", GuiSource.ViewText("SettingsView"), StringComparison.Ordinal);
        Assert.Contains("GetSubagentAsync", source, StringComparison.Ordinal);
        Assert.Contains("OnExportResult", source, StringComparison.Ordinal);
        Assert.False(Snapshot("root", "five").Usage.IsComplete);
        Assert.Null(Snapshot("root", "five").Usage.TotalTokens);
    }
}
