using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace RuApp.Tests;

/// <summary>
/// The session usage panel and its home in the session row's menu: where it reads
/// from, what it is wired to, and that it is reachable. The arithmetic lives in
/// <see cref="SessionUsageSummaryTests"/>.
/// </summary>
public sealed class SessionUsagePanelUiSourceContractTests
{
    [Fact]
    public void The_row_offers_more_and_delete_on_hover()
    {
        var document = GuiSource.Xml("MainWindow.xaml");
        var more = GuiSource.Require(document, "SessionMoreButton");
        var delete = GuiSource.Require(document, "SessionDeleteButton");

        Assert.Equal("More actions", GuiSource.AttributeValue(more, "Name"));
        Assert.Equal("Delete session", GuiSource.AttributeValue(delete, "Name"));
        Assert.Equal("OnDeleteSessionClick", GuiSource.AttributeValue(delete, "Click"));

        // Hidden until the row is hovered — and hidden from hit testing with it,
        // so an invisible button can never answer a click meant for the timestamp
        // underneath.
        Assert.Equal("0", GuiSource.AttributeValue(more, "Opacity"));
        Assert.Equal("False", GuiSource.AttributeValue(more, "IsHitTestVisible"));
        Assert.Equal("0", GuiSource.AttributeValue(delete, "Opacity"));
        Assert.Equal("False", GuiSource.AttributeValue(delete, "IsHitTestVisible"));

        // The old usage hover control is gone: usage lives in the … menu now.
        var named = GuiSource.NamedElements(document);
        Assert.False(named.ContainsKey("SessionUsageButton"));

        // Delete sits beside …, not inside its flyout.
        Assert.False(GuiSource.IsDescendantOf(delete, more));

        var row = GuiSource.Require(document, "SessionTimeText").Parent!.Parent!;
        Assert.True(GuiSource.IsDescendantOf(more, row));
        Assert.True(GuiSource.IsDescendantOf(delete, row));
    }

    [Fact]
    public void Both_hover_actions_appear_and_disappear_with_the_clock()
    {
        string code = GuiSource.ViewText("MainWindow");
        string reveal = GuiSource.MethodBody(code, "SetSessionRowActionsVisible");

        Assert.Contains("SessionMoreButton", reveal, StringComparison.Ordinal);
        Assert.Contains("SessionDeleteButton", reveal, StringComparison.Ordinal);
        Assert.DoesNotContain("SessionUsageButton", reveal, StringComparison.Ordinal);
        Assert.Contains("SessionTimeText", reveal, StringComparison.Ordinal);
    }

    [Fact]
    public void Opening_the_menu_centres_a_panel_over_the_shell_and_reads_that_session()
    {
        string code = GuiSource.ViewText("MainWindow");
        string open = GuiSource.MethodBody(code, "ShowSessionUsageAsync");

        // The session comes off the element that was clicked — the hover button or the
        // row menu item — never off "the session on screen": the whole point is asking
        // about a row that may not be open.
        Assert.Contains("item.Tag", open, StringComparison.Ordinal);
        Assert.Contains("OpenSessionUsageAsync", open, StringComparison.Ordinal);

        string show = GuiSource.MethodBody(code, "OpenSessionUsageAsync");
        Assert.Contains("SessionUsageOverlay.Visibility", show, StringComparison.Ordinal);
        Assert.Contains("SessionUsagePanelControl.LoadAsync", show, StringComparison.Ordinal);
    }

    [Fact]
    public void The_centred_panel_can_be_closed_three_ways()
    {
        var document = GuiSource.Xml("MainWindow.xaml");
        string code = GuiSource.ViewText("MainWindow");

        // Backdrop, close button, and Escape: the ways out of every other modal in
        // the shell, so this one does not invent its own.
        Assert.Equal("OnSessionUsageBackdropPointerPressed",
            GuiSource.AttributeValue(GuiSource.Require(document, "SessionUsageBackdrop"), "PointerPressed"));
        Assert.Equal("OnCloseSessionUsageClick",
            GuiSource.AttributeValue(GuiSource.Require(document, "CloseSessionUsageButton"), "Click"));
        Assert.Equal("Close session usage",
            GuiSource.AttributeValue(GuiSource.Require(document, "CloseSessionUsageButton"), "Name"));
        Assert.Contains("_isSessionUsageOpen", GuiSource.MethodBody(code, "OnShellPreviewKeyDown"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("SessionUsageBackdrop")]
    [InlineData("SettingsBackdrop")]
    public void A_modal_scrim_keeps_its_translucency_on_the_brush(string backdrop)
    {
        var document = GuiSource.Xml("MainWindow.xaml");
        var element = GuiSource.Require(document, backdrop);

        // Translucency belongs to the brush: an entrance that animates opacity to 1 would
        // otherwise paint an element-level 0.75 as a solid canvas and then snap back.
        Assert.Null(GuiSource.AttributeValue(element, "Opacity"));
        Assert.Equal("{StaticResource RuModalScrimBrush}", GuiSource.AttributeValue(element, "Background"));

        var app = GuiSource.Xml("App.xaml");
        var scrim = app.Descendants()
            .Single(node => (string?)node.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml")) == "RuModalScrimBrush");
        Assert.Equal("0.75", (string?)scrim.Attribute("Opacity"));
    }

    [Fact]
    public void The_panel_states_its_headline_figures_its_split_and_its_rows()
    {
        var document = GuiSource.Xml("Controls", "SessionUsagePanel.xaml");

        GuiSource.Require(document, "SessionTitleText");
        GuiSource.Require(document, "CoverageText");
        GuiSource.Require(document, "CostValueText");
        GuiSource.Require(document, "BilledValueText");
        GuiSource.Require(document, "ContextNowRow");
        GuiSource.Require(document, "RunsToggleButton");
        GuiSource.Require(document, "ShareBarGrid");
        GuiSource.Require(document, "InputValueText");
        GuiSource.Require(document, "OutputValueText");
        GuiSource.Require(document, "CacheReadValueText");
        GuiSource.Require(document, "CacheWriteValueText");
        GuiSource.Require(document, "RowsPanel");
        GuiSource.Require(document, "EmptyText");
        GuiSource.Require(document, "CacheHitValueText");
        GuiSource.Require(document, "CacheHitNoteText");
    }

    [Fact]
    public void The_panel_carries_no_pill_and_no_nested_card()
    {
        var document = GuiSource.Xml("Controls", "SessionUsagePanel.xaml");

        // Both were measured by eye on the live panel and neither earned its place: a
        // fully rounded bar end says "on/off" where the bar carries a proportion, and
        // the figure inside a card inside a card put two outlines and two backgrounds
        // behind a single number.
        var radii = GuiSource.AttributeLocalValues(document, "CornerRadius");
        Assert.DoesNotContain(
            radii,
            value => value.Contains("AppPillCornerRadius", StringComparison.Ordinal));
        Assert.DoesNotContain(
            radii,
            value => value.Contains("AppMicroPillCornerRadius", StringComparison.Ordinal));

        // The figures sit directly on the surface, with no rules between sections.
        Assert.DoesNotContain(
            document.Descendants().SelectMany(node => node.Attributes()),
            attribute => attribute.Value.Contains("RuHairlineBrush", StringComparison.Ordinal));
        Assert.DoesNotContain(
            radii,
            value => value.Contains("AppCardCornerRadius", StringComparison.Ordinal)
                || value.Contains("AppInsetCornerRadius", StringComparison.Ordinal));
    }

    [Fact]
    public void Each_part_of_the_one_bar_is_named_in_a_legend_item()
    {
        // One bar of four segments replaced four bars; each segment's colour is repeated
        // by a square swatch in its own legend item, so the split needs no separate key.
        var document = GuiSource.Xml("Controls", "SessionUsagePanel.xaml");

        foreach (string part in new[] { "Input", "Output", "CacheRead", "CacheWrite" })
        {
            var segment = GuiSource.Require(document, part + "ShareBar");
            Assert.Same(GuiSource.Require(document, "ShareBarGrid"), segment.Parent);
            var item = GuiSource.Require(document, part + "LegendItem");
            Assert.True(GuiSource.IsDescendantOf(GuiSource.Require(document, part + "ValueText"), item));
        }
    }
    [Fact]
    public void The_split_keeps_cache_reads_and_writes_apart()
    {
        // One lumped cache figure hid the difference between a session that re-read a
        // warm cache and one that paid for fresh input, which is the whole reason the
        // split exists.
        var document = GuiSource.Xml("Controls", "SessionUsagePanel.xaml");

        var grid = GuiSource.Require(document, "ShareBarGrid");
        var columns = grid.Attribute("ColumnDefinitions")?.Value ?? string.Empty;
        Assert.Equal(4, columns.Split(',').Length);

        string code = GuiSource.Text("Controls", "SessionUsagePanel.xaml.cs");
        string split = GuiSource.MethodBody(code, "PaintSplit");
        Assert.Contains("CacheReadShare", split, StringComparison.Ordinal);
        Assert.Contains("CacheWriteShare", split, StringComparison.Ordinal);
    }

    [Fact]
    public void The_panel_shows_the_session_total_beside_the_current_window_and_folds_the_runs()
    {
        // The total is many windows (every step re-sends the context), so the panel puts
        // the open session's current window on the same screen, and says "tokens", not
        // "billed": cache reads are billed at a fraction and made the number look huge.
        string code = GuiSource.Text("Controls", "SessionUsagePanel.xaml.cs");
        Assert.Contains("ContextNowRow", GuiSource.MethodBody(code, "Render"), StringComparison.Ordinal);
        var document = GuiSource.Xml("Controls", "SessionUsagePanel.xaml");
        Assert.Contains("Tokens", GuiSource.AttributeValues(document, "Text"));
        Assert.Equal("Collapsed", GuiSource.AttributeValue(GuiSource.Require(document, "RowsPanel"), "Visibility"));
        Assert.DoesNotContain(
            GuiSource.AttributeValues(document, "Text"),
            value => value == "Billed tokens" || value == "Peak context");
    }

    [Fact]
    public void A_run_row_reports_when_it_ran_how_it_ended_and_how_long_it_took()
    {
        // All three are already on the wire. The row used to describe a run that
        // reported no usage as "no provider report", which is true of a failed run and
        // of a successful one and so says nothing about either.
        var document = GuiSource.Xml("Controls", "SessionUsagePanel.xaml");
        var columns = GuiSource.Require(document, "RunsColumnsHeader")
            .Elements()
            .Select(element => GuiSource.AttributeValue(element, "Text"));
        Assert.Equal(new[] { "Time", "Duration", "Tokens", "Speed", "Hit", "Cost" }, columns);

        string code = GuiSource.Text("Controls", "SessionUsagePanel.xaml.cs");
        string row = GuiSource.MethodBody(code, "BuildRow");
        Assert.Contains("row.Outcome", row, StringComparison.Ordinal);
        Assert.Contains("FormatDuration", row, StringComparison.Ordinal);
        Assert.Contains("CacheHitPercent", row, StringComparison.Ordinal);
        Assert.DoesNotContain("no provider report", row, StringComparison.Ordinal);
    }

    [Fact]
    public void The_panel_explains_nothing_about_itself()
    {
        // A pass of sentences about how to read the panel — a kicker, a caption per
        // figure, a note on what the meters were scaled against, a footer about request
        // counts — is what made it read as vague. Every line left has to be a
        // measurement or a state.
        var document = GuiSource.Xml("Controls", "SessionUsagePanel.xaml");
        string code = GuiSource.Text("Controls", "SessionUsagePanel.xaml.cs");

        foreach (string banned in new[]
        {
            "steps are never summed",
            "Each run costs two requests",
            "no provider report",
        })
        {
            Assert.DoesNotContain(
                GuiSource.StringLiterals(GuiSource.MethodBody(code, "Render")),
                value => value.Contains(banned, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(
                GuiSource.StringLiterals(GuiSource.MethodBody(code, "LoadAsync")),
                value => value.Contains(banned, StringComparison.OrdinalIgnoreCase));
        }

        // The kicker this lost. Checked as a shape rather than as a phrase, because a
        // phrase check also matched the diagnostic log line and told us nothing. A
        // value with no letters in it is a placeholder, not a label.
        var shouted = GuiSource.AttributeValues(document, "Text")
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Where(value => value.Any(char.IsLetter))
            .Where(value => value.All(character => !char.IsLetter(character) || char.IsUpper(character)))
            .ToList();
        Assert.True(
            shouted.Count == 0,
            "an all-caps label is the eyebrow grammar this panel dropped:\n  " + string.Join("\n  ", shouted));
    }

    [Fact]
    public void The_panel_reads_the_shared_summary_and_names_every_row()
    {
        string code = GuiSource.Text("Controls", "SessionUsagePanel.xaml.cs");

        Assert.True(GuiSource.HasMember(code, "LoadAsync"));
        Assert.Contains(
            "SessionUsagePolicy.Summarize",
            GuiSource.MethodBody(code, "Render"),
            StringComparison.Ordinal);

        // The bars are split by the shared shares, and a zero share gets no segment: a
        // sliver for a figure nobody measured would be a lie the panel cannot correct.
        string render = GuiSource.MethodBody(code, "PaintSplit");
        Assert.Contains("InputShare", render, StringComparison.Ordinal);
        Assert.Contains("OutputShare", render, StringComparison.Ordinal);
        Assert.Contains("CacheReadShare", render, StringComparison.Ordinal);
        Assert.Contains("CacheWriteShare", render, StringComparison.Ordinal);

        string split = GuiSource.MethodBody(code, "PaintSplit");
        Assert.Contains("Math.Max(0, shares[index])", split, StringComparison.Ordinal);

        string row = GuiSource.MethodBody(code, "BuildRow");
        Assert.Contains("AutomationProperties.SetName", row, StringComparison.Ordinal);
    }

    [Fact]
    public void The_card_is_not_pinned_to_a_height_its_content_cannot_fill()
    {
        string code = GuiSource.ViewText("MainWindow");
        string size = GuiSource.MethodBody(code, "ApplySessionUsageCardSize");

        // A fixed Height here wins over the panel's own layout: the panel sizes itself
        // to its rows, and the slack the fixed height added rendered as a band of bare
        // card surface below the footer, which reads as a fault rather than as space.
        // Capping MaxHeight is what keeps the card inside the window.
        Assert.DoesNotContain("SessionUsageCard.Height", size, StringComparison.Ordinal);
        Assert.Contains("SessionUsageCard.MaxHeight", size, StringComparison.Ordinal);
    }

    [Fact]
    public void A_failed_read_says_so_instead_of_showing_zeroes()
    {
        string code = GuiSource.Text("Controls", "SessionUsagePanel.xaml.cs");
        string render = GuiSource.MethodBody(code, "Render");

        Assert.Contains("unavailable", render, StringComparison.Ordinal);
    }

    [Fact]
    public void A_superseded_read_never_paints_over_the_new_session()
    {
        string code = GuiSource.Text("Controls", "SessionUsagePanel.xaml.cs");
        string load = GuiSource.MethodBody(code, "LoadAsync");

        Assert.Contains("_loadGeneration", load, StringComparison.Ordinal);
        Assert.Contains("token", load, StringComparison.Ordinal);
        Assert.DoesNotContain("CancellationToken.None", load, StringComparison.Ordinal);
    }

    [Fact]
    public void The_read_is_bounded_and_skips_runs_that_cannot_have_reported()
    {
        string history = GuiSource.Text("Services", "ApiService.AgentHistory.cs");

        Assert.True(GuiSource.HasMember(history, "ListSessionUsageAsync"));
        string read = GuiSource.MethodBody(history, "ListSessionUsageAsync");
        Assert.Contains("SessionUsagePolicy.MaxReportedRuns", read, StringComparison.Ordinal);
        // Running and parked runs can have paid steps; only never-started states are skipped.
        Assert.Contains("run.IsTerminal", read, StringComparison.Ordinal);
        Assert.Contains("waiting_workspace_trust", read, StringComparison.Ordinal);
    }
}
