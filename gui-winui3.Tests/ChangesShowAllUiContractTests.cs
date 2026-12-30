using System;
using Xunit;

namespace RuApp.Tests;

/// <summary>
/// The Changes tab never silently hides changed files: its header reports the true
/// session count and Show all lifts the bounded row cap for the session view.
/// </summary>
public sealed class ChangesShowAllUiContractTests
{
    [Fact]
    public void The_changes_tab_reports_the_true_file_count_and_shows_all_on_request()
    {
        var document = GuiSource.Xml("Controls", "AgentSidePanelControl.xaml");
        var showAll = GuiSource.Require(document, "ShowAllChangesButton");
        Assert.Equal("OnShowAllChangesClick", GuiSource.AttributeValue(showAll, "Click"));
        Assert.Equal("Collapsed", GuiSource.AttributeValue(showAll, "Visibility"));
        Assert.Contains("Show all", GuiSource.AttributeValue(showAll, "Content") ?? string.Empty, StringComparison.Ordinal);

        string panel = GuiSource.Text("Controls", "AgentSidePanelControl.Changes.cs");
        string render = GuiSource.MethodBody(panel, "RenderChanges");
        Assert.Contains("RenderChanges(IReadOnlyList<ChangesTabRow> rows, int added, int removed, int totalFiles)", panel, StringComparison.Ordinal);
        Assert.Contains("_totalChangeFiles = Math.Max(totalFiles, rows.Count);", render, StringComparison.Ordinal);
        string apply = GuiSource.MethodBody(panel, "ApplyChangeRows");
        Assert.Contains("bool moreFiles = _allChangeRows.Count < _totalChangeFiles;", apply, StringComparison.Ordinal);
        Assert.Contains("ShowAllChangesButton.Visibility = moreFiles ? Visibility.Visible : Visibility.Collapsed;", apply, StringComparison.Ordinal);
        Assert.Contains("ChangesSummaryText.Text = SidePanelSummary.ChangesLabel(visible.Count, _totalChangeFiles);", apply, StringComparison.Ordinal);

        string chat = GuiSource.ViewText("ChatView");
        string refresh = GuiSource.MethodBody(chat, "RefreshSidePanelEdits");
        Assert.Contains("_showAllChanges ? int.MaxValue : ChangesTabProjection.MaxRows", refresh, StringComparison.Ordinal);
        Assert.Contains("SidePanel.RenderChanges(projection.Rows, projection.Added, projection.Removed, projection.TotalFiles);", refresh, StringComparison.Ordinal);
        string requested = GuiSource.MethodBody(chat, "OnShowAllChangesRequested");
        Assert.Contains("_showAllChanges = true;", requested, StringComparison.Ordinal);
        Assert.Contains("_sidePanelEditsDirty = true;", requested, StringComparison.Ordinal);
        Assert.Contains("RefreshSidePanelEdits();", requested, StringComparison.Ordinal);
        // The lifted cap is per session view: opening another session (or closing the
        // tab) goes back to the bounded default.
        Assert.Contains("_showAllChanges = false;", GuiSource.MethodBody(chat, "OpenSessionAsync"), StringComparison.Ordinal);
        Assert.Contains("_showAllChanges = false;", GuiSource.MethodBody(chat, "OnSidePanelTabClosed"), StringComparison.Ordinal);
    }
}
