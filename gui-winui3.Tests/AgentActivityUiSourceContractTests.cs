using System.Reflection;
using System.Xml.Linq;
using RuAgent.Client;
using RuAgent.Protocol.Harness;
using RuApp.Models;
using RuApp.Services;
using RuApp.Views;
using Xunit;

namespace RuApp.Tests;

/// <summary>
/// Agent activity feed and terminal panel.
///
/// The feed's contract is about which state and metadata reach the screen, so it is
/// asserted on the item model and on the template's bindings rather than on the text
/// of the code-behind. The terminal block's bound is asserted by feeding it more than
/// it may keep.
/// </summary>
public sealed class AgentActivityUiSourceContractTests
{
    [Fact]
    public void Tool_context_is_a_single_line_in_the_header_with_full_text_available()
    {
        var template = ActivityTemplate();
        var header = GuiSource.Require(template.Document!, "ActivityHeader");
        // The subject, numbers and exit code follow the verb in one tail that spans the
        // header's remaining columns; only its subject trims (ActivityRowTail).
        var tail = GuiSource.Require(template.Document!, "ActivityTail");
        Assert.Equal("ActivityRowTail", tail.Name.LocalName);
        Assert.True(GuiSource.IsDescendantOf(tail, header));
        Assert.Equal("1", GuiSource.AttributeValue(tail, "Grid.Column"));
        Assert.Equal("2", GuiSource.AttributeValue(tail, "Grid.ColumnSpan"));
        // Four columns: the verb, the flexible tail, and the trailing Auto column that
        // holds the presented-file Open action on deliverable rows.
        Assert.Equal("Auto,Auto,*,Auto", GuiSource.AttributeValue(header, "ColumnDefinitions"));
        Assert.Equal("Stretch", GuiSource.AttributeValue(header, "HorizontalAlignment"));
        foreach (var text in header.Descendants().Where(element => element.Name.LocalName == "TextBlock"
            && (Binds(element, "Detail") || Binds(element, "RowVerb") || Binds(element, "DisplayText"))))
        {
            Assert.Equal("NoWrap", GuiSource.AttributeValue(text, "TextWrapping"));
            Assert.Equal("1", GuiSource.AttributeValue(text, "MaxLines"));
            Assert.Equal("CharacterEllipsis", GuiSource.AttributeValue(text, "TextTrimming"));
            Assert.NotNull(GuiSource.AttributeValue(text, "ToolTipService.ToolTip"));
        }
    }

    [Fact]
    public void The_feed_lives_inside_the_transcript_scroll_host()
    {
        var document = GuiSource.Xml("Views", "ChatView.xaml");
        var contentGrid = GuiSource.Require(document, "ChatContentGrid");
        var list = GuiSource.Require(document, "ChatListView");

        // One scroll host, inside the transcript list, and the feed lives inside it:
        // the feed never grows a second scroller.
        Assert.True(GuiSource.IsDescendantOf(list, contentGrid));
        Assert.Equal("Auto", GuiSource.AttributeValue(list, "VerticalScrollBarVisibility"));
        Assert.Equal("Disabled", GuiSource.AttributeValue(list, "HorizontalScrollBarVisibility"));

        var feed = document.Descendants()
            .FirstOrDefault(element => GuiSource.AttributeValue(element, "AutomationId") == "AgentActivityFeed");
        Assert.True(feed is not null, "AgentActivityFeed must exist.");
        Assert.Equal("ItemsControl", feed!.Name.LocalName);
    }

    [Fact]
    public void The_assistant_template_renders_the_feed_above_its_content()
    {
        var document = GuiSource.Xml("Views", "ChatView.xaml");

        var template = document.Descendants()
            .FirstOrDefault(element => element.Attribute(GuiSource.Xaml + "Key")?.Value == "AssistantMessageTemplate");
        Assert.True(template is not null, "AssistantMessageTemplate must exist.");

        var feed = template!.Descendants()
            .FirstOrDefault(element => GuiSource.AttributeValue(element, "AutomationId") == "AgentActivityFeed");
        Assert.True(feed is not null, "AgentActivityFeed must belong to the assistant template.");

        var markdown = template.Descendants()
            .FirstOrDefault(element => element.Name.LocalName == "MarkdownBlock");
        Assert.True(markdown is not null, "The assistant template must render MarkdownBlock.");

        Assert.True(
            GuiSource.DocumentOrder(document, feed!) < GuiSource.DocumentOrder(document, markdown!),
            "Assistant content must follow the activity feed.");
    }

    [Fact]
    public void The_feed_template_binds_only_safe_state_and_metadata()
    {
        var template = ActivityTemplate();

        foreach (var state in new[] { "IsRunning", "IsCompleted", "IsFailed", "IsWaiting" })
        {
            Assert.True(Binds(template, state), $"AgentActivityTemplate must bind {state}.");
        }

        // Subject and numbers are read from the item by the tail, never from raw payload.
        Assert.Contains(template.Descendants(), element => element.Name.LocalName == "ActivityRowTail");
        Assert.Equal(5, template.Descendants().Count(element => element.Name.LocalName == "ActivityRowGlyph"));

        // The pill is words only. It used to open with a document glyph, which said
        // nothing the file name beside it did not — and it was the one mark the row
        // painted in a muted tone next to text that already reads as metadata.
        var pillIcons = template.Descendants().Where(element => element.Name.LocalName == "FontIcon");
        Assert.DoesNotContain(
            pillIcons,
            element => GuiSource.AttributeValue(element, "Glyph")?.Contains("FileIconGlyph", StringComparison.Ordinal) == true);

        // The live region is on the row root inside the template, where the state
        // actually changes.
        Assert.Contains(
            template.DescendantsAndSelf(),
            element => GuiSource.AttributeValue(element, "LiveSetting") == "Polite");
    }

    [Fact]
    public void The_feed_template_binds_bounded_detail_and_edit_preview()
    {
        var template = ActivityTemplate();

        Assert.True(Binds(template, "Detail"));

        // A thinking row has no plain header: its deliberation lives in the collapsible
        // quote block, and the tail shows plain detail only through ShowPlainDetail
        // (AgentActivityItem.RowSubject), so a long deliberation never lands on the row.
        Assert.True(Binds(template, "ShowPlainHeader"));
        Assert.True(Binds(template, "EditBeforeText"));
        Assert.True(Binds(template, "EditAfterText"));

        // The row's other detail panel: what a terminal command printed, with the command
        // repeated above it so the panel stands on its own. Folded by the same state as the
        // diff, so the template has to reach both through the row.
        Assert.True(Binds(template, "TerminalPanelText"));
        Assert.True(Binds(template, "ShowTerminalOutput"));
        Assert.True(Binds(template, "ShowRowDetailToggle"));

        // A group summary row unfolds its original read/list rows in an inset list.
        Assert.True(Binds(template, "ShowFeedGroupToggle"));
        Assert.True(Binds(template, "IsFeedGroupExpanded"));
        Assert.True(Binds(template, "ShowFeedGroupDetails"));
        Assert.True(Binds(template, "FeedGroupDetails"));
        Assert.True(Binds(template, "FeedGroupToggleLabel"));
    }

    [Fact]
    public void A_group_summary_row_opens_its_rows_with_their_original_icons()
    {
        var template = ActivityTemplate();
        var toggle = GuiSource.Require(template.Document!, "FeedGroupToggle");
        Assert.Equal("ToggleButton", toggle.Name.LocalName);
        Assert.Equal("OnActivityTogglePointerEntered", GuiSource.AttributeValue(toggle, "PointerEntered"));
        Assert.Equal("OnActivityTogglePointerExited", GuiSource.AttributeValue(toggle, "PointerExited"));
        Assert.Equal("OnActivityToggleGotFocus", GuiSource.AttributeValue(toggle, "GotFocus"));
        Assert.Equal("OnActivityToggleLostFocus", GuiSource.AttributeValue(toggle, "LostFocus"));
        Assert.Equal("{x:Bind ShowFeedGroupToggle, Mode=OneWay, Converter={StaticResource BoolToVisibilityConverter}}",
            GuiSource.AttributeValue(toggle, "Visibility"));
        Assert.Equal("{x:Bind IsFeedGroupExpanded, Mode=TwoWay}", GuiSource.AttributeValue(toggle, "IsChecked"));
        Assert.Equal("{x:Bind FeedGroupToggleLabel, Mode=OneWay}",
            GuiSource.AttributeValue(toggle, "AutomationProperties.Name"));

        var detailsHost = GuiSource.Require(template.Document!, "FeedGroupDetailsHost");
        Assert.Equal("1", GuiSource.AttributeValue(detailsHost, "Grid.Row"));
        Assert.Equal("{x:Bind ShowFeedGroupDetails, Mode=OneWay, Converter={StaticResource BoolToVisibilityConverter}}",
            GuiSource.AttributeValue(detailsHost, "Visibility"));
        Assert.Contains(detailsHost.Descendants(), element =>
            GuiSource.AttributeValue(element, "ItemsSource") == "{x:Bind FeedGroupDetails, Mode=OneWay}");
        Assert.Contains(detailsHost.Descendants(), element =>
            element.Name.LocalName == "DataTemplate"
            && element.Attribute(GuiSource.Xaml + "DataType")?.Value == "models:AgentActivityFeedGroupDetail");
        // Each opened line carries the glyph of the original activity it names.
        Assert.Contains(detailsHost.Descendants(), element =>
            element.Name.LocalName == "ActivityRowGlyph"
            && GuiSource.AttributeValue(element, "Item") == "{x:Bind Source}");
        Assert.Contains(detailsHost.Descendants(), element =>
            element.Name.LocalName == "TextBlock"
            && GuiSource.AttributeValue(element, "Text") == "{x:Bind DisplayText}");
    }

    [Fact]
    public void The_sweep_lookup_names_the_visible_header()
    {
        // The wave animation and the running-to-settled style updates target one
        // label per row shape. The mapping lives in code so it is unit-testable;
        // the names it returns are pinned to the template by the test below.
        Assert.Equal(
            "ThinkingLabel",
            ChatView.ActivityLabelElementName(
                Item(AgentActivityState.Started, kind: AgentActivityKind.Thinking, detail: "deliberation")));
        Assert.Equal(
            "EditPreviewLabel",
            ChatView.ActivityLabelElementName(
                Item(AgentActivityState.Started, kind: AgentActivityKind.Edit, detail: "@@ old ==> new")));
        Assert.Equal(
            "AgentActivityText",
            ChatView.ActivityLabelElementName(Item(AgentActivityState.Started)));

        var grouped = new List<AgentActivityItem>
        {
            Item(AgentActivityState.Completed, fileName: "a.cs", toolDisplay: "View"),
            Item(AgentActivityState.Completed, fileName: "b.cs", toolDisplay: "View"),
        };
        AgentActivityGrouper.Reconcile(grouped);
        Assert.Equal("FeedGroupLabel", ChatView.ActivityLabelElementName(grouped[0]));
    }

    [Fact]
    public void The_activity_template_names_the_labels_the_sweep_lookup_needs()
    {
        // AttachActivityItem finds the running row's label by name. It used to
        // search by grid column, which broke silently when the header was
        // restructured and every Thinking row went static with no error.
        var template = ActivityTemplate();
        foreach (var name in new[] { "AgentActivityText", "ThinkingLabel", "EditPreviewLabel", "FeedGroupLabel", "ThinkingPreviewLine" })
        {
            Assert.Contains(
                template.Descendants(),
                element => element.Name.LocalName == "TextBlock"
                    && element.Attribute(GuiSource.Xaml + "Name")?.Value == name);
        }
    }

    [Fact]
    public void The_feed_labels_do_not_outweigh_the_message()
    {
        // A SemiBold label beside the 14px regular message text read as a heading
        // above the reply - bigger than the message it describes. The feed is
        // metadata: its labels keep the ink color at the message's own size,
        // and stay regular weight so the message remains the visual focus.
        var template = ActivityTemplate();
        foreach (var name in new[] { "AgentActivityText", "ThinkingLabel", "EditPreviewLabel", "FeedGroupLabel" })
        {
            var label = template.Descendants().First(element =>
                element.Name.LocalName == "TextBlock"
                && element.Attribute(GuiSource.Xaml + "Name")?.Value == name);
            Assert.Null(GuiSource.AttributeValue(label, "FontWeight"));
        }
    }

    [Fact]
    public void The_activity_item_carries_no_raw_payload_or_reasoning()
    {
        // The row is presentation only: anything the host keeps private must have no
        // property to travel in, and model reasoning must not surface here.
        var forbidden = new[]
        {
            "TransientData", "Command", "Arguments", "Diff",
            "Stdout", "Stderr", "Reasoning", "Payload",
        };

        var properties = typeof(AgentActivityItem)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(property => property.Name)
            .ToList();

        Assert.NotEmpty(properties);
        foreach (var name in forbidden)
        {
            Assert.DoesNotContain(properties, property => property.Contains(name, StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void The_activity_row_has_no_status_icon()
    {
        // Tried and removed: the per-action glyphs did not read with the work.
        // Neither the markup nor the code may reference the icon again.
        var document = GuiSource.Xml("Views", "ChatView.xaml");
        Assert.False(GuiSource.NamedElements(document).ContainsKey("AgentActivityIcon"));

        string code = GuiSource.ViewText("ChatView");
        Assert.DoesNotContain("ApplyActivityIcon", code, StringComparison.Ordinal);
        Assert.DoesNotContain("ActionGlyph", code, StringComparison.Ordinal);
    }

    [Fact]
    public void A_failed_row_carries_no_copy_affordance()
    {
        // The row used to offer "Copy error", which copied the headline plus the
        // machine code. The headline is now the wording the row ran with and the code
        // is off the row entirely, so the button had nothing of its own left to carry.
        var document = GuiSource.Xml("Views", "ChatView.xaml");
        var template = document.Descendants().FirstOrDefault(element =>
            (string?)element.Attribute(GuiSource.Xaml + "Key") == "AgentActivityTemplate");

        Assert.NotNull(template);
        Assert.DoesNotContain(
            template!.Descendants(),
            element => (string?)element.Attribute(GuiSource.Xaml + "Name") == "CopyActivityErrorButton");

        Assert.False(GuiSource.HasMember(GuiSource.ViewText("ChatView"), "OnCopyActivityErrorClick"));
    }

    [Fact]
    public void Activity_rows_stay_visible_and_the_running_sweep_respects_os_motion()
    {
        // Replaying/recycling a visual must not replay an entrance animation.
        // Only a running label sweeps, respecting the OS animation setting.
        string code = GuiSource.ViewText("ChatView");

        string attach = GuiSource.MethodBody(code, "AttachActivityItem");
        Assert.Contains("grid.Opacity = 1", attach, StringComparison.Ordinal);
        Assert.Contains("grid.RenderTransform = null", attach, StringComparison.Ordinal);
        Assert.DoesNotContain("DoubleAnimation", attach, StringComparison.Ordinal);
        Assert.DoesNotContain("grid.Opacity = 0", attach, StringComparison.Ordinal);

        string sweep = GuiSource.MethodBody(code, "StartTextSweep");
        Assert.Contains("AnimationsEnabled", sweep, StringComparison.Ordinal);
    }

    [Fact]
    public void The_edit_preview_opens_while_unsettled_and_folds_when_done()
    {
        // A long diff must not shove the transcript while settled: open on
        // Started/Waiting, folded on Completed. The panel itself stretches the full
        // feed width, so it carries no cap to clamp a long line into.
        var document = GuiSource.Xml("Views", "ChatView.xaml");
        var preview = document.Descendants().FirstOrDefault(element =>
            element.Name.LocalName == "FileEditPreviewControl");

        Assert.NotNull(preview);
        Assert.Null(GuiSource.AttributeValue(preview!, "MaxWidth"));
        Assert.Equal("Stretch", GuiSource.AttributeValue(preview!, "HorizontalAlignment"));

        // The panel draws only while the row says so, and the row header is the
        // toggle: the fold decision is the row's, not the view's. The header shows the
        // fold whenever the row has a detail at all — a diff or a command's output.
        Assert.Equal(
            "{x:Bind ShowEditPreview, Mode=OneWay, Converter={StaticResource BoolToVisibilityConverter}}",
            GuiSource.AttributeValue(preview!, "Visibility"));

        var toggle = GuiSource.Require(document, "EditPreviewToggle");
        Assert.Equal(
            "{x:Bind IsEditPreviewExpanded, Mode=TwoWay}",
            GuiSource.AttributeValue(toggle, "IsChecked"));
        Assert.Equal(
            "{x:Bind ShowRowDetailToggle, Mode=OneWay, Converter={StaticResource BoolToVisibilityConverter}}",
            GuiSource.AttributeValue(toggle, "Visibility"));

        string code = GuiSource.ViewText("ChatView");
        Assert.False(GuiSource.HasMember(code, "ApplyEditPreviewExpanded"));
    }

    [Fact]
    public void The_edit_panel_carries_no_header_of_its_own()
    {
        // The row above the panel already names the file and counts the changes; a
        // second header inside the panel repeated them and pushed the diff down. With
        // no header there is nothing left for the panel to be told, so the properties
        // that fed it are gone rather than left dangling.
        var properties = typeof(RuApp.Controls.FileEditPreviewControl)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(property => property.Name)
            .ToList();

        Assert.DoesNotContain("FileName", properties);
        Assert.DoesNotContain("AddedCount", properties);
        Assert.DoesNotContain("RemovedCount", properties);
        Assert.DoesNotContain("IsExpanded", properties);
        Assert.Contains("BeforeText", properties);
        Assert.Contains("AfterText", properties);
    }

    [Fact]
    public void A_waiting_row_announces_assertively_and_still_carries_its_state()
    {
        // Waiting is the moment the user must not miss, and it is announced rather
        // than decorated: the live setting turns assertive for a waiting row and
        // stays polite for every other one, set from code beside the label.
        //
        // The warning pill this used to assert no longer exists, so the check moved
        // to the announcement it was standing in for. What is asserted is that the
        // state still reaches the template and that the code still raises the live
        // setting - not which element wears the class.
        var template = ActivityTemplate();
        Assert.True(Binds(template, "IsWaiting"), "AgentActivityTemplate must bind IsWaiting.");

        string code = GuiSource.ViewText("ChatView");
        string attach = GuiSource.MethodBody(code, "AttachActivityItem");
        Assert.Contains("ApplyActivityLiveSetting", attach, StringComparison.Ordinal);

        string live = GuiSource.MethodBody(code, "ApplyActivityLiveSetting");
        Assert.Contains("Assertive", live, StringComparison.Ordinal);
        Assert.Contains("IsWaiting", live, StringComparison.Ordinal);
    }

    [Fact]
    public void The_approval_panel_sits_above_the_composer_instead_of_overlapping_it()
    {
        // Owner request: the prompt sits above the composer instead of floating
        // over it. A translucent card over the input row showed the composer's
        // text box and Send/Stop button through the card. The slot is inside the
        // input container, in its free first row, so it follows the composer's
        // conversation width and the side panel's reserve.
        var document = GuiSource.Xml("Views", "ChatView.xaml");
        var panel = GuiSource.Require(document, "ApprovalPanel");
        var host = GuiSource.Require(document, "ApprovalHostGrid");
        var inputContainer = GuiSource.Require(document, "InputContainer");
        var composer = GuiSource.Require(document, "InputBorder");

        Assert.True(GuiSource.IsDescendantOf(panel, inputContainer));
        Assert.Equal(inputContainer, host.Parent);
        Assert.Equal(0, GuiSource.IntAttribute(host, "Row"));
        Assert.Equal(3, GuiSource.IntAttribute(composer, "Row"));
        Assert.True(GuiSource.IntAttribute(host, "Row") < GuiSource.IntAttribute(composer, "Row"));
        Assert.Null(GuiSource.AttributeValue(host, "ZIndex"));
        // The side panel no longer moves the slot itself: the input container
        // already carries the reserved right margin.
        Assert.DoesNotContain("ApprovalHostGrid.Margin", GuiSource.ViewText("ChatView"), StringComparison.Ordinal);
    }

    [Fact]
    public void Activity_lifecycle_flags_follow_the_wire_state()
    {
        var running = Item(AgentActivityState.Started);
        var completed = Item(AgentActivityState.Completed);
        var failed = Item(AgentActivityState.Failed);
        var waiting = Item(AgentActivityState.Waiting);

        Assert.True(running.IsRunning);
        Assert.False(running.IsCompleted);

        Assert.True(completed.IsCompleted);
        Assert.False(completed.IsRunning);

        Assert.True(failed.IsFailed);
        Assert.True(waiting.IsWaiting);

        // Every state has its own glyph, so the row reads without relying on colour.
        var glyphs = new[] { running, completed, failed, waiting }.Select(item => item.StatusGlyph).ToList();
        Assert.Equal(glyphs.Count, glyphs.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void An_interrupted_run_settles_a_running_row_instead_of_leaving_it_spinning()
    {
        var item = Item(AgentActivityState.Started);
        Assert.True(item.IsRunning);

        item.SettleInterruptedRun();

        Assert.False(item.IsRunning);
        Assert.False(item.IsCompleted);
    }

    [Fact]
    public void Detail_and_edit_preview_are_mutually_exclusive()
    {
        // A live edit row shows the before/after preview; other rows show the detail
        // line. Both at once would print the change twice.
        var edit = Item(
            AgentActivityState.Started,
            detail: "@@ using System; ==> using System.Text;",
            kind: AgentActivityKind.Edit);

        Assert.True(edit.IsEditPreview);
        Assert.True(edit.HasEditPreview);
        Assert.False(edit.HasDetail);
        Assert.Equal("using System;", edit.EditBeforeText);
        Assert.Equal("using System.Text;", edit.EditAfterText);

        var prose = Item(AgentActivityState.Completed, detail: "Considering folder scope.");
        Assert.False(prose.IsEditPreview);
        Assert.True(prose.HasDetail);

        // The marker decides the rendering, whatever the state carries it. In practice
        // only the Started frame gets a preview, but if a marker ever arrives on another
        // frame the row must render the two panes rather than print "@@ a ==> b" raw.
        var markerOnAnotherFrame = Item(
            AgentActivityState.Completed,
            detail: "@@ a ==> b",
            kind: AgentActivityKind.Edit);
        Assert.True(markerOnAnotherFrame.IsEditPreview);
        Assert.False(markerOnAnotherFrame.HasDetail);
    }

    [Fact]
    public void A_blank_detail_never_renders_an_empty_row()
    {
        Assert.False(Item(AgentActivityState.Completed, detail: "   ").HasDetail);
        Assert.False(Item(AgentActivityState.Completed, detail: null).HasDetail);
    }

    [Fact]
    public void Terminal_output_has_no_docked_panel_above_the_composer()
    {
        // Removed by owner request: streamed output belongs in the terminal row's
        // expandable detail, not in a second panel that opens over the composer.
        var chatView = GuiSource.Xml("Views", "ChatView.xaml");
        Assert.DoesNotContain(
            chatView.Descendants(),
            element => element.Name.LocalName == "TerminalPanelControl");
        Assert.DoesNotContain("TerminalPanelControl", GuiSource.ViewText("ChatView"), StringComparison.Ordinal);
    }

    [Fact]
    public void The_feed_does_not_render_a_clock()
    {
        // Removed by owner request: the wall-clock label added a second time
        // surface to read, and every live row showed a dash for it. The durable
        // log keeps the timestamps; the feed does not repeat them.
        var template = ActivityTemplate();

        Assert.False(Binds(template, "OccurredAtLabel"));
        Assert.DoesNotContain(
            "When this step happened",
            GuiSource.Text("Views", "ChatView.xaml"),
            StringComparison.Ordinal);
    }

    [Fact]
    public void The_terminal_block_offers_a_copy_of_its_own_output()
    {
        var template = ActivityTemplate();
        // The component owns its Copy button; the view receives the exact text
        // bound to that card, so a click cannot copy another activity's output.
        var card = Assert.Single(
            template.Descendants(),
            element => element.Name.LocalName == "TerminalActivityCard");
        Assert.Equal("OnCopyTerminalOutputClick", GuiSource.AttributeValue(card, "CopyRequested"));
        Assert.True(
            card.Attributes().Any(attribute =>
                attribute.Value.Contains("x:Bind TerminalPanelText", StringComparison.Ordinal)),
            "The card must carry the panel text it copies.");
        var copyButton = Assert.Single(GuiSource.Xml("Controls", "TerminalActivityCard.xaml").Descendants(),
            element => GuiSource.AttributeValue(element, "Click") == "OnCopyClick");
        Assert.Equal("Button", copyButton.Name.LocalName);
        Assert.Equal("Copy terminal command and output", GuiSource.AttributeValue(copyButton, "Name"));
    }

    [Fact]
    public void The_transcript_has_no_density_toggle()
    {
        // The feed has one density. A second one would mean the same row renders
        // two ways, and a reader who toggles it loses the detail they came back for.
        var document = GuiSource.Xml("Views", "ChatView.xaml");
        Assert.DoesNotContain(
            document.Descendants(),
            element => element.Attribute(GuiSource.Xaml + "Name")?.Value == "DensityToggleButton");

        var chrome = GuiSource.ViewText("ChatView");
        Assert.DoesNotContain("FeedDensity", chrome, StringComparison.Ordinal);
    }

    [Fact]
    public void The_thinking_preview_is_the_plain_header_line_the_feed_updates()
    {
        // A running thinking row has no fold yet, so its preview rides the plain header:
        // one named, trimmed, bounded line after the verb, invisible to the live region.
        var template = ActivityTemplate();
        var header = GuiSource.Require(template.Document!, "ActivityHeader");
        var preview = template.Descendants().FirstOrDefault(element =>
            element.Name.LocalName == "TextBlock"
            && element.Attribute(GuiSource.Xaml + "Name")?.Value == ChatView.ThinkingPreviewElementName);

        Assert.NotNull(preview);
        Assert.True(GuiSource.IsDescendantOf(preview!, header));
        Assert.DoesNotContain(preview!.Ancestors(), ancestor => ancestor.Name.LocalName == "ToggleButton");
        Assert.True(Binds(preview, "ThinkingPreview"));
        Assert.Equal("Raw", GuiSource.AttributeValue(preview, "AutomationProperties.AccessibilityView"));
        Assert.Equal("NoWrap", GuiSource.AttributeValue(preview, "TextWrapping"));
        Assert.Equal("1", GuiSource.AttributeValue(preview, "MaxLines"));
        Assert.Equal("360", GuiSource.AttributeValue(preview, "MaxWidth"));
        Assert.Equal("CharacterEllipsis", GuiSource.AttributeValue(preview, "TextTrimming"));

        // The line and its separator disappear together when the row settles.
        var separator = template.Descendants().FirstOrDefault(element =>
            element.Attribute(GuiSource.Xaml + "Name")?.Value == "ThinkingPreviewSeparator");
        Assert.NotNull(separator);
        Assert.True(Binds(separator, "HasThinkingPreview"));
        Assert.True(Binds(preview, "HasThinkingPreview"));
    }

    [Fact]
    public void The_view_receives_and_applies_the_thinking_preview()
    {
        string code = GuiSource.ViewText("ChatView");
        Assert.Contains("ReasoningPreviewReceived", code, StringComparison.Ordinal);
        Assert.Contains("ApplyThinkingPreview", code, StringComparison.Ordinal);

        var feed = GuiSource.ViewText("ChatView");
        Assert.Contains("StartTextSweep", feed, StringComparison.Ordinal);
    }

    [Fact]
    public void The_live_thinking_line_is_visual_only_in_the_turn_header()
    {
        // The header's accessible name and tooltip follow the disclosure's own chrome;
        // a line that changes every paragraph must not be re-read by a screen reader.
        var document = GuiSource.Xml("Views", "ChatView.xaml");
        var disclosure = document.Descendants()
            .FirstOrDefault(element => element.Name.LocalName == "TurnProcessDisclosure");
        Assert.NotNull(disclosure);
        Assert.True(Binds(disclosure!, "IsLiveThinkingDetail"));

        var control = GuiSource.Xml("Controls", "TurnProcessDisclosure.xaml");
        Assert.Contains("HeaderButton", GuiSource.NamedElements(control).Keys);
        string controlCode = GuiSource.Text("Controls", "TurnProcessDisclosure.xaml.cs");
        Assert.Contains("HeaderMetaIsTransient", controlCode, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.SetName", controlCode, StringComparison.Ordinal);

        // The separator is decoration beside the line; it stays out of the content view.
        var separator = ActivityTemplate().Descendants().FirstOrDefault(element =>
            element.Attribute(GuiSource.Xaml + "Name")?.Value == "ThinkingPreviewSeparator");
        Assert.NotNull(separator);
        Assert.Equal("Raw", GuiSource.AttributeValue(separator!, "AutomationProperties.AccessibilityView"));
    }

    [Fact]
    public void A_preview_whose_thinking_row_was_missed_recovers_the_row_before_applying_the_line()
    {
        var drain = GuiSource.MethodBody(GuiSource.ViewText("ChatView"), "DrainThinkingPreviews");

        // Live batches get the first chance to supply the row; a preview that still has
        // no row recovers it as a started Thinking row, drains it, then applies its line.
        Assert.Contains("FlushAgentActivities();", drain, StringComparison.Ordinal);
        Assert.Contains("AgentActivityFeedPresenter.ThinkingFromPreview(", drain, StringComparison.Ordinal);
        Assert.Contains("ApplyAgentActivity(recovered);", drain, StringComparison.Ordinal);
        Assert.DoesNotContain("EnqueueAgentActivity(recovered)", drain, StringComparison.Ordinal);
        Assert.Contains("model.IsReset", drain, StringComparison.Ordinal);
        Assert.Contains("pending.RunId", drain, StringComparison.Ordinal);
        Assert.Contains("pending.SessionId", drain, StringComparison.Ordinal);
        Assert.Contains("_agentActivityFeed.ApplyThinkingPreview(model.ActivityId, text);", drain, StringComparison.Ordinal);
        Assert.True(drain.IndexOf("ThinkingFromPreview(", StringComparison.Ordinal)
            > drain.IndexOf("FlushAgentActivities();", StringComparison.Ordinal));
    }

    [Fact]
    public void The_durable_model_step_completion_settles_its_running_thinking_row()
    {
        var feed = GuiSource.Text("Services", "AgentRunController.Feed.cs");
        var onEvent = GuiSource.MethodBody(feed, "OnEventAsync");
        Assert.Contains("model.step_completed", onEvent, StringComparison.Ordinal);
        Assert.Contains("ModelStepCompleted?.Invoke", onEvent, StringComparison.Ordinal);

        var handler = GuiSource.MethodBody(GuiSource.ViewText("ChatView"), "OnAgentModelStepCompleted");
        Assert.Contains("AgentActivityIdentity.FromSource(stepId)", handler, StringComparison.Ordinal);
        Assert.Contains("SettleThinking(", handler, StringComparison.Ordinal);
        Assert.Contains("ModelStepCompleted += OnAgentModelStepCompleted",
            GuiSource.Text("Views", "ChatView.xaml.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void Reopening_a_running_terminal_reattaches_its_live_output_row()
    {
        var feed = GuiSource.ViewText("ChatView");
        Assert.Contains("AgentActivityFeedPresenter.RunningTerminalRow(AgentActivities)",
            GuiSource.MethodBody(feed, "RestoreRunningTerminalItem"), StringComparison.Ordinal);
        Assert.Contains("RestoreRunningTerminalItem();",
            GuiSource.MethodBody(feed, "OnAgentRunAdopted"), StringComparison.Ordinal);
        Assert.Contains("_runningTerminalItem = null;",
            GuiSource.MethodBody(feed, "ClearAgentActivities"), StringComparison.Ordinal);
        Assert.Contains("_runningTerminalItem = null;",
            GuiSource.MethodBody(feed, "SuspendAgentFeedUpdates"), StringComparison.Ordinal);
    }

    private static XElement ActivityTemplate()
    {
        var template = GuiSource.Xml("Views", "ChatView.xaml").Descendants()
            .FirstOrDefault(element => element.Attribute(GuiSource.Xaml + "Key")?.Value == "AgentActivityTemplate");

        Assert.True(template is not null, "AgentActivityTemplate must exist.");
        return template!;
    }

    /// <summary>
    /// Whether the subtree binds the member. <c>{x:Bind Member, Mode=OneWay}</c>
    /// arrives as an attribute literally named <c>Bind</c>, so the markup name is
    /// not the property name and the binding has to be read from the value.
    /// </summary>
    private static bool Binds(XElement root, string member) =>
        root.DescendantsAndSelf().Any(element =>
            element.Attributes().Any(attribute =>
                attribute.Value.Contains("x:Bind " + member, StringComparison.Ordinal)));

    private static AgentActivityItem Item(
        AgentActivityState state,
        string? detail = null,
        string? toolDisplay = null,
        AgentActivityKind kind = AgentActivityKind.Analyze,
        string? fileName = "ChatView.xaml.cs") =>
        new(new AgentActivityModel(
            "act_11111111111111111111111111111111",
            kind,
            state,
            FileName: fileName,
            LineStart: 1,
            LineEnd: 2,
            Symbol: null,
            Count: null,
            Added: null,
            Removed: null,
            DurationMs: null,
            SafeCode: "succeeded",
            ToolDisplay: toolDisplay,
            DurableSequence: null,
            TransientSequence: 1,
            Detail: detail));
}
