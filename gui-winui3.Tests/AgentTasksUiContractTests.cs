using System;
using System.Text.Json;
using Microsoft.UI.Xaml;
using RuApp.Models;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

/// <summary>
/// The side surface's background-task section: rows come from the Host's /tasks
/// command and a stop is the same command with a kill argument, so the Broker
/// stays the only execution authority and the view never talks to it directly.
/// The composer flyout was replaced by the surface by owner request.
/// </summary>
public sealed class AgentTasksUiContractTests
{
    [Fact]
    public void Tasks_panel_lists_stops_and_reads_through_the_command_route()
    {
        var document = GuiSource.Xml("Controls", "AgentSidePanelControl.xaml");
        GuiSource.Require(document, "AgentTasksList");
        Assert.DoesNotContain("AgentTasksButton", GuiSource.XamlNames(document));
        Assert.Contains("OnTaskRowClick", document.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("Content=\"Log\"", document.ToString(), StringComparison.Ordinal);

        var code = GuiSource.ViewText("ChatView");
        Assert.Contains("\"/tasks\"", code, StringComparison.Ordinal);
        Assert.Contains("\"/tasks kill \"", code, StringComparison.Ordinal);
        // Reading a task's output is the same typed command, never a second route.
        Assert.Contains("\"/tasks read \"", code, StringComparison.Ordinal);
    }

    [Fact]
    public void Task_output_projection_keeps_the_page_inside_its_reported_bounds()
    {
        var page = AgentTaskOutputProjection.Project(JsonSerializer.SerializeToElement(new
        {
            execution_id = "req-1",
            state = "exited",
            exit_code = 3,
            offset = 4,
            limit = 8,
            total_chars = 12,
            page = "abcdefgh",
            has_before = true,
            truncated = false,
        }));

        Assert.NotNull(page);
        Assert.Equal("req-1", page.ExecutionId);
        Assert.Equal(3, page.ExitCode);
        Assert.Equal(4, page.Offset);
        Assert.Equal(12, page.NextOffset);
        Assert.True(page.HasBefore);
        Assert.False(page.HasMore);
        Assert.Contains("exit 3", page.Header, StringComparison.Ordinal);
    }

    [Fact]
    public void Task_output_projection_rejects_a_payload_without_text()
    {
        Assert.Null(AgentTaskOutputProjection.Project(JsonSerializer.SerializeToElement(new { execution_id = "req-1" })));
        Assert.Null(AgentTaskOutputProjection.Project(JsonSerializer.SerializeToElement(new { page = "text" })));
        Assert.Null(AgentTaskOutputProjection.Project(null));
    }

    [Fact]
    public void The_docked_surface_keeps_its_1120_threshold_while_narrow_and_empty_chats_use_the_overlay()
    {
        // Docked layout still reserves its own space and needs a wide chat with rows:
        // the transcript, composer and approval card keep a comfortable column.
        var code = GuiSource.ViewText("ChatView");
        string canShow = GuiSource.MethodBody(code, "CanShowSidePanel");
        // Empty means no conversation rows: a notice alone does not open the surface.
        Assert.Contains("HasConversationRows", canShow, StringComparison.Ordinal);
        Assert.Contains("SidePanelMinRootWidth", canShow, StringComparison.Ordinal);
        Assert.Contains("private const double SidePanelMinRootWidth = 1120;", code, StringComparison.Ordinal);

        // Below 1120px or before the first row the surface opens as an overlay for
        // every tab once a conversation or a workspace gives it content to show.
        string overlay = GuiSource.MethodBody(code, "IsSidePanelOverlay");
        Assert.Contains("AgentSidePanelMode.Panel", overlay, StringComparison.Ordinal);
        Assert.Contains("!CanShowSidePanel()", overlay, StringComparison.Ordinal);
        Assert.Contains("HasSidePanelContent()", overlay, StringComparison.Ordinal);
        string content = GuiSource.MethodBody(code, "HasSidePanelContent");
        Assert.Contains("HasConversationRows", content, StringComparison.Ordinal);
        Assert.Contains("_agentWorkspace", content, StringComparison.Ordinal);
        Assert.Contains("_changesPanelExplicitlyOpened", content, StringComparison.Ordinal);
        string toggle = GuiSource.MethodBody(code, "ToggleSidePanel");
        Assert.Contains("HasSidePanelContent()", toggle, StringComparison.Ordinal);
        Assert.Contains("ExpandToPanel", toggle, StringComparison.Ordinal);
        Assert.Contains("ToggleVisibility", toggle, StringComparison.Ordinal);
        Assert.DoesNotContain("if (!CanShowSidePanel() && !_changesPanelExplicitlyOpened)", toggle, StringComparison.Ordinal);

        string layout = GuiSource.MethodBody(code, "UpdateSidePanelLayout");
        Assert.Contains("AgentSidePanelMode.Hidden", layout, StringComparison.Ordinal);
        Assert.Contains("_sidePanelReserveWidth", layout, StringComparison.Ordinal);
        Assert.Contains("bool canToggle = HasSidePanelContent();", layout, StringComparison.Ordinal);
        Assert.Contains("UpdateSidePanelToggleState(canToggle, !isVisible)", layout, StringComparison.Ordinal);
        Assert.Contains("string toggleLabel = isVisible ? \"Hide side panel\" : \"Show side panel\";", layout, StringComparison.Ordinal);
        Assert.Contains("SidePanel.SetOverlay(overlay)", layout, StringComparison.Ordinal);
        Assert.Contains("IsSidePanelOverlay()", GuiSource.MethodBody(code, "IsSidePanelDesiredVisible"), StringComparison.Ordinal);

        string reserve = GuiSource.MethodBody(code, "ReserveFor");
        Assert.Contains("EffectiveSidePanelReserve", reserve, StringComparison.Ordinal);
        Assert.Contains("IsSidePanelOverlay()", reserve, StringComparison.Ordinal);

        // The reserve math lives in ApplyComposerWidth, which ApplyInputWidth
        // delegates the column-following widths to.
        Assert.Contains(
            "ApplyComposerWidth",
            GuiSource.MethodBody(code, "ApplyInputWidth"),
            StringComparison.Ordinal);
        Assert.Contains(
            "_sidePanelReserveWidth",
            GuiSource.MethodBody(code, "ApplyComposerWidth"),
            StringComparison.Ordinal);
    }

    [Fact]
    public void Task_rows_only_offer_stop_while_running()
    {
        var running = new AgentTaskRow("req-1", "running", null);
        var done = new AgentTaskRow("req-2", "exited", 0);

        Assert.Equal(Visibility.Visible, running.StopVisibility);
        Assert.Equal(Visibility.Collapsed, done.StopVisibility);
        Assert.Equal("exit 0", done.DetailText);
        Assert.Contains("req-1", running.Label, StringComparison.Ordinal);
    }

    [Fact]
    public void Narrow_layout_does_not_overwrite_the_sessions_selected_panel_mode()
    {
        var code = GuiSource.ViewText("ChatView");
        Assert.DoesNotContain("CollapseToCard", GuiSource.MethodBody(code, "UpdateSidePanelLayout"), StringComparison.Ordinal);
    }
}
