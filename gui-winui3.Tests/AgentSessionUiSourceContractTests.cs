using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using RuApp.Services;
using Xunit;

using RuAgent.Protocol.Harness;
namespace RuApp.Tests;

/// <summary>
/// Composer and transcript layout, plus the session-scoped agent state the composer
/// drives.
///
/// Layout is asserted on the element tree — which control sits in which column and
/// inside which container — so moving or renaming markup is caught by structure
/// rather than by the order substrings happen to appear in the file.
/// </summary>
public sealed class AgentSessionUiSourceContractTests
{
    [Fact]
    public void RuApp_does_not_reference_server_harness_core()
    {
        var project = GuiSource.Xml("RuApp.csproj");
        var references = project.Descendants("ProjectReference")
            .Select(reference => (string?)reference.Attribute("Include"))
            .Where(include => include is not null);

        Assert.DoesNotContain(references, include =>
            include!.Contains("RuAgent.Harness.Core", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Beginning_reply_does_not_reset_a_trust_prompt_owned_by_the_accepted_run()
    {
        var reply = GuiSource.MethodBody(GuiSource.ViewText("ChatView"), "BeginAgentReply");
        Assert.DoesNotContain("_workspaceTrustDialogRunId =", reply, StringComparison.Ordinal);
        Assert.DoesNotContain("_workspaceTrustDialogController =", reply, StringComparison.Ordinal);
    }

    /// <summary>Names of surfaces removed with the Agent-mode selector and the chat transport.</summary>
    private static readonly string[] RetiredXamlNames =
    [
        "AgentModeButton", "AgentModeIcon", "AgentModeLabel",
        "AgentModeFlyout", "AgentModeChatOption", "AgentModeAgentOption",
        "AgentSettingsButton", "AgentSettingsFlyout", "AgentWorkspaceBox",
    ];

    [Fact]
    public void The_composer_carries_no_agent_mode_selector()
    {
        var document = GuiSource.Xml("Views", "ChatView.xaml");
        var named = GuiSource.NamedElements(document);

        // The retired mode chip was a permanently collapsed label, never a selector:
        // the Agent surface is chosen in Settings, so no mode element may come back.
        foreach (var retired in RetiredXamlNames)
        {
            Assert.False(named.ContainsKey(retired), $"{retired} was retired and must not return.");
        }

        // The composer carries no permission control or notice: the preset lives in
        // Settings, and the conversation header reports it (ChatHeaderTests).
        Assert.False(named.ContainsKey("AgentPresetBox"), "AgentPresetBox was retired from the composer.");
        Assert.False(named.ContainsKey("FullAccessIndicator"), "The composer's Full Access notice moved to the header.");

        Assert.DoesNotContain(
            GuiSource.ClickHandlers(document),
            handler => handler.StartsWith("OnAgentMode", StringComparison.Ordinal));
    }

    [Fact]
    public void Attachment_leads_the_composer_row()
    {
        var document = GuiSource.Xml("Views", "ChatView.xaml");

        var attach = GuiSource.Require(document, "AttachImageButton");
        var composerRow = attach.Parent;
        Assert.NotNull(composerRow);
        var row = composerRow!;
        Assert.Equal("Grid", row.Name.LocalName);

        // The attachment control is the leading direct child of the composer row.
        Assert.Same(row, attach.Parent);
        Assert.Equal(0, GuiSource.IntAttribute(attach, "Column", -1));

        // Skills live on the Customize page, not in the composer.
        Assert.DoesNotContain(document.Descendants(), element => (string?)element.Attribute(GuiSource.Xaml + "Name") == "SkillsButton");

        // The model picker follows it, then the send control, inside the same row.
        var model = GuiSource.Require(document, "ChatModelButton");
        var send = GuiSource.Require(document, "SendButton");
        Assert.True(GuiSource.IsDescendantOf(model, row), "The model picker must live in the composer row.");
        Assert.True(GuiSource.IsDescendantOf(send, row), "The send control must live in the composer row.");
        Assert.True(
            GuiSource.DocumentOrder(document, attach) < GuiSource.DocumentOrder(document, model),
            "The attachment button must precede the model picker.");
        Assert.True(
            GuiSource.DocumentOrder(document, model) < GuiSource.DocumentOrder(document, send),
            "The model picker must precede send.");

        // The interactive composer controls stay announceable. The send face
        // resolves through AgentComposerPresentation so the markup and the runtime
        // assignment cannot hold two copies of the same word.
        Assert.Equal("SendButton", GuiSource.AttributeValue(send, "AutomationId"));
        Assert.Equal("{x:Bind SendFaceName}", GuiSource.AttributeValue(send, "Name"));
        Assert.Equal("{x:Bind SendFaceGlyph}", GuiSource.AttributeValue(GuiSource.Require(document, "SendButtonIcon"), "Glyph"));

        Assert.Equal("AttachImageButton", GuiSource.AttributeValue(attach, "AutomationId"));

        // Model + reasoning share one toolbar style (the pill-well experiment
        // looked muddy on dark surfaces and was reverted).
        var reasoning = GuiSource.Require(document, "ChatReasoningButton");
        Assert.Equal("{StaticResource RuToolbarButtonStyle}", GuiSource.AttributeValue(model, "Style"));
        Assert.Equal("{StaticResource RuToolbarButtonStyle}", GuiSource.AttributeValue(reasoning, "Style"));

        // The markup binds the send face to the shared vocabulary, and the runtime
        // assignment in UpdateSendButtonMode reads the same vocabulary: the two faces
        // carry no literal glyph or announced name of their own. ChatView cannot be
        // constructed here — it needs the XAML runtime — so the invariant is read off
        // the method that does the assigning.
        var code = GuiSource.ViewText("ChatView");
        var literals = GuiSource.StringLiterals(GuiSource.MethodBody(code, "UpdateSendButtonMode"));

        Assert.DoesNotContain(
            literals,
            literal => literal.Length == 1 && literal[0] >= '\uE000' && literal[0] <= '\uF8FF');
        Assert.DoesNotContain("Send message", literals);
        Assert.DoesNotContain("Stop Coding Agent", literals);
    }

    [Fact]
    public void The_transcript_keeps_a_full_width_scroll_host_and_a_centered_reading_column()
    {
        var document = GuiSource.Xml("Views", "ChatView.xaml");

        var readingColumn = GuiSource.Require(document, "ReadingColumn");
        var inputContainer = GuiSource.Require(document, "InputContainer");
        var contentGrid = GuiSource.Require(document, "ChatContentGrid");
        var list = GuiSource.Require(document, "ChatListView");

        // The composer sits outside the reading column so it is never scrolled away.
        Assert.False(GuiSource.IsDescendantOf(inputContainer, readingColumn));

        // The scrolling host lives inside the reading column, with the list inside it.
        Assert.True(GuiSource.IsDescendantOf(contentGrid, readingColumn));
        Assert.True(GuiSource.IsDescendantOf(list, contentGrid));

        // The column spans the window; the scroll host stretches full-width so its
        // scrollbar docks at the window edge, while each message row carries a
        // code-sized MessageColumn (min 820, viewport) that centers itself —
        // centred at wide sizes without pinning at narrow ones.
        Assert.Equal("Stretch", GuiSource.AttributeValue(readingColumn, "HorizontalAlignment"));
        Assert.Equal("Stretch", GuiSource.AttributeValue(contentGrid, "HorizontalAlignment"));

        foreach (var key in new[] { "UserMessageTemplate", "AssistantMessageTemplate" })
        {
            var template = document.Descendants()
                .First(element => element.Attribute(GuiSource.Xaml + "Key")?.Value == key);
            var root = template.Elements().First();
            Assert.Equal("Stretch", GuiSource.AttributeValue(root, "HorizontalAlignment"));
            Assert.Null(GuiSource.AttributeValue(root, "MaxWidth"));

            var column = template.Descendants()
                .First(element => element.Attribute(GuiSource.Xaml + "Name")?.Value == "MessageColumn");
            Assert.Equal("Center", GuiSource.AttributeValue(column, "HorizontalAlignment"));
            Assert.Equal("OnMessageColumnLoaded", GuiSource.AttributeValue(column, "Loaded"));
        }

        // The runtime sizes realized columns on load and on every resize, so a
        // pooled container never keeps a stale width.
        var code = GuiSource.ViewText("ChatView");
        Assert.Contains(
            "LayoutRealizedMessageColumns",
            GuiSource.MethodBody(code, "ApplyInputWidth"),
            StringComparison.Ordinal);
        Assert.NotNull(typeof(RuApp.Views.ChatView).GetMethod(
            "OnMessageColumnLoaded",
            BindingFlags.Instance | BindingFlags.NonPublic));

        // A fresh row must already be at final width on its first frame: Loaded
        // fires after the row measured itself against its content, so sizing
        // only there flashes new rows narrow before they jump wide.
        Assert.Contains(
            "ChatListView.ContainerContentChanging += OnChatContainerContentChanging",
            code,
            StringComparison.Ordinal);
        Assert.Contains(
            "LayoutMessageColumn",
            GuiSource.MethodBody(code, "OnChatContainerContentChanging"),
            StringComparison.Ordinal);
        Assert.Equal("Auto", GuiSource.AttributeValue(list, "VerticalScrollBarVisibility"));
        Assert.Equal("Disabled", GuiSource.AttributeValue(list, "HorizontalScrollBarVisibility"));

        // The scrollbar is themed through resources declared in the list's scope.
        // Keys live in the x: namespace, which AttributeValue deliberately skips, so
        // they are read directly here.
        var keys = list.Descendants()
            .Select(element => element.Attribute(GuiSource.Xaml + "Key")?.Value)
            .Where(key => key is not null)
            .ToList();
        Assert.Contains("ScrollBarThumbFill", keys);
        Assert.Contains("ScrollBarSize", keys);
    }

    [Fact]
    public void Only_the_content_surface_is_width_managed_at_runtime()
    {
        // The reading column is a layout constant; the runtime resize path owns the
        // content grid and the list, which is what makes a narrow window usable.
        var view = typeof(RuApp.Views.ChatView);
        var applyInputWidth = view.GetMethod(
            "ApplyInputWidth",
            BindingFlags.Instance | BindingFlags.NonPublic);

        Assert.NotNull(applyInputWidth);

        // No retired mode or transport members survive on the type.
        var members = view
            .GetMembers(BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
            .Select(member => member.Name)
            .ToList();

        foreach (var retired in new[]
                 {
                     "SetAgentMode", "OnAgentModeButtonClick", "OnAgentModeOptionClick",
                     "UpdateAgentComposerVisuals",
                     "ChatWebSocketClient", "ChatTurnPresenter", "OnWsFrameReceived",
                     "OnAgentTrustApproveClick", "OnAgentTrustDenyClick",
                 })
        {
            Assert.DoesNotContain(members, member => member.Contains(retired, StringComparison.Ordinal));
        }

        Assert.Contains("SendAgentTurnAsync", members);
        Assert.Contains("ResetAgentState", members);
        Assert.Contains("AbandonActiveAgentReply", members);
    }

    [Fact]
    public void Sidebar_groups_sessions_under_workspace_headers()
    {
        var document = GuiSource.Xml("MainWindow.xaml");

        var header = GuiSource.Require(document, "WorkspaceHeader");
        Assert.Equal("{x:Bind Label}", GuiSource.AttributeValue(header, "Text"));

        foreach (var name in new[] { "WorkspaceNewButton" })
        {
            Assert.Contains(name, GuiSource.NamedElements(document).Keys);
        }

        var addButton = GuiSource.Require(document, "WorkspaceNewButton");
        Assert.Equal("OnWorkspaceAddClick", GuiSource.AttributeValue(addButton, "Click"));
        Assert.DoesNotContain(
            GuiSource.NamedElements(document).Keys,
            name => string.Equals(name, "WorkspaceAddButton", StringComparison.Ordinal));

        var groupTemplate = document.Descendants()
            .First(element => element.Attribute(GuiSource.Xaml + "Key")?.Value == "WorkspaceGroupTemplate");
        var groupRow = groupTemplate.Elements().Single();
        Assert.Equal("Grid", groupRow.Name.LocalName);
        Assert.Null(GuiSource.AttributeValue(groupRow, "ColumnDefinitions"));
        Assert.Null(GuiSource.AttributeValue(groupRow, "Margin"));
        Assert.Equal("SidebarRow_PointerEntered", GuiSource.AttributeValue(groupRow, "PointerEntered"));
        Assert.Equal("SidebarRow_PointerExited", GuiSource.AttributeValue(groupRow, "PointerExited"));
        Assert.Equal("SidebarRow_GotFocus", GuiSource.AttributeValue(groupRow, "GotFocus"));
        Assert.Equal("SidebarRow_LostFocus", GuiSource.AttributeValue(groupRow, "LostFocus"));
        var toggle = groupTemplate.Descendants()
            .First(element => element.Attribute(GuiSource.Xaml + "Name")?.Value == "WorkspaceGroupToggle");
        Assert.Equal("Button", toggle.Name.LocalName);
        Assert.Equal("OnWorkspaceGroupClick", GuiSource.AttributeValue(toggle, "Click"));
        Assert.Contains("IsExpanded", GuiSource.AttributeValue(toggle, "CommandParameter"));
        Assert.Null(GuiSource.AttributeValue(toggle, "PointerEntered"));
        Assert.Null(GuiSource.AttributeValue(toggle, "PointerExited"));
        Assert.Equal("{StaticResource WorkspaceRowButtonStyle}", GuiSource.AttributeValue(toggle, "Style"));
        Assert.Equal("10,0,6,0", GuiSource.AttributeValue(toggle, "Padding"));
        Assert.Equal("Stretch", GuiSource.AttributeValue(toggle, "VerticalAlignment"));
        Assert.Null(GuiSource.AttributeValue(toggle, "Margin"));
        Assert.Null(GuiSource.AttributeValue(toggle, "Column"));

        // One hover frame only: the row button paints nothing itself, so the
        // ListViewItem container owns the single rounded hover fill. A default
        // Button template would add its own square PointerOver fill on top.
        var rowStyle = document.Descendants()
            .First(element => element.Attribute(GuiSource.Xaml + "Key")?.Value == "WorkspaceRowButtonStyle");
        var rowTemplate = rowStyle.Descendants()
            .First(element => element.Name.LocalName == "ControlTemplate");
        Assert.DoesNotContain(
            rowTemplate.Descendants().Where(element => element.Name.LocalName == "Setter"),
            setter => (GuiSource.AttributeValue(setter, "Target") ?? string.Empty)
                .Contains("Background", StringComparison.Ordinal));
        Assert.DoesNotContain(
            rowTemplate.Descendants().Where(element => element.Name.LocalName == "VisualState"),
            state => string.Equals(
                GuiSource.AttributeValue(state, "Name"),
                "PointerOver",
                StringComparison.Ordinal));
        Assert.DoesNotContain(
            GuiSource.NamedElements(document).Keys,
            name => string.Equals(name, "WorkspaceGroupCount", StringComparison.Ordinal));

        var groupAdd = groupTemplate.Descendants()
            .First(element => element.Attribute(GuiSource.Xaml + "Name")?.Value == "WorkspaceGroupAddButton");
        Assert.Equal("Button", groupAdd.Name.LocalName);
        Assert.Equal("OnWorkspaceGroupAddClick", GuiSource.AttributeValue(groupAdd, "Click"));
        Assert.Equal("{StaticResource WorkspaceAddButtonStyle}", GuiSource.AttributeValue(groupAdd, "Style"));
        Assert.Equal("Right", GuiSource.AttributeValue(groupAdd, "HorizontalAlignment"));
        Assert.Equal("0,0,6,0", GuiSource.AttributeValue(groupAdd, "Margin"));
        Assert.Null(GuiSource.AttributeValue(groupAdd, "Column"));
        Assert.Equal("28", GuiSource.AttributeValue(groupAdd, "Width"));
        Assert.Equal("28", GuiSource.AttributeValue(groupAdd, "Height"));

        // One confirmed workspace deletion owns both chat deletion and unpinning.
        var deleteItem = Assert.Single(groupTemplate.Descendants(),
            element => element.Name.LocalName == "MenuFlyoutItem");
        Assert.Equal("{x:Bind DeleteWorkspaceText}", GuiSource.AttributeValue(deleteItem, "Text"));
        Assert.Equal("OnWorkspaceDeleteClick", GuiSource.AttributeValue(deleteItem, "Click"));

        // The plus never paints a frame: every state keeps a transparent root
        // and hover only lights the glyph up.
        var addStyle = document.Descendants()
            .First(element => element.Attribute(GuiSource.Xaml + "Key")?.Value == "WorkspaceAddButtonStyle");
        var pointerOver = addStyle.Descendants()
            .First(element => element.Name.LocalName == "VisualState"
                && element.Attribute(GuiSource.Xaml + "Name")?.Value == "PointerOver");
        var setters = pointerOver.Descendants()
            .Where(element => element.Name.LocalName == "Setter")
            .ToList();
        Assert.Contains(setters, setter =>
            GuiSource.AttributeValue(setter, "Target") == "Root.Background"
            && GuiSource.AttributeValue(setter, "Value") == "Transparent");
        Assert.Contains(setters, setter =>
            GuiSource.AttributeValue(setter, "Target") == "Glyph.Foreground");

        // The add button stays invisible and out of hit testing until the row is
        // hovered or focused; the chevron replaces the leading icon in place.
        Assert.Equal("0", GuiSource.AttributeValue(groupAdd, "Opacity"));
        Assert.Equal("False", GuiSource.AttributeValue(groupAdd, "IsHitTestVisible"));
        var chevron = groupTemplate.Descendants()
            .First(element => element.Attribute(GuiSource.Xaml + "Name")?.Value == "WorkspaceGroupChevron");
        var groupIcon = groupTemplate.Descendants()
            .First(element => element.Attribute(GuiSource.Xaml + "Name")?.Value == "WorkspaceGroupIcon");
        Assert.Equal("0", GuiSource.AttributeValue(chevron, "Opacity"));
        Assert.Same(chevron.Parent, groupIcon.Parent);

        // No zoom on hover: the style carries no Scale setters at all.
        Assert.DoesNotContain(
            addStyle.Descendants().Where(element => element.Name.LocalName == "Setter"),
            setter => (GuiSource.AttributeValue(setter, "Target") ?? string.Empty)
                .StartsWith("Scale.", StringComparison.Ordinal));

        // The footer status notice is gone from the sidebar.
        Assert.Equal(
            "Collapsed",
            GuiSource.AttributeValue(GuiSource.Require(document, "ShellStatusRow"), "Visibility"));

        // One frame only: the container carries no padding so each row's own
        // control paints full-bleed; the session root keeps the old 10,4 inset.
        var sessionTemplate = document.Descendants()
            .First(element => element.Attribute(GuiSource.Xaml + "Key")?.Value == "WorkspaceSessionTemplate");
        Assert.Equal("10,4", GuiSource.AttributeValue(sessionTemplate.Elements().First(), "Padding"));
        var containerStyle = document.Descendants()
            .First(element => element.Attribute(GuiSource.Xaml + "Key")?.Value == "SidebarSessionContainerStyle");
        var paddingSetter = containerStyle.Descendants()
            .First(element => element.Name.LocalName == "Setter"
                && GuiSource.AttributeValue(element, "Property") == "Padding");
        Assert.Equal("0", GuiSource.AttributeValue(paddingSetter, "Value"));
        foreach (var removed in new[] { "WorkspaceSearchButton", "WorkspaceFilterButton", "WorkspaceSearchBox", "WorkspaceSearchCount" })
            Assert.DoesNotContain(removed, GuiSource.NamedElements(document).Keys);

        Assert.Contains("SessionTimeText", GuiSource.NamedElements(document).Keys);
        var timeText = GuiSource.NamedElements(document)["SessionTimeText"];
        Assert.Contains("DisplayTime", GuiSource.AttributeValue(timeText, "Text"));

    }

    [Fact]
    public void Sidebar_row_chevrons_overlay_the_leading_icon_and_add_buttons_stay_hidden_until_hover_or_focus()
    {
        var document = GuiSource.Xml("MainWindow.xaml");
        var groupTemplate = document.Descendants()
            .First(element => element.Attribute(GuiSource.Xaml + "Key")?.Value == "WorkspaceGroupTemplate");
        var recentsTemplate = document.Descendants()
            .First(element => element.Attribute(GuiSource.Xaml + "Key")?.Value == "SidebarRecentsTemplate");
        var cliTemplate = document.Descendants()
            .First(element => element.Attribute(GuiSource.Xaml + "Key")?.Value == "SidebarCliTemplate");

        // The toggle button is full-bleed so every pixel of the row expands/collapses
        // it; the 10px/6px inset lives in its padding instead of a dead outer margin.
        foreach (var template in new[] { groupTemplate, recentsTemplate })
        {
            var row = template.Elements().Single();
            Assert.Equal("Grid", row.Name.LocalName);
            Assert.Null(GuiSource.AttributeValue(row, "ColumnDefinitions"));
            Assert.Null(GuiSource.AttributeValue(row, "ColumnSpacing"));
            Assert.Null(GuiSource.AttributeValue(row, "Margin"));
            Assert.Equal("34", GuiSource.AttributeValue(row, "MinHeight"));
            Assert.Equal("SidebarRow_PointerEntered", GuiSource.AttributeValue(row, "PointerEntered"));
            Assert.Equal("SidebarRow_PointerExited", GuiSource.AttributeValue(row, "PointerExited"));
            Assert.Equal("SidebarRow_GotFocus", GuiSource.AttributeValue(row, "GotFocus"));
            Assert.Equal("SidebarRow_LostFocus", GuiSource.AttributeValue(row, "LostFocus"));
            var toggle = row.Elements().First(element => element.Name.LocalName == "Button"
                && GuiSource.AttributeValue(element, "Style") == "{StaticResource WorkspaceRowButtonStyle}");
            Assert.Equal("10,0,6,0", GuiSource.AttributeValue(toggle, "Padding"));
            Assert.Equal("Stretch", GuiSource.AttributeValue(toggle, "VerticalAlignment"));
            Assert.Null(GuiSource.AttributeValue(toggle, "Margin"));
            Assert.Null(GuiSource.AttributeValue(toggle, "Column"));
        }

        var cliRow = cliTemplate.Elements().Single();
        Assert.Equal("Grid", cliRow.Name.LocalName);
        Assert.Null(GuiSource.AttributeValue(cliRow, "Margin"));
        Assert.Equal("34", GuiSource.AttributeValue(cliRow, "MinHeight"));
        Assert.Equal("SidebarRow_PointerEntered", GuiSource.AttributeValue(cliRow, "PointerEntered"));
        Assert.Equal("SidebarRow_PointerExited", GuiSource.AttributeValue(cliRow, "PointerExited"));
        Assert.Equal("SidebarRow_GotFocus", GuiSource.AttributeValue(cliRow, "GotFocus"));
        Assert.Equal("SidebarRow_LostFocus", GuiSource.AttributeValue(cliRow, "LostFocus"));
        Assert.Null(GuiSource.AttributeValue(cliRow, "ColumnDefinitions"));
        Assert.DoesNotContain("CliChevronSpacer", GuiSource.NamedElements(document).Keys);
        var cliToggle = cliRow.Elements().Single(element => element.Name.LocalName == "Button");
        Assert.Equal("10,0,6,0", GuiSource.AttributeValue(cliToggle, "Padding"));
        Assert.Equal("Stretch", GuiSource.AttributeValue(cliToggle, "VerticalAlignment"));
        Assert.Null(GuiSource.AttributeValue(cliToggle, "Margin"));

        var groupAdd = GuiSource.Require(document, "WorkspaceGroupAddButton");
        var recentsAdd = GuiSource.Require(document, "RecentsAddButton");
        foreach (var add in new[] { groupAdd, recentsAdd })
        {
            Assert.Equal("Right", GuiSource.AttributeValue(add, "HorizontalAlignment"));
            Assert.Equal("0,0,6,0", GuiSource.AttributeValue(add, "Margin"));
            Assert.Null(GuiSource.AttributeValue(add, "Column"));
            Assert.Equal("28", GuiSource.AttributeValue(add, "Width"));
            Assert.Equal("28", GuiSource.AttributeValue(add, "Height"));
        }

        // Every leading icon and its disclosure chevron share one 14x14 overlay cell
        // at the left of the row, so the chevron appears in the icon's place on hover.
        foreach (var (iconName, chevronName) in new[]
                 {
                     ("WorkspaceGroupIcon", "WorkspaceGroupChevron"),
                     ("RecentsIcon", "RecentsChevron"),
                     ("CliIcon", "CliChevron"),
                 })
        {
            var icon = GuiSource.Require(document, iconName);
            var chevron = GuiSource.Require(document, chevronName);
            Assert.Null(GuiSource.AttributeValue(icon, "Column"));
            Assert.Null(GuiSource.AttributeValue(chevron, "Column"));
            Assert.Same(icon.Parent, chevron.Parent);
            var overlay = chevron.Parent!;
            Assert.Equal("Grid", overlay.Name.LocalName);
            Assert.Equal("0", GuiSource.AttributeValue(overlay, "Column"));
            Assert.Equal("14", GuiSource.AttributeValue(overlay, "Width"));
            Assert.Equal("14", GuiSource.AttributeValue(overlay, "Height"));
            Assert.Equal("False", GuiSource.AttributeValue(overlay, "IsHitTestVisible"));
            Assert.Equal("Auto,*", GuiSource.AttributeValue(overlay.Parent!, "ColumnDefinitions"));
            Assert.Equal("8", GuiSource.AttributeValue(overlay.Parent!, "ColumnSpacing"));
            Assert.Equal(iconName == "CliIcon" ? null : "0,0,40,0", GuiSource.AttributeValue(overlay.Parent!, "Margin"));
            Assert.Null(GuiSource.AttributeValue(icon, "Opacity"));
            Assert.Equal("0", GuiSource.AttributeValue(chevron, "Opacity"));
            Assert.True(GuiSource.DocumentOrder(document, icon) < GuiSource.DocumentOrder(document, chevron));
        }

        // Workspace groups and Recents hide their trailing + at rest; the Workspaces
        // heading keeps its add button visible and is not a hover row.
        foreach (var button in new[] { groupAdd, recentsAdd })
        {
            Assert.Equal("0", GuiSource.AttributeValue(button, "Opacity"));
            Assert.Equal("False", GuiSource.AttributeValue(button, "IsHitTestVisible"));
        }
        var workspaceAdd = GuiSource.Require(document, "WorkspaceNewButton");
        Assert.Null(GuiSource.AttributeValue(workspaceAdd, "Opacity"));
        Assert.Null(GuiSource.AttributeValue(workspaceAdd, "IsHitTestVisible"));
        var workspacesTemplate = document.Descendants()
            .First(element => element.Attribute(GuiSource.Xaml + "Key")?.Value == "SidebarWorkspacesTemplate");
        var headerRow = workspacesTemplate.Elements().Single();
        Assert.Equal("10,0,6,0", GuiSource.AttributeValue(headerRow, "Margin"));
        Assert.Null(GuiSource.AttributeValue(headerRow, "PointerEntered"));
        Assert.Null(GuiSource.AttributeValue(headerRow, "GotFocus"));

        var code = GuiSource.ViewText("MainWindow");
        var enter = GuiSource.MethodBody(code, "SidebarRow_PointerEntered");
        Assert.Contains("PointerInside = true", enter, StringComparison.Ordinal);
        Assert.Contains("UpdateSidebarRowActions", enter, StringComparison.Ordinal);
        var exit = GuiSource.MethodBody(code, "SidebarRow_PointerExited");
        Assert.Contains("PointerInside = false", exit, StringComparison.Ordinal);
        var update = GuiSource.MethodBody(code, "UpdateSidebarRowActions");
        Assert.Contains("PointerInside", update, StringComparison.Ordinal);
        Assert.Contains("FocusManager.GetFocusedElement", update, StringComparison.Ordinal);
        Assert.Contains("SetSidebarRowActionsVisible", update, StringComparison.Ordinal);
        var reveal = GuiSource.MethodBody(code, "SetSidebarRowActionsVisible");
        foreach (var name in new[]
                 {
                     "WorkspaceGroupAddButton", "RecentsAddButton",
                     "WorkspaceGroupIcon", "RecentsIcon", "CliIcon",
                     "WorkspaceGroupChevron", "RecentsChevron", "CliChevron",
                 })
        {
            Assert.Contains(name, reveal, StringComparison.Ordinal);
        }
        Assert.DoesNotContain("WorkspaceNewButton", reveal, StringComparison.Ordinal);
        Assert.Contains("UiMotion.FadeOpacity(icon, visible ? 0.0 : 1.0)", reveal, StringComparison.Ordinal);
        Assert.Contains("UiMotion.FadeOpacity(chevron, visible ? 1.0 : 0.0)", reveal, StringComparison.Ordinal);
        Assert.Contains("button.IsHitTestVisible = visible", reveal, StringComparison.Ordinal);
        Assert.DoesNotContain("SetWorkspaceGroupChromeVisible", code, StringComparison.Ordinal);
        Assert.DoesNotContain("WorkspaceGroupToggle_PointerEntered", code, StringComparison.Ordinal);
    }

    [Fact]
    public void Sidebar_is_rendered_before_backend_start_and_empty_unchanged_polls_can_repair_it()
    {
        // Startup ordering is an ownership boundary: the shell owns initial chrome,
        // while session polling may repair the projection later.
        // The order itself (root published, then the Host started) is behavior:
        // ShellViewModelTests.The_project_root_is_published_before_the_host_starts.
        // Here: the window starts the Host only through the shell, and the shell's
        // root notification is what renders the sidebar chrome.
        var code = GuiSource.ViewText("MainWindow");
        var startup = GuiSource.MethodBody(code, "InitializeAppAsync");
        Assert.Contains("Shell.StartAsync", startup, StringComparison.Ordinal);
        Assert.DoesNotContain("_backendProvider.StartAsync", code, StringComparison.Ordinal);
        Assert.Contains("Shell.ProjectRootResolved += OnProjectRootResolved", code, StringComparison.Ordinal);
        Assert.Contains("Sidebar.SetAppRoot(", GuiSource.MethodBody(code, "OnProjectRootResolved"), StringComparison.Ordinal);
    }

    [Fact]
    public void Sidebar_omits_the_session_search_and_paging_header()
    {
        var document = GuiSource.Xml("MainWindow.xaml");
        var names = GuiSource.NamedElements(document).Keys;
        Assert.DoesNotContain("SidebarSessionSearchBox", names);
        Assert.DoesNotContain("SidebarLoadMoreButton", names);
        Assert.DoesNotContain("SidebarSessionTruncationWarning", names);
        Assert.DoesNotContain("WorkspaceHeaderPanel", names);
        Assert.Contains("SidebarSessionList", names);
        Assert.Contains("WorkspaceGroupToggle", names);
    }

    [Fact]
    public void Sidebar_controls_remain_wired_to_their_ui_handlers()
    {
        var document = GuiSource.Xml("MainWindow.xaml");
        foreach (string name in new[] { "SidebarSessionList", "WorkspaceGroupToggle" })
        {
            Assert.Contains(name, GuiSource.NamedElements(document).Keys);
        }

        Assert.NotNull(GuiSource.AttributeValue(GuiSource.Require(document, "WorkspaceGroupToggle"), "Click"));
    }

    [Fact]
    public void ChatView_runs_in_the_requested_workspace_with_app_root_default()
    {
        Assert.NotNull(typeof(RuApp.Views.ChatView).GetMethod(
            "SetRequestedWorkspace",
            BindingFlags.Instance | BindingFlags.Public));

        var code = GuiSource.ViewText("ChatView");
        var body = GuiSource.MethodBody(code, "SendAgentTurnAsync");
        Assert.Contains("_requestedWorkspace", body, StringComparison.Ordinal);
        Assert.Contains("AgentWorkspaceSelection.Resolve", body, StringComparison.Ordinal);
        // A chat without a chosen folder sends an empty workspace and the Host allocates a
        // scratch one; the install directory (or its parent drive) is never a fallback.
        Assert.DoesNotContain("App root workspace is not configured", body, StringComparison.Ordinal);

        // The send/stop glyph must stay legible on the solid accent fill in both
        // themes, so the face update paints OnAccent — never Ink or Danger.
        var sendFace = GuiSource.MethodBody(code, "ApplySendFace");
        Assert.Contains("RuOnAccentBrush", sendFace, StringComparison.Ordinal);
        Assert.DoesNotContain("RuInkBrush", sendFace, StringComparison.Ordinal);
        Assert.DoesNotContain("RuDangerBrush", sendFace, StringComparison.Ordinal);

        // The primary-button template owns Send hover via VSM; the legacy
        // code-behind hover must not fight it with local Background values.
        var hoverFx = GuiSource.MethodBody(code, "InitializeChatHoverEffects");
        Assert.DoesNotContain("SendButton", hoverFx, StringComparison.Ordinal);

        // Same deal for the secondary New Chat CTA: the template owns hover,
        // so the sidebar hover setup must not touch it either.
        var shellCode = GuiSource.ViewText("MainWindow");
        Assert.DoesNotContain("NavNewChat.PointerEntered", shellCode, StringComparison.Ordinal);
    }

    [Fact]
    public void The_single_settings_control_offers_the_full_ladder_and_never_the_retired_value()
    {
        // The one preset control offers the whole ladder: plan, standard, full_access.
        Assert.Contains(AgentPermissionPreset.Plan, Enum.GetValues<AgentPermissionPreset>());
        Assert.Contains(AgentPermissionPreset.Standard, Enum.GetValues<AgentPermissionPreset>());
        Assert.Contains(AgentPermissionPreset.FullAccess, Enum.GetValues<AgentPermissionPreset>());

        var document = GuiSource.Xml("Views", "SettingsView.xaml");
        var presetChoice = GuiSource.Require(document, "PresetChoice");

        var tags = presetChoice.Descendants()
            .Select(element => GuiSource.AttributeValue(element, "Tag"))
            .Where(tag => tag is not null)
            .ToList();

        Assert.Contains("plan", tags);
        Assert.Contains("standard", tags);
        Assert.Contains("full_access", tags);
        Assert.DoesNotContain("trusted", tags);
    }

    [Fact]
    public void Selecting_a_session_preset_is_version_fenced()
    {
        // A preset write carries the version it was read at, so a concurrent change
        // surfaces as a conflict the caller resolves instead of silently overwriting.
        var method = typeof(AgentRunController).GetMethod(nameof(AgentRunController.SetSessionPresetAsync));

        Assert.NotNull(method);
        var parameters = method!.GetParameters().Select(parameter => parameter.Name).ToList();

        Assert.Contains("expectedVersion", parameters);
        Assert.Contains("interactive", parameters);
    }

    [Fact]
    public void Workspace_trust_policy_has_no_obsolete_auto_approval_copy()
    {
        var policy = GuiSource.Text("Services", "AgentInlinePanelPolicy.cs");

        Assert.DoesNotContain("AutoApproveWorkspaceTrust", policy, StringComparison.Ordinal);
        Assert.DoesNotContain("auto-granted", policy, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("silently", policy, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Workspace_trust_ownership_gate_precedes_the_guarded_dialog()
    {
        var code = GuiSource.ViewText("ChatView");
        var dialog = GuiSource.MethodBody(code, "ShowWorkspaceTrustCardAsync");
        int currentRun = RequiredSourceIndex(dialog, "controller?.CurrentRun");
        int controllerGate = RequiredSourceIndex(dialog, "controller is null");
        int runGate = RequiredSourceIndex(dialog, "run is null");
        int sessionGate = RequiredSourceIndex(dialog, "run.SessionId, _activeSessionId");
        int requestGate = RequiredSourceIndex(dialog, "controller.NeedsWorkspaceTrust");
        int guard = RequiredSourceIndex(dialog, "RunPanel.TryBeginTrustPrompt");
        int show = RequiredSourceIndex(dialog, "await AskWorkspaceTrustAsync(prompt)");

        Assert.True(currentRun < controllerGate, "The current run must be read before controller validity.");
        Assert.True(controllerGate < runGate, "Controller validity must precede run validity.");
        Assert.True(runGate < sessionGate, "Run validity must precede the session gate.");
        Assert.True(sessionGate < requestGate, "The session gate must precede the request gate.");
        Assert.True(requestGate < guard, "The valid-request gate must precede the guard.");
        Assert.True(guard < show, "The guard must be established before the card is shown.");
    }

    [Fact]
    public void Workspace_trust_dialog_counts_all_calls_and_requires_each_to_be_awaited()
    {
        var code = GuiSource.ViewText("ChatView");
        var dialog = GuiSource.MethodBody(code, "ShowWorkspaceTrustCardAsync");
        int show = RequiredSourceIndex(dialog, "await AskWorkspaceTrustAsync(prompt)");
        var invocations = ReadTrustInvocations(dialog);
        var decisions = invocations.Where(invocation => invocation.Index > show).ToArray();

        Assert.Equal(2, decisions.Length);
        Assert.Equal(1, decisions.Count(invocation => invocation.Decision == "true"));
        Assert.Equal(1, decisions.Count(invocation => invocation.Decision == "false"));
        Assert.All(decisions, invocation =>
        {
            Assert.True(invocation.IsAwaited, "Every TrustAsync invocation must be awaited.");
            Assert.False(invocation.IsAssigned, "An awaited TrustAsync invocation must not be assigned/discarded.");
        });

        // Scratch workspaces are approved silently before the dialog: Ru created the folder, so
        // asking the user to trust it is noise. The fast path is gated by the workspace kind and
        // returns, leaving the dialog decisions as the only post-dialog invocations.
        var silent = Assert.Single(invocations, invocation => invocation.Index < show);
        Assert.Equal("true", silent.Decision);
        Assert.True(silent.IsAwaited);
        Assert.False(silent.IsAssigned);
        int scratchGate = RequiredSourceIndex(dialog, "run.WorkspaceKind");
        Assert.True(scratchGate < silent.Index, "The silent approval must be gated by the scratch workspace kind.");
    }

    [Fact]
    public void A_dismissed_trust_card_sends_no_decision_and_every_exit_completes_the_wait()
    {
        // The card does not block the window, so it can go away without an answer. A null
        // result returns before either TrustAsync call; the wait completes from reset,
        // from the inline-state refresh, and from dispose, so the guard is always released.
        var code = GuiSource.ViewText("ChatView");
        var card = GuiSource.MethodBody(code, "ShowWorkspaceTrustCardAsync");
        string afterAsk = card.Substring(card.IndexOf("await AskWorkspaceTrustAsync(prompt)", StringComparison.Ordinal));
        Assert.True(afterAsk.IndexOf("decision is null", StringComparison.Ordinal) < afterAsk.IndexOf(".TrustAsync(", StringComparison.Ordinal),
            "A dismissed card must return before any TrustAsync call.");

        Assert.Contains("DismissWorkspaceTrustCard()", GuiSource.MethodBody(code, "ResetAgentState"), StringComparison.Ordinal);
        Assert.Contains("DismissWorkspaceTrustCard()", GuiSource.MethodBody(code, "UpdateAgentInlineState"), StringComparison.Ordinal);
        Assert.Contains("DismissWorkspaceTrustCard()", GuiSource.MethodBody(code, "Dispose"), StringComparison.Ordinal);
        Assert.DoesNotContain("ContentDialog", card, StringComparison.Ordinal);
    }

    [Fact]
    public void The_trust_card_focuses_cancel_and_escape_declines()
    {
        var document = GuiSource.Xml("Controls", "WorkspaceTrustPanelControl.xaml");
        GuiSource.Require(document, "CancelButton");
        GuiSource.Require(document, "ApproveButton");
        string code = GuiSource.Text("Controls", "WorkspaceTrustPanelControl.xaml.cs");
        Assert.Contains("CancelButton?.Focus", GuiSource.MethodBody(code, "FocusDecision"), StringComparison.Ordinal);
        Assert.Contains("Decide(false)", GuiSource.MethodBody(code, "OnPanelKeyDown"), StringComparison.Ordinal);
        Assert.DoesNotContain("Approve", GuiSource.MethodBody(code, "FocusDecision"), StringComparison.Ordinal);
    }

    [Fact]
    public void Workspace_trust_guard_is_cleared_in_the_actual_finally_block_and_on_reset()
    {
        // The guard's rules are covered by AgentRunPanelViewModelTests; this pins that the
        // view releases it from the finally block and on session reset.
        var code = GuiSource.ViewText("ChatView");
        string finallyBody = ReadFinallyBody(GuiSource.MethodBody(code, "ShowWorkspaceTrustCardAsync"));
        Assert.Contains("RunPanel.EndTrustPrompt", finallyBody, StringComparison.Ordinal);
        Assert.Contains("RunPanel.Reset()", GuiSource.MethodBody(code, "ResetAgentState"), StringComparison.Ordinal);
        Assert.Contains("RunPanel.ForgetTrustIfRunChanged", GuiSource.MethodBody(code, "UpdateAgentInlineState"), StringComparison.Ordinal);
    }

    [Fact]
    public void Workspace_trust_errors_are_projected_after_the_inline_state_refresh()
    {
        var dialog = GuiSource.MethodBody(GuiSource.ViewText("ChatView"), "ShowWorkspaceTrustCardAsync");
        int stateRefresh = dialog.LastIndexOf("UpdateAgentInlineState()", StringComparison.Ordinal);
        int errorProjection = dialog.LastIndexOf("ShowAgentError(failure)", StringComparison.Ordinal);

        Assert.True(stateRefresh >= 0, "The dialog must refresh inline state while cleaning up.");
        Assert.True(errorProjection > stateRefresh, "The error status must be written after the refresh.");
    }

    private static int RequiredSourceIndex(string source, string fragment)
    {
        int index = source.IndexOf(fragment, StringComparison.Ordinal);
        Assert.True(index >= 0, $"The guarded handler is missing: {fragment}");
        return index;
    }

    private static IReadOnlyList<TrustInvocation> ReadTrustInvocations(string source)
    {
        var invocations = new List<TrustInvocation>();
        int searchFrom = 0;
        while (true)
        {
            int invocation = source.IndexOf(".TrustAsync(", searchFrom, StringComparison.Ordinal);
            if (invocation < 0)
            {
                return invocations;
            }

            int openParenthesis = invocation + ".TrustAsync".Length;
            int closeParenthesis = FindMatchingDelimiter(source, openParenthesis, '(', ')');
            string arguments = source[(openParenthesis + 1)..closeParenthesis];
            Match decision = Regex.Match(arguments, @"\bapprove\s*:\s*(?<decision>true|false)\b");
            int receiverStart = FindReceiverStart(source, invocation);
            string beforeReceiver = source[..receiverStart];
            bool isAwaited = Regex.IsMatch(beforeReceiver, @"\bawait\s+$");
            bool isAssigned = Regex.IsMatch(
                beforeReceiver,
                @"(?:_|[A-Za-z_][A-Za-z0-9_]*)\s*=\s*$");

            invocations.Add(new TrustInvocation(
                decision.Success ? decision.Groups["decision"].Value : string.Empty,
                isAwaited,
                isAssigned,
                invocation));
            searchFrom = closeParenthesis + 1;
        }
    }

    private static int FindReceiverStart(string source, int invocation)
    {
        int start = invocation;
        while (start > 0)
        {
            char previous = source[start - 1];
            if (!char.IsLetterOrDigit(previous) && previous != '_' && previous != '.')
            {
                break;
            }

            start--;
        }

        return start;
    }

    private static int FindMatchingDelimiter(string source, int openIndex, char opening, char closing)
    {
        int depth = 0;
        bool inString = false;
        char quote = '\0';
        bool escaped = false;
        for (int index = openIndex; index < source.Length; index++)
        {
            char current = source[index];
            if (inString)
            {
                if (escaped)
                {
                    escaped = false;
                }
                else if (current == '\\')
                {
                    escaped = true;
                }
                else if (current == quote)
                {
                    inString = false;
                }

                continue;
            }

            if (current is '"' or '\'')
            {
                inString = true;
                quote = current;
                continue;
            }

            if (current == opening)
            {
                depth++;
            }
            else if (current == closing && --depth == 0)
            {
                return index;
            }
        }

        throw new Xunit.Sdk.XunitException($"Unclosed {opening} delimiter in source contract.");
    }

    private static string ReadFinallyBody(string source)
    {
        Match finallyBlock = Regex.Match(source, @"\bfinally\s*\{");
        Assert.True(finallyBlock.Success, "The guarded handler must have a finally block.");
        int openBrace = finallyBlock.Index + finallyBlock.Length - 1;
        int closeBrace = FindMatchingDelimiter(source, openBrace, '{', '}');
        return source[(openBrace + 1)..closeBrace];
    }

    private sealed record TrustInvocation(
        string Decision,
        bool IsAwaited,
        bool IsAssigned,
        int Index);
}
