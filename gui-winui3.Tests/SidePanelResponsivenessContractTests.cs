using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace RuApp.Tests;

public sealed class SidePanelResponsivenessContractTests
{
    [Fact]
    public void The_changes_tab_list_virtualizes_its_rows()
    {
        // The Changes tab can hold a hundred file rows, each carrying an edit
        // preview. It must be a virtualizing list, not an ItemsControl inside an
        // outer ScrollViewer that realized every row when the panel first showed.
        var document = GuiSource.Xml("Controls", "AgentSidePanelControl.xaml");
        var list = GuiSource.Require(document, "ChangesList");

        Assert.Equal("ListView", list.Name.LocalName);
        Assert.Equal("None", GuiSource.AttributeValue(list, "SelectionMode"));
        Assert.Contains(
            "Changes",
            GuiSource.AttributeValue(list, "ItemsSource") ?? string.Empty,
            StringComparison.Ordinal);
        Assert.Contains(
            "ChangesRowContainerStyle",
            GuiSource.AttributeValue(list, "ItemContainerStyle") ?? string.Empty,
            StringComparison.Ordinal);
        Assert.Contains(
            "OnChangeContainerContentChanging",
            GuiSource.AttributeValue(list, "ContainerContentChanging") ?? string.Empty,
            StringComparison.Ordinal);
        Assert.DoesNotContain(list.Descendants(), element =>
            element.Name.LocalName is "ItemsPanel" or "ItemsPanelTemplate");
        Assert.DoesNotContain(list.Ancestors(), ancestor => ancestor.Name.LocalName == "ScrollViewer");
    }

    [Fact]
    public void Opening_a_session_projects_edits_after_its_history_is_on_screen()
    {
        // The outgoing transcript stays visible while the next one loads. Scanning
        // it for the Changes tab there costs time proportional to the outgoing
        // session and produces rows that are immediately replaced.
        var code = GuiSource.ViewText("ChatView");
        var refresh = GuiSource.MethodBody(code, "RefreshSidePanelEdits");
        int deferred = refresh.IndexOf("IsSidePanelEditsDeferred", StringComparison.Ordinal);
        int projected = refresh.IndexOf("ChangesTabProjection.ProjectSession", StringComparison.Ordinal);
        Assert.True(deferred >= 0, "RefreshSidePanelEdits must check the open-scoped deferral.");
        Assert.True(projected > deferred, "The deferral guard must return before projecting rows.");
        Assert.DoesNotContain("_isSessionHistoryLoading", refresh, StringComparison.Ordinal);

        var open = GuiSource.MethodBody(code, "OpenSessionAsync");
        int opening = open.IndexOf("DeferSidePanelEdits();", StringComparison.Ordinal);
        int firstAwait = open.IndexOf("await _apiService.ActivateSessionAsync(", StringComparison.Ordinal);
        Assert.True(opening >= 0 && firstAwait > opening, "The deferral starts before history I/O.");

        int replaced = open.IndexOf("Messages.ReplaceAll(opened);", StringComparison.Ordinal);
        Assert.True(replaced > opening, "History replacement follows the open start.");
        int released = open.IndexOf("EndSidePanelEditsDeferral();", replaced, StringComparison.Ordinal);
        int laidOut = open.IndexOf("EndSidePanelLayoutDeferral();", released, StringComparison.Ordinal);
        int refreshed = open.IndexOf("RefreshSidePanelEdits();", laidOut, StringComparison.Ordinal);
        int postHistory = open.IndexOf("var steersTask = RestoreRetainedSteersAsync(", refreshed, StringComparison.Ordinal);
        Assert.True(released > replaced, "The committed transcript releases the edits deferral.");
        Assert.True(laidOut > released, "The incoming panel layout ends before projecting its rows.");
        Assert.True(refreshed > laidOut, "The committed transcript projects its Changes rows once.");
        Assert.True(postHistory > refreshed, "The projection must not wait for post-history reads.");
        Assert.True(
            open.IndexOf("await Task.WhenAll(steersTask, usageTask, presetTask, advisorTask);", postHistory, StringComparison.Ordinal) > postHistory,
            "The post-history reads start after the projection and settle together.");

        int settled = open.IndexOf("_isSessionHistoryLoading = false;", StringComparison.Ordinal);
        Assert.True(settled > refreshed, "Error and new-session paths settle in finally.");
        int fallbackReleased = open.IndexOf("EndSidePanelEditsDeferral();", settled, StringComparison.Ordinal);
        int fallbackLaidOut = open.IndexOf("EndSidePanelLayoutDeferral();", fallbackReleased, StringComparison.Ordinal);
        int fallbackRefreshed = open.IndexOf("RefreshSidePanelEdits();", fallbackLaidOut, StringComparison.Ordinal);
        Assert.True(fallbackReleased > settled);
        Assert.True(fallbackLaidOut > fallbackReleased);
        Assert.True(fallbackRefreshed > fallbackLaidOut, "Finally lays out before its fallback projection.");
    }

    [Fact]
    public void A_side_panel_visibility_change_does_not_lay_the_panel_out_twice()
    {
        var code = GuiSource.ViewText("ChatView");
        var state = GuiSource.MethodBody(code, "ApplySidePanelState");
        int layout = state.IndexOf("UpdateSidePanelLayout();", StringComparison.Ordinal);
        int input = state.IndexOf("ApplyInputWidth(refreshSidePanelState: false)", StringComparison.Ordinal);
        Assert.True(layout >= 0, "Applying the panel state must still lay the panel out.");
        Assert.True(input > layout, "The reserve reflow follows the single layout pass.");
        Assert.Contains(
            "if (refreshSidePanelState) UpdateSidePanelLayout();",
            GuiSource.MethodBody(code, "ApplyInputWidth"),
            StringComparison.Ordinal);
    }

    [Fact]
    public void The_changes_row_builds_its_diff_only_while_expanded()
    {
        var document = GuiSource.Xml("Controls", "AgentSidePanelControl.xaml");
        var preview = Assert.Single(
            GuiSource.Require(document, "ChangesList").Descendants(),
            element => element.Name.LocalName == "FileEditPreviewControl");
        var xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        Assert.Equal(
            "{x:Bind IsExpanded, Mode=OneWay}",
            preview.Attribute(XName.Get("Load", xaml))?.Value);
        Assert.Equal("ChangeEditPreview", preview.Attribute(XName.Get("Name", xaml))?.Value);

        var code = GuiSource.Text("Controls", "FileEditPreviewControl.cs");
        Assert.Contains(
            "if (!_isLoaded) return;",
            GuiSource.MethodBody(code, "RefreshAll"),
            StringComparison.Ordinal);
        Assert.Contains(
            "_isLoaded",
            GuiSource.MethodBody(code, "OnPreviewPropertiesChanged"),
            StringComparison.Ordinal);
    }

    [Fact]
    public void Recycled_changes_rows_reset_their_hover_state()
    {
        var document = GuiSource.Xml("Controls", "AgentSidePanelControl.xaml");
        Assert.Equal("Grid", GuiSource.Require(document, "ChangeRowSurface").Name.LocalName);

        var code = GuiSource.Text("Controls", "AgentSidePanelControl.Changes.cs");
        var recycled = GuiSource.MethodBody(code, "OnChangeContainerContentChanging");
        Assert.Contains("args.InRecycleQueue", recycled, StringComparison.Ordinal);
        Assert.Contains("row.Tag = false;", recycled, StringComparison.Ordinal);
        Assert.Contains("SetChangeRowActive(row, false);", recycled, StringComparison.Ordinal);
    }

    [Fact]
    public void Revealing_a_change_measures_the_virtualized_list_before_scrolling()
    {
        var code = GuiSource.Text("Controls", "AgentSidePanelControl.Changes.cs");
        var reveal = GuiSource.MethodBody(code, "RevealChange");
        int measured = reveal.IndexOf("ChangesList.UpdateLayout();", StringComparison.Ordinal);
        int scrolled = reveal.IndexOf(
            "ChangesList.ScrollIntoView(row, ScrollIntoViewAlignment.Leading);",
            StringComparison.Ordinal);
        Assert.True(measured >= 0 && scrolled > measured, "Measure before scrolling to the row.");
        int aligned = reveal.IndexOf("ChangesList.UpdateLayout();", scrolled, StringComparison.Ordinal);
        Assert.True(aligned > scrolled, "Realize the scrolled-to container before aligning it.");
    }

    [Fact]
    public void Background_task_rows_swap_in_one_reset()
    {
        var code = GuiSource.Text("Controls", "AgentSidePanelControl.xaml.cs");
        var render = GuiSource.MethodBody(code, "RenderTasks");
        Assert.Contains("Tasks.ReplaceAll(rows);", render, StringComparison.Ordinal);
        Assert.Contains(
            "CardTasks.ReplaceAll(SidePanelSummary.PreviewTasks(rows));",
            render,
            StringComparison.Ordinal);
        Assert.DoesNotContain("Tasks.Clear();", render, StringComparison.Ordinal);
        Assert.DoesNotContain("CardTasks.Clear();", render, StringComparison.Ordinal);
    }
}
