using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using RuApp.Services;

namespace RuApp.Controls;

public sealed partial class AgentSidePanelControl
{
    private bool _subagentsChipHovered;
    public event EventHandler? SubagentsChanged;
    /// <summary>A detached child finished with an unapplied result (ADR 0045).</summary>
    public event EventHandler<string>? BackgroundResultReady;
    /// <summary>A child to read in the chat's main view; the argument is its agent id.</summary>
    public event EventHandler<string>? SubagentMainViewRequested;
    /// <summary>The client and root the panel observes, for a main-view reader of the same family.</summary>
    public (RuApp.Services.ISubagentClient? Client, string Root) SubagentBinding => (SubagentBrowser.Client, SubagentBrowser.Root);
    public bool HasSubagents => SubagentBrowser.RefreshFailed || (SubagentBrowser.Snapshot is { } snapshot &&
        (snapshot.Agents.Count > 0 || snapshot.Preparations.Count > 0 || snapshot.UnavailableAttempts > 0));
    public string SubagentSummary { get; private set; } = "No subagents yet";

    private void InitializeSubagents()
    {
        SubagentBrowser.SnapshotChanged += OnSubagentSnapshotChanged;
        SubagentBrowser.BackgroundResultReady += OnBackgroundResultReady;
        SubagentBrowser.CloseRequested += OnSubagentCloseRequested;
        SubagentBrowser.OpenInMainViewRequested += OnSubagentOpenInMainViewRequested;
    }

    private void OnSubagentOpenInMainViewRequested(object? sender, string agentId) => SubagentMainViewRequested?.Invoke(this, agentId);

    private void OnBackgroundResultReady(object? sender, string title) => BackgroundResultReady?.Invoke(this, title);

    public void BindSubagents(ISubagentClient? client, string? root) => SubagentBrowser.Bind(client, root);
    /// <summary>The chat's message templates, so a subagent's conversation reads like the main one.</summary>
    public void SetSubagentTranscriptTemplates(Microsoft.UI.Xaml.Controls.DataTemplateSelector selector) =>
        SubagentBrowser.TranscriptTemplateSelector = selector;
    public void NotifySubagentsChanged(string rootRunId) => SubagentBrowser.NotifyChanged(rootRunId);
    /// <summary>The chat's provider catalogs, for the subagent composer's model and reasoning pickers.</summary>
    public void SetSubagentModelCatalog(ISubagentModelCatalog catalog) => SubagentBrowser.ModelCatalog = catalog;
    public void SetSubagentOverlay(bool overlay) => FullscreenButton.Visibility = overlay ? Visibility.Collapsed : Visibility.Visible;

    private void OnSubagentSnapshotChanged(object? sender, EventArgs e)
    {
        var agents = SubagentBrowser.Snapshot?.Agents;
        var rows = agents?.Select(agent => SubagentPresentation.Row(agent)).ToArray() ?? [];
        SubagentSummary = SubagentPresentation.ObserverSummary(SubagentBrowser.Snapshot, SubagentBrowser.RefreshFailed);
        CardSubagentsSummary.Text = SubagentSummary;
        CardSubagentsSummary.Visibility = HasSubagents ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(CardSubagentsRow, "View subagents, " + SubagentSummary);
        CardSubagentGlyphs.Children.Clear();
        CardSubagentGlyphs.Visibility = rows.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var row in rows.OrderBy(r => r.Group).Take(4))
            CardSubagentGlyphs.Children.Add(new SubagentGlyph { AgentId = row.AgentId, Role = row.Role, Width = 24, Height = 24 });
        SubagentsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnCardSubagentsRowClick(object sender, RoutedEventArgs e) => OpenPanelTab(SidePanelTabKind.Subagents);
    private void OnSubagentsTabClick(object sender, RoutedEventArgs e) => TabActivated?.Invoke(this, SidePanelTabKind.Subagents);
    private void OnSubagentsTabCloseClick(object sender, RoutedEventArgs e) => TabClosed?.Invoke(this, SidePanelTabKind.Subagents);
    private void OnSubagentCloseRequested(object? sender, EventArgs e) => CollapseRequested?.Invoke(this, EventArgs.Empty);

    public void DisposeSubagents()
    {
        SubagentBrowser.SnapshotChanged -= OnSubagentSnapshotChanged;
        SubagentBrowser.BackgroundResultReady -= OnBackgroundResultReady;
        SubagentBrowser.CloseRequested -= OnSubagentCloseRequested;
        SubagentBrowser.OpenInMainViewRequested -= OnSubagentOpenInMainViewRequested;
        SubagentBrowser.Dispose();
    }
}
