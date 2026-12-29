using System;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Microsoft.UI.Xaml.Automation;
using RuAgent.Hosting;
using RuApp.Models;
using RuApp.Services;
using RuApp.ViewModels;
using RuApp.Views;

namespace RuApp
{
    public sealed partial class MainWindow
    {
        private bool _suppressSidebarSelection;

        /// <summary>
        /// The view model rebuilt the rows: put the native list selection back on the
        /// open session without letting that programmatic change open it again.
        /// </summary>
        private void OnSidebarRendered()
        {
            _suppressSidebarSelection = true;
            try
            {
                if (Sidebar.ActiveSessionId is { } active)
                {
                    SyncSidebarSelection(active);
                    // The open chat keeps the title it was opened with; a session titled by
                    // its first prompt afterwards must reach the side card too.
                    if (Sidebar.Sessions.FirstOrDefault(session => session.Id == active) is { } open)
                    {
                        _chatView?.UpdateSessionTitle(open.Id, open.Title);
                    }
                }
            }
            finally
            {
                _suppressSidebarSelection = false;
            }

            _sessionWaveAnimationsEnabled = UiTiming.AnimationsEnabled;
            RefreshSessionTitleWaves();
            RefreshSessionTitleMarquees();
        }

        private void OnWorkspaceGroupClick(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: string key } button)
            {
                Sidebar.ToggleGroup(key, button.CommandParameter as bool?);
            }
        }

        private void OnWorkspaceShowMoreClick(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: string key })
            {
                Sidebar.ShowAll(key);
            }
        }

        /// <summary>
        /// Deletes every session in one workspace after one explicit confirmation. The workspace
        /// folder on disk is untouched: only Ru's chat records and its own scratch folders go.
        /// </summary>
        private async void OnWorkspaceDeleteClick(object sender, RoutedEventArgs e)
        {
            try
            {
                if (sender is not FrameworkElement { Tag: string key }
                    || ShellRoot.XamlRoot is null)
                {
                    return;
                }

                var plan = await Sidebar.PlanWorkspaceDeletionAsync(key);
                if (plan is null)
                {
                    SetSessionActionError("This workspace is no longer available");
                    return;
                }

                var dialog = new ContentDialog
                {
                    Title = "Delete workspace?",
                    Content = plan.SessionIds.Count == 0
                        ? $"Remove {plan.Label} from Ru? This workspace has no chats. "
                            + "The project folder and its files stay on disk."
                        : $"Remove {plan.Label} from Ru and permanently delete its {plan.SessionIds.Count} chat(s)? "
                            + "Files stored by Ru for those chats are also deleted. "
                            + "The project folder and its files stay on disk. This cannot be undone.",
                    PrimaryButtonText = "Delete",
                    PrimaryButtonStyle = (Microsoft.UI.Xaml.Style)Microsoft.UI.Xaml.Application.Current.Resources["RuDangerButtonStyle"],
                    CloseButtonText = "Cancel",
                    DefaultButton = ContentDialogButton.Close,
                    XamlRoot = ShellRoot.XamlRoot,
                };
                if (await ContentDialogGate.ShowAsync(dialog) != ContentDialogResult.Primary)
                {
                    return;
                }

                var result = await Sidebar.DeleteWorkspaceSessionsAsync(plan);
                if (result.FollowUp is SessionDeletionFollowUp.StartNewChat)
                {
                    // The chat on screen was among those deleted: go home instead of
                    // opening a surviving chat the user did not pick.
                    await StartNewChatAsync();
                }

                SetSessionActionError(result.Failed > 0
                    ? $"Deleted {result.Deleted} of {result.Total} chat(s); {result.Failed} failed. Try again."
                    : !result.WorkspaceRemoved
                        ? "Some chats remain or the workspace could not be removed. Try again."
                        : result.Partial > 0
                            ? $"Workspace removed; {result.Partial} chat(s) still cleaning up"
                            : $"Workspace removed; deleted {result.Deleted} chat(s)");
            }
            catch (Exception ex)
            {
                GuiDiagnosticWriter.AppendTraceLine($"[MainWindow] Workspace delete failed: {ex.Message}");
                SetSessionActionError("Could not delete this workspace's chats");
            }
        }

        private async void OnWorkspaceGroupAddClick(object sender, RoutedEventArgs e)
        {
            try
            {
                if (sender is not Button { Tag: string key }) return;
                var path = Sidebar.ResolveWorkspacePath(key);
                if (!SidebarSessionPresenter.CanCreateChatInGroup(key, path)) return;
                await CreateDraftSessionAsync(key, path);
            }
            catch (Exception ex)
            {
                // async void: a failed create (or a dialog collision) must leave a
                // bounded status instead of an unhandled exception.
                GuiDiagnosticWriter.AppendTraceLine($"[MainWindow] Workspace add failed: {ex.Message}");
                SetSessionActionError("Could not add a chat to this workspace");
            }
        }

        private WorkspaceFolderPicker? _workspaceFolderPicker;

        private async void OnWorkspaceAddClick(object sender, RoutedEventArgs e)
        {
            try
            {
                await PickAndPinWorkspaceAsync();
            }
            catch (Exception ex)
            {
                // async void: the picker can throw (interop failure) and the
                // sidebar update must not die silently.
                GuiDiagnosticWriter.AppendTraceLine($"[MainWindow] Workspace picker failed: {ex.GetType().Name} (0x{ex.HResult:X8})");
                SetSessionActionError("Could not add the workspace");
            }
        }

        /// <summary>Asks for a folder and pins it; null when the picker was cancelled.</summary>
        private async Task<WorkspaceGroup?> PickAndPinWorkspaceAsync()
        {
            var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
            _workspaceFolderPicker ??= WorkspaceFolderPicker.For(windowId);
            var folder = await _workspaceFolderPicker.PickAsync();
            if (folder is null) return null;
            Sidebar.Pin(folder);
            var canonical = WorkspacePinStore.Canonicalize(folder);
            return Sidebar.Groups.FirstOrDefault(group => !string.IsNullOrEmpty(group.Path)
                && string.Equals(group.Path, canonical, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>The composer's folder chip chose another workspace for the empty chat.</summary>
        private async void OnChatWorkspaceChosen(object? sender, WorkspaceChoice choice)
        {
            try
            {
                await CreateDraftSessionAsync(choice.Key, choice.Path);
            }
            catch (Exception ex)
            {
                GuiDiagnosticWriter.AppendTraceLine($"[MainWindow] Workspace switch failed: {ex.Message}");
                SetSessionActionError("Could not switch the workspace");
            }
        }

        /// <summary>The composer's folder chip chose to work without a folder: a Recents chat.</summary>
        private async void OnChatNoWorkspaceChosen(object? sender, EventArgs e)
        {
            try
            {
                await CreateDraftSessionAsync(SidebarSessionOrganization.RecentsKey, Sidebar.AppRoot);
            }
            catch (Exception ex)
            {
                GuiDiagnosticWriter.AppendTraceLine($"[MainWindow] Workspace switch failed: {ex.Message}");
                SetSessionActionError("Could not switch the workspace");
            }
        }

        /// <summary>The composer's folder chip asked to add a workspace and start the chat in it.</summary>
        private async void OnChatAddWorkspaceRequested(object? sender, EventArgs e)
        {
            try
            {
                if (await PickAndPinWorkspaceAsync() is { Path: { Length: > 0 } path } group)
                    await CreateDraftSessionAsync(group.Key, path);
            }
            catch (Exception ex)
            {
                GuiDiagnosticWriter.AppendTraceLine($"[MainWindow] Workspace picker failed: {ex.GetType().Name} (0x{ex.HResult:X8})");
                SetSessionActionError("Could not add the workspace");
            }
        }

        private void WorkspaceGroupToggle_PointerEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            if (sender is Button button)
            {
                // Hover fill comes from the ListViewItem container alone; the
                // row button paints nothing so there is never a double border.
                SetWorkspaceGroupChromeVisible(button, visible: true);
            }
        }

        private void WorkspaceGroupToggle_PointerExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            if (sender is Button button)
            {
                SetWorkspaceGroupChromeVisible(button, visible: false);
            }
        }

        private static void SetWorkspaceGroupChromeVisible(Button button, bool visible)
        {
            if (button.FindName("WorkspaceGroupAddButton") is Button addButton)
            {
                addButton.Opacity = visible ? 1.0 : 0.55;
            }

            if (button.FindName("WorkspaceGroupChevron") is UIElement chevron)
            {
                chevron.Opacity = visible ? 1.0 : 0.55;
            }
        }

        private void OnShellPreviewKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
        {
            if (e.Key == Windows.System.VirtualKey.Escape && Palette.IsOpen)
            {
                e.Handled = true;
                CloseCommandPalette();
                return;
            }

            if (e.Key == Windows.System.VirtualKey.Escape && _isSessionUsageOpen)
            {
                e.Handled = true;
                CloseSessionUsage();
                return;
            }

            if (e.Key == Windows.System.VirtualKey.Escape && Shell.IsSettingsOpen)
            {
                // Nested flyouts own the first Escape; closing the owner here
                // leaves the popup floating above the chat.
                if (Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(SettingsModalOverlay.XamlRoot)
                    .Any(popup => popup.Child is FlyoutPresenter or MenuFlyoutPresenter)) return;
                e.Handled = true;
                // This runs before the search box sees the key, so clearing happens here.
                if (_settingsView?.TryClearSearch() == true) return;
                CloseSettingsPopup();
                return;
            }

            if (Shell.IsSettingsOpen) return;

            var ctrlDown = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control)
                .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

            if (!ctrlDown) return;

            if (TryHandleShellShortcut(e.Key))
            {
                e.Handled = true;
                return;
            }

            if (e.Key == Windows.System.VirtualKey.N)
            {
                e.Handled = true;
                OnNewChatClick(NavNewChat, new RoutedEventArgs());
            }
            else if (e.Key == Windows.System.VirtualKey.Number1)
            {
                e.Handled = true;
                OnNavClick(NavChat, new RoutedEventArgs());
            }
            else if (e.Key == Windows.System.VirtualKey.Number2)
            {
                e.Handled = true;
                OnNavClick(NavSettings, new RoutedEventArgs());
            }
            else if (e.Key == Windows.System.VirtualKey.Left)
            {
                e.Handled = true;
                NudgeSidebarWidth(-40 * SidebarDragDirection);
            }
            else if (e.Key == Windows.System.VirtualKey.Right)
            {
                e.Handled = true;
                NudgeSidebarWidth(40 * SidebarDragDirection);
            }
        }


    }
}
