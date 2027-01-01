using RuApp.Models;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

/// <summary>The composer's folder chip: its label, when it can change, and the folders it offers.</summary>
public sealed class WorkspaceChoicePresenterTests
{
    private static WorkspaceGroup Group(string key, string label, string? path) =>
        new(key, label, path, new List<SessionInfo>());

    [Theory]
    [InlineData(@"D:\LLM", false, "LLM")]
    [InlineData(@"D:\Work\ru-agent\", false, "ru-agent")]
    [InlineData(@"D:\LLM", true, "No workspace")]
    [InlineData("", false, "No workspace")]
    [InlineData(null, false, "No workspace")]
    public void The_chip_names_the_folder_or_says_there_is_none(string? workspace, bool isScratch, string expected)
    {
        Assert.Equal(expected, WorkspaceChoicePresenter.ChipLabel(workspace, isScratch));
    }

    [Theory]
    [InlineData(@"D:\LLM", false, false)]
    [InlineData(@"D:\LLM", true, true)]
    [InlineData("  ", false, true)]
    [InlineData(null, false, true)]
    public void No_workspace_means_no_folder_or_a_scratch_folder(string? workspace, bool isScratch, bool expected)
    {
        Assert.Equal(expected, WorkspaceChoicePresenter.HasNoWorkspace(workspace, isScratch));
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    public void The_folder_changes_only_while_the_chat_is_empty_and_idle(bool hasMessages, bool isRunning, bool expected)
    {
        Assert.Equal(expected, WorkspaceChoicePresenter.CanChange(hasMessages, isRunning));
    }

    [Fact]
    public void The_menu_lists_sidebar_folders_once_and_marks_the_current_one()
    {
        var groups = new[]
        {
            Group("path:d:\\llm", "LLM", @"D:\LLM"),
            Group("w2", "PixelVault", @"D:\PixelVault"),
            Group("w3", "PixelVault again", @"d:\pixelvault\"),
            Group("ungrouped", "Ungrouped", null),
        };

        var choices = WorkspaceChoicePresenter.Build(groups, appRoot: null, currentPath: @"d:\llm\", currentIsScratch: false);

        Assert.Equal(["LLM", "PixelVault"], choices.Select(choice => choice.Label));
        Assert.True(choices[0].IsCurrent);
        Assert.False(choices[1].IsCurrent);
    }

    [Fact]
    public void The_app_root_is_not_offered_and_a_scratch_folder_is_never_current()
    {
        var groups = new[]
        {
            Group("recents", "Recents", @"C:\Users\me\AppData\Local\Ru\root"),
            Group("w1", "LLM", @"D:\LLM"),
        };

        var choices = WorkspaceChoicePresenter.Build(
            groups, appRoot: @"C:\Users\me\AppData\Local\Ru\root", currentPath: @"D:\LLM", currentIsScratch: true);

        var only = Assert.Single(choices);
        Assert.Equal("LLM", only.Label);
        Assert.False(only.IsCurrent);
    }

    [Fact]
    public void The_workspace_menu_places_add_workspace_before_no_workspace()
    {
        var source = GuiSource.Text("Views", "ChatView.WorkspaceChip.cs");
        var opening = GuiSource.MethodBody(source, "OnWorkspaceChipFlyoutOpening");

        int list = opening.IndexOf("foreach (var choice in choices)", StringComparison.Ordinal);
        int add = opening.IndexOf("Localization.Instance.Get(\"workspace.add\")", StringComparison.Ordinal);
        int empty = opening.IndexOf("WorkspaceChoicePresenter.EmptyLabel", StringComparison.Ordinal);

        Assert.True(list >= 0, "workspace list row missing");
        Assert.True(add > list, "Add workspace must follow the workspace list");
        Assert.True(empty > add, "No workspace must sit below Add workspace");
    }
}
