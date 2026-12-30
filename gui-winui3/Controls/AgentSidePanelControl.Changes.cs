using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RuApp.Models;
using RuApp.Services;
using Windows.ApplicationModel.DataTransfer;

namespace RuApp.Controls;

public sealed partial class AgentSidePanelControl
{
    private int _changeRevealGeneration;
    private IReadOnlyList<ChangesTabRow> _allChangeRows = Array.Empty<ChangesTabRow>();
    private int _totalChangeFiles;
    private bool _showScratchChanges;

    /// <summary>The tab's "Show all" button asked for the session's complete change list.</summary>
    public event EventHandler? ShowAllChangesRequested;

    public void RevealChange(string? activityId)
    {
        int generation = ++_changeRevealGeneration;
        // A revealed scratch file must be visible to scroll to.
        if (!_showScratchChanges && _allChangeRows.FirstOrDefault(change => change.Contains(activityId)) is { IsScratch: true })
        {
            _showScratchChanges = true;
            ApplyChangeRows();
        }

        var row = Changes.FirstOrDefault(change => change.Contains(activityId));
        if (row is null) return;
        row.IsExpanded = true;
        _ = LoadRowTextAsync(row);
        DispatcherQueue.TryEnqueue(() =>
        {
            if (generation != _changeRevealGeneration || !Changes.Contains(row)
                || _mode != AgentSidePanelMode.Panel || _activeTab != SidePanelTabKind.Changes) return;
            // The list virtualizes its rows, so a revealed file may have no container
            // yet. Measure first when the tab is first shown; a scroll requested on a
            // list that never laid out can be dropped before containers exist.
            ChangesList.UpdateLayout();
            ChangesList.ScrollIntoView(row, ScrollIntoViewAlignment.Leading);
            ChangesList.UpdateLayout();
            if (ChangesList.ContainerFromItem(row) is FrameworkElement container)
                container.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false, VerticalAlignmentRatio = 0 });
        });
    }

    public void RenderChanges(IReadOnlyList<ChangesTabRow> rows, int added, int removed, int totalFiles)
    {
        _allChangeRows = rows;
        _totalChangeFiles = Math.Max(totalFiles, rows.Count);
        ApplyChangeRows();
        // The card names the session's whole change set, not only the bounded preview.
        CardChangesLabel.Text = SidePanelSummary.ChangesLabel(_totalChangeFiles, _totalChangeFiles);
        CardChangeDeltas.Visibility = _totalChangeFiles > 0 ? Visibility.Visible : Visibility.Collapsed;

        // One number format for the totals and the rows below them.
        CardAddedText.Text = PanelAddedText.Text = TurnChangesProjection.FormatCount(added, "+");
        CardRemovedText.Text = PanelRemovedText.Text = TurnChangesProjection.FormatCount(removed, "−");
    }

    /// <summary>Shows the rows, holding scratch files back unless the user asked for them.</summary>
    private void ApplyChangeRows()
    {
        int scratch = _allChangeRows.Count(row => row.IsScratch);
        var visible = _showScratchChanges ? _allChangeRows : _allChangeRows.Where(row => !row.IsScratch).ToArray();
        ChangesTabReconciler.Apply(Changes, visible);

        ShowScratchToggle.Visibility = scratch > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowScratchToggle.IsChecked = _showScratchChanges;
        ShowScratchToggle.Content = scratch == 1 ? "1 scratch file" : $"{scratch} scratch files";
        // The header carries the true session file count and how many of those files
        // the list shows now; "Show all" lifts the projection's row cap for this view.
        bool moreFiles = _allChangeRows.Count < _totalChangeFiles;
        ShowAllChangesButton.Visibility = moreFiles ? Visibility.Visible : Visibility.Collapsed;
        ChangesSummaryText.Text = SidePanelSummary.ChangesLabel(visible.Count, _totalChangeFiles);
        ChangesEmptyDetail.Text = _allChangeRows.Count == 0
            ? "Files the agent edits in this session appear here."
            : moreFiles && visible.Count == 0
                ? "The most recent files are scratch files. Select Show all to list every changed file."
                : "Only scratch files changed. Show them with the button above.";
        ChangesEmptyText.Visibility = visible.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ChangesList.Visibility = visible.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>
    /// A row's actions button is drawn only while the pointer or the keyboard is on the row.
    /// It stays in the tab order and the automation tree throughout.
    /// </summary>
    private const double ChangeRowActionsWidth = 28;

    // Rows beyond this count are below the fold of a typical panel; staggering them
    // would only delay what the reader scrolls to.
    private const int StaggeredChangeRows = 14;
    private const double ChangeRowStaggerMilliseconds = 18;

    /// <summary>
    /// When the Changes tab opens, its rows arrive one after another from the top. It runs
    /// on a tab change only, never on a refresh, so a list that updates during a run stays still.
    /// </summary>
    private void StaggerChangeRows()
    {
        if (!UiTiming.AnimationsEnabled) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_mode != AgentSidePanelMode.Panel || _activeTab != SidePanelTabKind.Changes) return;
            ChangesList.UpdateLayout();
            int count = Math.Min(Changes.Count, StaggeredChangeRows);
            for (int index = 0; index < count; index++)
            {
                if (ChangesList.ContainerFromIndex(index) is FrameworkElement container)
                    UiMotion.Enter(container, index * ChangeRowStaggerMilliseconds);
            }
        });
    }

    private static void SetChangeRowActive(object sender, bool active)
    {
        if (sender is not Microsoft.UI.Xaml.Controls.Grid { Children.Count: > 1 } row
            || row.Children[1] is not Microsoft.UI.Xaml.Controls.Button actions) return;
        // An open actions menu takes the pointer away; the button stays until it closes.
        if (!active && actions.Flyout?.IsOpen == true)
        {
            void OnClosed(object? source, object args)
            {
                actions.Flyout.Closed -= OnClosed;
                SetChangeRowActive(row, false);
            }

            actions.Flyout.Closed += OnClosed;
            return;
        }

        // No hover surface: sweeping the pointer down the list lit and dimmed each row in
        // turn, which read as flicker. The counts moving aside for the button is the cue.
        UiMotion.FadeOpacity(actions, active ? 1 : 0);
        if (row.Children.Count > 2 && row.Children[2] is FrameworkElement counts)
            UiMotion.SlideX(counts, active ? -ChangeRowActionsWidth : 0);
    }

    private void OnChangeContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (!args.InRecycleQueue
            || args.ItemContainer?.ContentTemplateRoot is not FrameworkElement root
            || root.FindName("ChangeRowSurface") is not Grid row)
        {
            return;
        }

        // A reused container otherwise keeps the previous row's imperative hover
        // state: the actions were shown or the counts stayed shifted by a pointer
        // that has already left the recycled row.
        row.Tag = false;
        SetChangeRowActive(row, false);
    }

    // The row's Tag remembers whether the pointer is over it, so losing keyboard focus
    // under a resting pointer (a click elsewhere in the row) does not hide the button.
    private void OnChangeRowPointerEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is FrameworkElement row) row.Tag = true;
        SetChangeRowActive(sender, true);
    }

    private void OnChangeRowPointerExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is FrameworkElement row) row.Tag = false;
        SetChangeRowActive(sender, false);
    }

    private void OnChangeRowGotFocus(object sender, RoutedEventArgs e)
    {
        // A click also focuses the row; only keyboard focus needs the row lit without a pointer.
        if (e.OriginalSource is Microsoft.UI.Xaml.Controls.Control { FocusState: FocusState.Keyboard })
            SetChangeRowActive(sender, true);
    }

    private void OnChangeRowLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: true }) return;
        SetChangeRowActive(sender, false);
    }

    private void OnChangeRowCountsTapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: ChangesTabRow row } source) return;
        row.IsExpanded = !row.IsExpanded;
        PlayChangeRowExpansion(source, row.IsExpanded);
        if (row.IsExpanded) _ = LoadRowTextAsync(row);
    }

    /// <summary>
    /// Gives an opening row the file it changed, so its diff can draw the whole file with
    /// the edit in place instead of one fragment. The read reuses the preview's
    /// workspace-bounded, read-only open, and a file that is gone, binary or oversized just
    /// leaves the row with the recorded fragment.
    /// </summary>
    private async Task LoadRowTextAsync(ChangesTabRow row)
    {
        if (row.CurrentText is not null) return;
        if (_workspacePath is not { } workspace
            || ChangesTabFiles.Resolve(workspace, row.RelativePath) is not { } path
            || !FilePreviewSource.IsTextual(path)) return;
        try
        {
            string text = await Task.Run(() =>
            {
                using var stream = FilePreviewSource.Open(workspace, path);
                using var reader = new StreamReader(stream, detectEncodingFromByteOrderMarks: true);
                return reader.ReadToEnd();
            });
            row.CurrentText = text;
        }
        catch (Exception error)
        {
            GuiDiagnosticWriter.AppendTraceLine($"[AgentSidePanel] Change text failed: {error.GetType().Name}");
        }
    }

    /// <summary>
    /// The edits of a row that just opened fade and lift into place. Closing stays
    /// immediate: the list below should move up at once, not wait for an exit.
    /// </summary>
    private static void PlayChangeRowExpansion(FrameworkElement source, bool expanded)
    {
        if (!expanded) return;
        // source -> the row's line (Grid) -> the row's StackPanel, whose second child lists the edits.
        if (source.Parent is FrameworkElement { Parent: Microsoft.UI.Xaml.Controls.StackPanel { Children.Count: > 1 } stack }
            && stack.Children[1] is FrameworkElement edits)
        {
            UiMotion.Enter(edits);
        }
    }

    private void OnShowScratchClick(object sender, RoutedEventArgs e)
    {
        _showScratchChanges = ShowScratchToggle.IsChecked == true;
        ApplyChangeRows();
    }

    private void OnShowAllChangesClick(object sender, RoutedEventArgs e) =>
        ShowAllChangesRequested?.Invoke(this, EventArgs.Empty);

    private async void OnChangeOpenPreviewClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not FrameworkElement { Tag: ChangesTabRow row }
                || ChangesTabFiles.Resolve(_workspacePath, row.RelativePath) is not { } path
                || _workspacePath is not { } workspace) return;
            OpenPanelTab(SidePanelTabKind.Preview);
            await FilePreview.OpenAsync(workspace, path);
        }
        catch (Exception ex)
        {
            GuiDiagnosticWriter.AppendTraceLine($"[AgentSidePanel] Change preview failed: {ex.Message}");
        }
    }

    private void OnChangeRevealClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: ChangesTabRow row }
            || ChangesTabFiles.Resolve(_workspacePath, row.RelativePath) is not { } path) return;
        try
        {
            ExplorerReveal.Reveal(path);
        }
        catch (Exception ex)
        {
            GuiDiagnosticWriter.AppendTraceLine($"[AgentSidePanel] Reveal in Explorer failed: {ex.Message}");
        }
    }

    private void OnChangeCopyPathClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: ChangesTabRow row }) return;
        try
        {
            var package = new DataPackage();
            package.SetText(row.RelativePath ?? row.FileName);
            Clipboard.SetContent(package);
        }
        catch (Exception error)
        {
            // Another process can hold the clipboard open; a click handler must not throw.
            GuiDiagnosticWriter.AppendTraceLine($"[AgentSidePanel] Copy path failed: {error.GetType().Name}");
        }
    }
}
