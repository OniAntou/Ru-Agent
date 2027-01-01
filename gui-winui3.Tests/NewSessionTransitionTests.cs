using System.Collections.Specialized;
using RuApp.Models;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed partial class SessionSidebarViewModelTests
{
    [Fact]
    public async Task Replacing_an_empty_draft_publishes_one_sidebar_render()
    {
        var viewModel = NewViewModel(new FakeSessions());
        await viewModel.CreateDraftAsync(SidebarSessionOrganization.RecentsKey, null);
        var renders = 0;
        var visibleDrafts = new List<string[]>();
        viewModel.Rendered += () =>
        {
            renders++;
            visibleDrafts.Add(viewModel.Rows.OfType<SessionInfo>().Select(row => row.Id).ToArray());
        };

        // A new chat in another workspace replaces the empty draft (the same workspace keeps it).
        var next = await viewModel.CreateDraftAsync("group", @"D:\work\api");

        Assert.NotNull(next);
        Assert.Equal(1, renders);
        Assert.Equal([next!.Id], Assert.Single(visibleDrafts));
    }

    [Fact]
    public async Task Creating_a_recent_draft_preserves_unaffected_workspace_header_containers()
    {
        var project = Session("project", "Existing project chat");
        project.WorkspacePath = @"D:\work\project";
        var viewModel = NewViewModel(new FakeSessions(project));
        viewModel.ApplySessions(new([project], null, 1));
        var header = Assert.Single(viewModel.Rows.OfType<WorkspaceGroupRow>());
        var replacements = 0;
        viewModel.Rows.CollectionChanged += (_, change) =>
        {
            if (change.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Replace)
                replacements++;
        };

        await viewModel.CreateDraftAsync(SidebarSessionOrganization.RecentsKey, null);

        Assert.Same(header, Assert.Single(viewModel.Rows.OfType<WorkspaceGroupRow>()));
        Assert.Equal(0, replacements);
    }

    [Fact]
    public void Selecting_a_session_expands_its_previously_implicit_collapsed_group()
    {
        var first = Session("a", "First");
        first.WorkspacePath = @"D:\work\first";
        var second = Session("b", "Second");
        second.WorkspacePath = @"D:\work\second";
        var viewModel = NewViewModel(new FakeSessions(first, second));
        viewModel.NoteOpened(first.Id);
        viewModel.ApplySessions(new([first, second], null, 1));
        Assert.False(viewModel.Rows.OfType<WorkspaceGroupRow>().Single(
            row => row.Group.Key == viewModel.GroupFor(second).Key).IsExpanded);

        viewModel.Select(second);

        Assert.True(viewModel.Rows.OfType<WorkspaceGroupRow>().Single(
            row => row.Group.Key == viewModel.GroupFor(second).Key).IsExpanded);
    }

    [Fact]
    public void Toggling_a_row_chevron_only_adds_or_removes_that_rows_children()
    {
        var a = Session("a", "Alpha one");
        a.WorkspacePath = @"D:\work\alpha";
        var b = Session("b", "Alpha two");
        b.WorkspacePath = @"D:\work\alpha";
        var c = Session("c", "Beta one");
        c.WorkspacePath = @"D:\work\beta";
        var recent = Session("r", "Recent");
        var viewModel = NewViewModel(new FakeSessions(a, b, c, recent));
        viewModel.ApplySessions(new([a, b, c, recent], null, 1));
        var alphaKey = viewModel.GroupFor(a).Key;
        var alpha = viewModel.Rows.OfType<WorkspaceGroupRow>().Single(row => row.Group.Key == alphaKey);
        var beta = viewModel.Rows.OfType<WorkspaceGroupRow>().Single(row => row.Group.Key == viewModel.GroupFor(c).Key);
        var actions = new List<NotifyCollectionChangedAction>();
        viewModel.Rows.CollectionChanged += (_, change) => actions.Add(change.Action);

        viewModel.ToggleGroup(alphaKey, alpha.IsExpanded);

        Assert.DoesNotContain(NotifyCollectionChangedAction.Move, actions);
        Assert.Equal(2, actions.Count(action => action == NotifyCollectionChangedAction.Remove));
        Assert.Contains(NotifyCollectionChangedAction.Replace, actions);
        Assert.Contains(viewModel.Rows, row => ReferenceEquals(row, beta));

        actions.Clear();
        viewModel.ToggleGroup(alphaKey, false);

        Assert.DoesNotContain(NotifyCollectionChangedAction.Move, actions);
        Assert.Equal(2, actions.Count(action => action == NotifyCollectionChangedAction.Add));
        Assert.Contains(NotifyCollectionChangedAction.Replace, actions);
        Assert.Contains(viewModel.Rows, row => ReferenceEquals(row, beta));

        actions.Clear();
        viewModel.ToggleSection(SidebarSessionOrganization.RecentsKey);

        Assert.DoesNotContain(NotifyCollectionChangedAction.Move, actions);
        Assert.Contains(NotifyCollectionChangedAction.Remove, actions);
        Assert.Contains(NotifyCollectionChangedAction.Replace, actions);
    }
}

public sealed class NewSessionTransitionContractTests
{
    [Fact]
    public void Creating_a_chat_on_the_chat_screen_does_not_restart_screen_navigation()
    {
        var create = GuiSource.MethodBody(GuiSource.ViewText("MainWindow"), "CreateDraftSessionAsync");
        Assert.Contains("!ReferenceEquals(ContentFrame.Content, _chatView)", create);
        Assert.Contains("Shell.IsSettingsOpen", create);
    }

    [Fact]
    public void A_known_new_session_paints_empty_without_loading_old_session_history()
    {
        var create = GuiSource.MethodBody(GuiSource.ViewText("MainWindow"), "CreateDraftSessionAsync");
        Assert.Contains("isNewSession: true", create);
        var code = GuiSource.ViewText("ChatView");
        var open = GuiSource.MethodBody(code, "OpenSessionAsync");
        Assert.Contains("if (isNewSession)", open);
        Assert.Contains("PresentNewSession();", open);
        var fresh = GuiSource.MethodBody(code, "PresentNewSession");
        Assert.Contains("Messages.ReplaceAll", fresh);
        Assert.Contains("EndSidePanelLayoutDeferral", fresh);
        Assert.DoesNotContain("await ", fresh);
        Assert.DoesNotContain("_apiService", fresh);
        Assert.DoesNotContain("AgentActivityReplayLoader", fresh);
    }

    [Fact]
    public void Sidebar_rows_have_no_container_transitions()
    {
        var list = GuiSource.Require(GuiSource.Xml("MainWindow.xaml"), "SidebarSessionList");
        var transitions = Assert.Single(list.Elements(), e => e.Name.LocalName == "ListView.ItemContainerTransitions");
        // Any entrance or reposition here flies recycled rows in when a group is toggled.
        Assert.Empty(Assert.Single(transitions.Elements()).Elements());
        Assert.DoesNotContain("ItemContainerTransitions", GuiSource.ViewText("MainWindow"), StringComparison.Ordinal);
    }
}
