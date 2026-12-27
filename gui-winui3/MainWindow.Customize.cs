using Microsoft.UI.Xaml;
using RuApp.Views;

namespace RuApp;

/// <summary>
/// The Customize page (skills and plugins), opened from the sidebar entry under New
/// Chat, from <c>/skills</c> in the composer, and left again for the chat.
/// </summary>
public sealed partial class MainWindow
{
    private CustomizeView? _customizeView;

    /// <summary>
    /// Builds the Customize page on first navigation. Its chat subscriptions live in
    /// InitializeAppAsync so commands can still reach it before the page exists.
    /// </summary>
    private CustomizeView EnsureCustomizeView()
    {
        if (_customizeView is not null) return _customizeView;
        _customizeView = new CustomizeView();
        if (_apiService is not null)
        {
            _customizeView.Initialize(_apiService, () => _chatView?.CurrentWorkspace,
                () => _chatView?.CurrentWorkspaceIsScratch == true);
        }
        _customizeView.UseSkillRequested += OnUseSkillRequested;
        _customizeView.SetActive(false);
        return _customizeView;
    }

    private void OnCustomizeWorkspaceChanged(object? sender, EventArgs e) => _customizeView?.RefreshWorkspace();

    private void DisposeCustomizeView()
    {
        if (_chatView is not null)
        {
            _chatView.CustomizeRequested -= OnChatCustomizeRequested;
            _chatView.CurrentWorkspaceChanged -= OnCustomizeWorkspaceChanged;
        }
        _customizeView?.Dispose();
    }

    private void OnChatCustomizeRequested(object? sender, EventArgs e) =>
        OnNavClick(NavCustomize, new RoutedEventArgs());

    /// <summary>Back to the chat that was open, with the skill's command in the composer.</summary>
    private void OnUseSkillRequested(object? sender, string skillId)
    {
        OnNavClick(NavChat, new RoutedEventArgs());
        _chatView?.InsertSkillCommand(skillId);
    }
}
