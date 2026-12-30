using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using RuApp.Services;

namespace RuApp.Controls;

public sealed partial class AgentSidePanelControl
{
    private bool _subagentsChipHovered;
    public event EventHandler? SubagentsChanged;
    /// <summary>A child to read in the chat's main view; the argument is its agent id.</summary>
    public event EventHandler<string>? SubagentMainViewRequested;
    /// <summary>The client and root the panel observes, for a main-view reader of the same family.</summary>
    public (RuApp.Services.ISubagentClient? Client, string Root) SubagentBinding => (SubagentBrowser.Client, SubagentBrowser.Root);
    public bool HasSubagents => SubagentBrowser.RefreshFailed || (SubagentBrowser.Snapshot is { } snapshot &&
        (snapshot.Agents.Count > 0 || snapshot.Preparations.Count > 0 || snapshot.UnavailableAttempts > 0));
    public string SubagentNotice { get; private set; } = "";
    private SubagentRow[] _cardSubagents = [];

    private void InitializeSubagents()
    {
        SubagentBrowser.SnapshotChanged += OnSubagentSnapshotChanged;
        SubagentBrowser.CloseRequested += OnSubagentCloseRequested;
        SubagentBrowser.OpenInMainViewRequested += OnSubagentOpenInMainViewRequested;
    }

    private void OnSubagentOpenInMainViewRequested(object? sender, string agentId) => SubagentMainViewRequested?.Invoke(this, agentId);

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
        var snapshot = SubagentBrowser.Snapshot;
        var rows = SubagentPresentation.CardRows(snapshot);
        // Snapshots also change for usage; rebuilding unchanged rows would restart their spinners.
        if (rows.Length != _cardSubagents.Length || !rows.Zip(_cardSubagents).All(pair => pair.First.SameState(pair.Second)))
        {
            _cardSubagents = rows;
            CardSubagentsList.ItemsSource = rows;
        }
        CardSubagentsList.Visibility = rows.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        SubagentNotice = SubagentPresentation.ObserverNotice(snapshot, SubagentBrowser.RefreshFailed);
        CardSubagentsNotice.Text = SubagentNotice;
        CardSubagentsNotice.Visibility = SubagentNotice.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(CardSubagentsRow,
            SubagentNotice.Length > 0 ? "View subagents. " + SubagentNotice : "View subagents");
        SubagentsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnCardSubagentsRowClick(object sender, RoutedEventArgs e) => OpenPanelTab(SidePanelTabKind.Subagents);
    private async void OnCardSubagentClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string agentId }) return;
        // The tab comes on screen first, so the detail can take focus.
        OpenPanelTab(SidePanelTabKind.Subagents);
        await SubagentBrowser.OpenAgentAsync(agentId);
    }
    private void OnSubagentsTabClick(object sender, RoutedEventArgs e) => TabActivated?.Invoke(this, SidePanelTabKind.Subagents);
    private void OnSubagentsTabCloseClick(object sender, RoutedEventArgs e) => TabClosed?.Invoke(this, SidePanelTabKind.Subagents);
    private void OnSubagentCloseRequested(object? sender, EventArgs e) => CollapseRequested?.Invoke(this, EventArgs.Empty);

    public void DisposeSubagents()
    {
        SubagentBrowser.SnapshotChanged -= OnSubagentSnapshotChanged;
        SubagentBrowser.CloseRequested -= OnSubagentCloseRequested;
        SubagentBrowser.OpenInMainViewRequested -= OnSubagentOpenInMainViewRequested;
        SubagentBrowser.Dispose();
    }
}
