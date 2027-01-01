using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RuApp.Services;

namespace RuApp.Views;

/// <summary>
/// The folder chip above the composer. While the chat is empty it opens a menu of
/// the sidebar's workspaces, "Add workspace…", and then "No workspace"; once the chat
/// has messages or a live run the folder is fixed for the session and the chip is hidden.
/// </summary>
public sealed partial class ChatView
{
    /// <summary>Supplies the folders the chip's menu offers; set by the shell.</summary>
    public Func<IReadOnlyList<WorkspaceChoice>>? WorkspaceChoicesProvider { get; set; }

    /// <summary>The user picked another folder for this empty chat.</summary>
    public event EventHandler<WorkspaceChoice>? WorkspaceChosen;

    /// <summary>The user chose to work without a folder; the shell starts a chat with none.</summary>
    public event EventHandler? NoWorkspaceChosen;

    /// <summary>The user asked to add a folder; the shell shows the folder picker.</summary>
    public event EventHandler? AddWorkspaceRequested;

    private void UpdateWorkspaceChip()
    {
        if (WorkspaceChipButton is null)
        {
            return;
        }

        // The folder is fixed once the chat has messages or a run, so the chip steps aside;
        // the conversation header still names it.
        bool canChange = WorkspaceChoicePresenter.CanChange(HasConversationRows, RunPanel.IsRunning);
        WorkspaceChipButton.Visibility = canChange ? Visibility.Visible : Visibility.Collapsed;
        if (!canChange)
        {
            WorkspaceChipFlyout.Hide();
            return;
        }

        var label = Localization.Instance.T(WorkspaceChoicePresenter.ChipLabel(_agentWorkspace, _agentWorkspaceIsScratch));
        bool hasFolder = !WorkspaceChoicePresenter.HasNoWorkspace(_agentWorkspace, _agentWorkspaceIsScratch);

        WorkspaceChipText.Text = label;
        WorkspaceChipText.Foreground = (Brush)Application.Current.Resources[hasFolder ? "RuInkBrush" : "RuMutedBrush"];
        ToolTipService.SetToolTip(WorkspaceChipButton, hasFolder ? _agentWorkspace : Localization.Instance.Get("workspace.noFolderChosen"));
        AutomationProperties.SetName(WorkspaceChipButton, Localization.Instance.Format("workspace.label", label));
    }

    private void OnWorkspaceChipFlyoutOpening(object? sender, object e)
    {
        var resources = Application.Current.Resources;
        var font = (FontFamily)resources["RuUiFontFamily"];
        var ink = (Brush)resources["RuInkBrush"];
        var muted = (Brush)resources["RuMutedBrush"];

        WorkspaceChipOptions.Children.Clear();
        IReadOnlyList<WorkspaceChoice> choices = WorkspaceChoicesProvider?.Invoke() ?? [];
        foreach (var choice in choices)
        {
            var picked = choice;
            WorkspaceChipOptions.Children.Add(CreateWorkspaceRow(
                "", picked.Label, picked.IsCurrent, picked.Path, font, ink, muted,
                () =>
                {
                    if (!picked.IsCurrent) WorkspaceChosen?.Invoke(this, picked);
                }));
        }

        if (choices.Count > 0)
        {
            WorkspaceChipOptions.Children.Add(new Border
            {
                Height = 1,
                Margin = new Thickness(6, 4, 6, 4),
                Background = (Brush)resources["RuHairlineBrush"],
            });
        }

        WorkspaceChipOptions.Children.Add(CreateWorkspaceRow(
            "", Localization.Instance.Get("workspace.add"), false, null, font, ink, muted,
            () => AddWorkspaceRequested?.Invoke(this, EventArgs.Empty)));

        bool noWorkspace = WorkspaceChoicePresenter.HasNoWorkspace(_agentWorkspace, _agentWorkspaceIsScratch);
        WorkspaceChipOptions.Children.Add(CreateWorkspaceRow(
            "", Localization.Instance.T(WorkspaceChoicePresenter.EmptyLabel), noWorkspace, Localization.Instance.Get("workspace.workWithoutFolder"), font, ink, muted,
            () =>
            {
                if (!noWorkspace) NoWorkspaceChosen?.Invoke(this, EventArgs.Empty);
            }));
    }

    private Button CreateWorkspaceRow(
        string glyph, string text, bool isCurrent, string? toolTip,
        FontFamily font, Brush ink, Brush muted, Action onChosen)
    {
        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        row.Children.Add(new FontIcon
        {
            Glyph = glyph,
            FontSize = AppearanceResources.ScaleFont(13),
            Foreground = muted,
            VerticalAlignment = VerticalAlignment.Center,
        });

        var label = new TextBlock
        {
            Text = text,
            FontFamily = font,
            FontSize = AppearanceResources.ScaleFont(13),
            Foreground = ink,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(label, 1);
        row.Children.Add(label);

        if (isCurrent)
        {
            var check = new FontIcon
            {
                Glyph = "",
                FontSize = AppearanceResources.ScaleFont(12),
                Foreground = ink,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(check, 2);
            row.Children.Add(check);
        }

        var button = new Button
        {
            Style = (Style)Application.Current.Resources["RuOptionRowStyle"],
            Padding = new Thickness(10, 6, 10, 6),
            IsTabStop = true,
            Content = row,
        };
        AutomationProperties.SetName(button, isCurrent ? text + ", current" : text);
        if (toolTip is not null)
        {
            ToolTipService.SetToolTip(button, toolTip);
        }

        button.Click += (_, _) =>
        {
            WorkspaceChipFlyout.Hide();
            onChosen();
        };
        return button;
    }
}
