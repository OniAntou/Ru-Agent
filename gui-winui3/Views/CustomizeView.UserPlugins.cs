using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using RuAgent.Client;
using RuApp.Services;

namespace RuApp.Views;

/// <summary>
/// The user plugins on the Plugins tab (ADR 0044): one card per plugin with its parts and
/// an enable switch, and a New plugin dialog that scaffolds a local plugin through the Host.
/// The Host owns the list and the enabled set; this view shows it and sends each change.
/// </summary>
public sealed partial class CustomizeView
{
    private PluginsApiClient? _plugins;
    private string? _pluginsRoot;

    private async Task LoadPluginsAsync()
    {
        if (CreatePluginsClient() is not { } client) return;
        var generation = _activationGeneration;
        try
        {
            var list = await client.ListAsync();
            if (_active && generation == _activationGeneration) RenderPlugins(list);
        }
        catch (Exception error) when (error is AgentApiException or HttpRequestException or TaskCanceledException)
        {
            if (PluginsTab.IsChecked == true) ShowStatus("Could not load plugins.", error.Message);
        }
    }

    private async Task UpdatePluginsAsync(PluginSettingsRequest request)
    {
        if (CreatePluginsClient() is not { } client) return;
        try
        {
            RenderPlugins(await client.UpdateAsync(request));
            ShowStatus(null);
        }
        catch (Exception error) when (error is AgentApiException or HttpRequestException or TaskCanceledException)
        {
            ShowStatus(error is AgentApiException api ? api.Message : "Could not change the plugin.", error.Message);
            await LoadPluginsAsync();
        }
    }

    private PluginsApiClient? CreatePluginsClient()
    {
        if (_api is null) return null;
        // One client per bound Host: a reconnected Host is a new session.
        return _plugins ??= _api.CreatePluginsApiClient();
    }

    private void ResetPluginsClient()
    {
        _plugins?.Dispose();
        _plugins = null;
    }

    private void RenderPlugins(PluginListResponse list)
    {
        _pluginsRoot = list.LocalRoot;
        _pluginsById.Clear();
        foreach (var plugin in list.Plugins) _pluginsById[plugin.Id] = plugin;
        PluginsSkippedText.Text = list.Skipped.Count == 0 ? string.Empty : "Not loaded: " + string.Join(" · ", list.Skipped);
        PluginsSkippedText.Visibility = list.Skipped.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        // Until the user picks a view, show the Marketplace when nothing is installed.
        if (!_pluginsModeChosen) SetPluginsMode(list.Plugins.Count == 0 ? "marketplace" : "installed");
        RenderInstalledPlugins();
        FilterMarketplace();
        RefreshOpenDetail();
    }

    private bool _pluginsModeChosen;

    /// <summary>The installed rows that match the search box, or all of them when it is empty.</summary>
    private void RenderInstalledPlugins()
    {
        var query = PluginsSearchBox.Text.Trim();
        PluginsList.Children.Clear();
        foreach (var plugin in _pluginsById.Values.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (query.Length == 0 || MatchesQuery(query, plugin.Name, plugin.Id, plugin.Description))
                PluginsList.Children.Add(PluginCard(plugin));
        }

        var none = PluginsList.Children.Count == 0;
        PluginsEmpty.Visibility = none ? Visibility.Visible : Visibility.Collapsed;
        var nothingInstalled = _pluginsById.Count == 0;
        PluginsEmptyTitle.Text = nothingInstalled ? "No plugins yet" : "Nothing matches";
        PluginsEmptyText.Text = nothingInstalled
            ? "Pick one from the Marketplace. It stays off until you turn it on."
            : "No installed plugin matches the search.";
        PluginsBrowseButton.Visibility = nothingInstalled ? Visibility.Visible : Visibility.Collapsed;
        var on = _pluginsById.Values.Count(item => item.Enabled);
        PluginsSummaryText.Text = nothingInstalled ? string.Empty
            : $"{_pluginsById.Count} installed · {on} on";
        PluginsSummaryText.Visibility = nothingInstalled ? Visibility.Collapsed : Visibility.Visible;
    }

    private static bool MatchesQuery(string query, params string?[] fields) =>
        fields.Any(field => field?.Contains(query, StringComparison.OrdinalIgnoreCase) == true);

    private void SetPluginsMode(string mode)
    {
        _pluginsMode = mode;
        // Picking a list leaves any open plugin page.
        _detailId = null;
        PluginsDetailView.Visibility = Visibility.Collapsed;
        PluginsToolbar.Visibility = Visibility.Visible;
        var market = mode == "marketplace";
        PluginsMarketplaceMode.IsChecked = market;
        PluginsInstalledMode.IsChecked = !market;
        PluginsMarketView.Visibility = market ? Visibility.Visible : Visibility.Collapsed;
        PluginsInstalledView.Visibility = market ? Visibility.Collapsed : Visibility.Visible;
        FilterMarketplace();
    }

    private void OnPluginsModeClick(object sender, RoutedEventArgs e)
    {
        _pluginsModeChosen = true;
        SetPluginsMode(sender is ToggleButton { Tag: string mode } ? mode : "installed");
    }

    private void OnBrowseMarketplaceClick(object sender, RoutedEventArgs e)
    {
        _pluginsModeChosen = true;
        SetPluginsMode("marketplace");
    }

    private void OnPluginsSearchChanged(object sender, TextChangedEventArgs e)
    {
        RenderInstalledPlugins();
        FilterMarketplace();
    }

    /// <summary>Opens chat with the built-in create-plugin skill in the composer.</summary>
    private void OnAskRuForPluginClick(object sender, RoutedEventArgs e) =>
        UseSkillRequested?.Invoke(this, "create-plugin");

    private void OnPluginsPanelSizeChanged(object sender, SizeChangedEventArgs e) => LayoutPluginGrids();

    private void LayoutPluginGrids()
    {
        var width = PluginsPanel.ActualWidth - 16;
        foreach (var grid in _marketGrids) FlowIntoColumns(grid, width, minimumColumnWidth: 360);
    }

    /// <summary>
    /// Lays a grid's visible children out in equal columns, as many as fit without leaving a
    /// short last row, so the entries fill a wide window and stack on a narrow one.
    /// </summary>
    private static void FlowIntoColumns(Grid grid, double width, double minimumColumnWidth)
    {
        var items = grid.Children.OfType<FrameworkElement>().Where(item => item.Visibility == Visibility.Visible).ToList();
        var count = items.Count;
        if (count == 0 || width <= 0) return;
        var columns = (int)Math.Clamp(Math.Floor((width + grid.ColumnSpacing) / (minimumColumnWidth + grid.ColumnSpacing)), 1, count);
        // Prefer even rows (3 -> 3 or 1, 4 -> 4 or 2) over a lone entry on the last row.
        while (columns > 1 && count % columns != 0) columns--;
        var rows = (count + columns - 1) / columns;
        if (grid.ColumnDefinitions.Count != columns || grid.RowDefinitions.Count != rows)
        {
            grid.ColumnDefinitions.Clear();
            grid.RowDefinitions.Clear();
            for (var column = 0; column < columns; column++)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (var row = 0; row < rows; row++)
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        for (var index = 0; index < count; index++)
        {
            Grid.SetColumn(items[index], index % columns);
            Grid.SetRow(items[index], index / columns);
        }
    }

    private static readonly string[] TintPalette = ["#4C8DFF", "#34C38F", "#F5A524", "#9B7BFF", "#2FB8D6", "#E26BA5", "#F0883E"];

    /// <summary>
    /// An installed plugin's icon: the Marketplace's glyph and tint when it came from there, else
    /// a tint picked from the id (stable across runs) so the same plugin always looks the same.
    /// </summary>
    private Border InstalledTile(PluginItem plugin) => IconTile(StyleFor(plugin), 44, 0.22);

    private BundledPlugin StyleFor(PluginItem plugin)
    {
        _catalogView ??= BundledPluginCatalog.Layout();
        var known = _catalogView.Groups.SelectMany(group => group.Plugins).FirstOrDefault(item => item.Id == plugin.Id);
        // An installed copy carries its own logo.svg; the catalog supplies glyph and tint when it is a Marketplace plugin.
        return (known ?? new BundledPlugin(plugin.Id, plugin.Name, null, null, string.Empty, false, false,
            BundledPluginCatalog.DefaultGlyph, TintPalette[plugin.Id.Sum(character => character) % TintPalette.Length], [], null))
            with { Logo = BundledPluginCatalog.LogoFile(plugin.Directory) };
    }

    private FrameworkElement PluginCard(PluginItem plugin)
    {
        var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        title.Children.Add(Text(plugin.Name, 13.5, "RuInkBrush", bold: true));
        if (!string.IsNullOrWhiteSpace(plugin.Version)) title.Children.Add(Text("v" + plugin.Version, 11.5, "RuMutedBrush"));

        var details = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        details.Children.Add(title);
        if (!string.IsNullOrWhiteSpace(plugin.Description))
            details.Children.Add(Text(plugin.Description, 12.5, "RuMutedBrush", wrap: true));

        var parts = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 4, 0, 0) };
        if (plugin.HasSkills) parts.Children.Add(Chip("Skills", "RuInkBrush"));
        if (plugin.HasInstructions) parts.Children.Add(Chip("Instructions", "RuInkBrush"));
        if (plugin.HasHooks || plugin.HasMcpServers)
        {
            var runs = plugin.HasHooks && plugin.HasMcpServers ? "Hooks and MCP" : plugin.HasHooks ? "Hooks" : "MCP";
            parts.Children.Add(plugin.Consent switch
            {
                "approved" => Chip($"{runs} · approved", "RuInkBrush"),
                "changed" => Chip($"{runs} · changed, review again", "RuWarningBrush"),
                _ => Chip($"{runs} · needs approval", "RuWarningBrush"),
            });
        }

        parts.Children.Add(Chip(plugin.Source == "managed" ? "Installed" : "Local", "RuMutedBrush"));
        details.Children.Add(parts);
        foreach (var note in plugin.Diagnostics)
            details.Children.Add(Text(note, 12, "RuWarningBrush", wrap: true));
        if (plugin.Consent != "not_needed")
        {
            var review = new HyperlinkButton
            {
                Content = plugin.NeedsConsent ? "Review commands" : "View commands",
                Style = (Style)Application.Current.Resources["RuLinkStyle"],
                Padding = new Thickness(0),
                Tag = plugin,
            };
            AutomationProperties.SetName(review, $"Review the commands of the {plugin.Name} plugin");
            review.Click += OnReviewPluginCommandsClick;
            details.Children.Add(review);
        }

        var toggle = new ToggleSwitch
        {
            IsOn = plugin.Enabled,
            OnContent = string.Empty,
            OffContent = string.Empty,
            MinWidth = 0,
            VerticalAlignment = VerticalAlignment.Center,
            Tag = plugin.Id,
        };
        AutomationProperties.SetName(toggle, $"Use the {plugin.Name} plugin");
        toggle.Toggled += OnPluginToggled;

        var open = new Button
        {
            Style = (Style)Application.Current.Resources["RuToolbarButtonStyle"],
            Padding = new Thickness(8, 6, 8, 6),
            VerticalAlignment = VerticalAlignment.Center,
            Tag = plugin.Directory,
            Content = new FontIcon { Glyph = "", FontSize = AppearanceResources.ScaleFont(13) },
        };
        ToolTipService.SetToolTip(open, "Open the plugin's folder");
        AutomationProperties.SetName(open, $"Open the {plugin.Name} plugin folder");
        open.Click += OnOpenPluginFolderClick;

        var remove = new Button
        {
            Style = (Style)Application.Current.Resources["RuToolbarButtonStyle"],
            Padding = new Thickness(8, 6, 8, 6),
            VerticalAlignment = VerticalAlignment.Center,
            Tag = plugin,
            Content = new FontIcon { Glyph = "\uE74D", FontSize = AppearanceResources.ScaleFont(13) },
        };
        ToolTipService.SetToolTip(remove, "Remove this plugin");
        AutomationProperties.SetName(remove, $"Remove the {plugin.Name} plugin");
        remove.Click += OnRemovePluginClick;

        var icon = InstalledTile(plugin);
        icon.VerticalAlignment = VerticalAlignment.Top;

        var row = new Grid { ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(details, 1);
        Grid.SetColumn(open, 2);
        Grid.SetColumn(remove, 3);
        Grid.SetColumn(toggle, 4);
        row.Children.Add(icon);
        row.Children.Add(details);
        row.Children.Add(open);
        row.Children.Add(remove);
        row.Children.Add(toggle);
        var card = new Border
        {
            Padding = new Thickness(12, 12, 12, 12),
            CornerRadius = (CornerRadius)Application.Current.Resources["AppCardCornerRadius"],
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            Background = Brush("RuSurfaceBrush"),
            Margin = new Thickness(0, 0, 0, 8),
            Tag = plugin,
            Child = row,
        };
        // The whole row opens the plugin page; its own buttons and switch keep their clicks.
        card.PointerEntered += (_, _) => card.BorderBrush = Brush("RuAccentBrush");
        card.PointerExited += (_, _) => card.BorderBrush = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        card.Tapped += OnInstalledRowTapped;
        return card;
    }

    private void OnInstalledRowTapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
    {
        if (e.OriginalSource is FrameworkElement source && IsInsideButton(source)) return;
        if (sender is FrameworkElement { Tag: PluginItem plugin }) OpenPluginDetail(DetailFor(plugin));
    }

    private static TextBlock Text(string text, double size, string brush, bool bold = false, bool wrap = false) => new()
    {
        Text = text,
        FontSize = size,
        FontFamily = (FontFamily)Application.Current.Resources["RuUiFontFamily"],
        FontWeight = bold ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
        Foreground = Brush(brush),
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    private static Border Chip(string text, string brush) => new()
    {
        Padding = new Thickness(8, 2, 8, 2),
        CornerRadius = (CornerRadius)Application.Current.Resources["AppControlCornerRadius"],
        Background = Brush("RuSurfaceBrush"),
        Child = Text(text, 11.5, brush),
    };

    private readonly Dictionary<string, PluginItem> _pluginsById = new(StringComparer.Ordinal);

    private async void OnPluginToggled(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not ToggleSwitch { Tag: string id } toggle) return;
            toggle.IsEnabled = false;
            // Turning on a plugin whose commands wait on consent asks first, showing exactly them.
            if (toggle.IsOn && _pluginsById.TryGetValue(id, out var plugin) && plugin.NeedsConsent)
            {
                var choice = await AskPluginConsentAsync(plugin, turningOn: true);
                if (choice == PluginConsentChoice.Cancel)
                {
                    await LoadPluginsAsync();
                    return;
                }

                if (choice == PluginConsentChoice.Allow)
                    await UpdatePluginsAsync(new PluginSettingsRequest("approve", id, Digest: plugin.Digest));
            }

            // The program a plugin runs is downloaded only now, after the user approved exactly that download,
            // and only when it is missing or damaged.
            if (toggle.IsOn && _pluginsById.TryGetValue(id, out var approved) && approved is { Consent: "approved", NeedsRuntime: true }
                && !await InstallPluginRuntimeAsync(approved))
            {
                await LoadPluginsAsync();
                return;
            }

            await UpdatePluginsAsync(new PluginSettingsRequest("set_enabled", id, Enabled: toggle.IsOn));
        }
        catch (Exception error)
        {
            GuiDiagnosticWriter.AppendTraceLine($"[Customize] Plugin toggle failed: {error.GetType().Name}");
        }
    }

    /// <summary>Asks the Host to download and check the program an approved plugin needs; false when it could not.</summary>
    private async Task<bool> InstallPluginRuntimeAsync(PluginItem plugin)
    {
        if (CreatePluginsClient() is not { } client) return false;
        var runtime = plugin.Runtimes!.First(item => item.State != "ready");
        ShowStatus($"Downloading {runtime.Title} {runtime.Version} ({Math.Max(1, runtime.Bytes / (1024 * 1024))} MB) and checking it…");
        try
        {
            RenderPlugins(await client.UpdateAsync(new PluginSettingsRequest("install_runtime", plugin.Id)));
            ShowStatus($"Downloaded and checked {runtime.Title} {runtime.Version}.");
            return true;
        }
        catch (Exception error) when (error is AgentApiException or HttpRequestException or TaskCanceledException)
        {
            ShowStatus(error is AgentApiException api ? api.Message : "Could not download the program.", error.Message);
            return false;
        }
    }

    private async void OnReviewPluginCommandsClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not FrameworkElement { Tag: PluginItem plugin }) return;
            var choice = await AskPluginConsentAsync(plugin, turningOn: false);
            if (choice == PluginConsentChoice.Allow)
                await UpdatePluginsAsync(new PluginSettingsRequest("approve", plugin.Id, Digest: plugin.Digest));
            else if (choice == PluginConsentChoice.Revoke)
                await UpdatePluginsAsync(new PluginSettingsRequest("revoke", plugin.Id));
        }
        catch (Exception error)
        {
            GuiDiagnosticWriter.AppendTraceLine($"[Customize] Plugin review failed: {error.GetType().Name}");
        }
    }

    private enum PluginConsentChoice { Cancel, Allow, WithoutCommands, Revoke }

    /// <summary>
    /// Shows what turning the plugin on does, as the Host read it, and asks for consent: the program it
    /// downloads (where from, how it is checked, where it is kept) and every command it would run. The approval
    /// sent back carries the digest of exactly this list.
    /// </summary>
    private async Task<PluginConsentChoice> AskPluginConsentAsync(PluginItem plugin, bool turningOn)
    {
        // No fixed width: the cards fill the dialog, whatever width the window gives it.
        var body = new StackPanel { Spacing = 14, HorizontalAlignment = HorizontalAlignment.Stretch };

        var header = new Grid { ColumnSpacing = 14 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var intro = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        intro.Children.Add(Text($"{plugin.Name} wants to run programs on your PC", 14, "RuInkBrush", bold: true, wrap: true));
        intro.Children.Add(Text(plugin.Consent == "changed"
            ? "Its commands changed since you approved them, so they are paused."
            : "Ru will do the following as you, without asking again for each command.", 12.5, plugin.Consent == "changed" ? "RuWarningBrush" : "RuMutedBrush", wrap: true));
        Grid.SetColumn(intro, 1);
        header.Children.Add(InstalledTile(plugin));
        header.Children.Add(intro);
        body.Children.Add(header);

        var runtimes = plugin.Runtimes?.Where(item => item.Sha256 is not null).ToList() ?? [];
        foreach (var runtime in runtimes)
        {
            var facts = new StackPanel { Spacing = 8 };
            facts.Children.Add(Fact("From", runtime.Source ?? "—"));
            facts.Children.Add(Fact("Checked", runtime.Signer is null
                ? $"SHA-256 {runtime.Sha256![..16]}… (its publisher does not code-sign, so this is the only check)"
                : $"SHA-256 {runtime.Sha256![..16]}…, and every program signed by {runtime.Signer}"));
            facts.Children.Add(Fact("Saved to", runtime.Directory ?? "—"));
            body.Children.Add(DetailSection("\uE896", $"Download {runtime.Title} {runtime.Version} · {Math.Max(1, runtime.Bytes / (1024 * 1024))} MB", "RuAccentBrush", facts));
        }

        // Servers get a card of their own; hooks and anything the Host described only as text stay as lines.
        var servers = plugin.Servers ?? [];
        var lines = (plugin.Executable ?? [])
            .Where(line => !(runtimes.Count > 0 && line.StartsWith("Downloads ", StringComparison.Ordinal))
                && !(servers.Count > 0 && line.StartsWith("MCP server ", StringComparison.Ordinal)))
            .ToList();
        if (servers.Count > 0 || lines.Count > 0)
        {
            var list = new StackPanel { Spacing = 14 };
            foreach (var server in servers) list.Children.Add(ServerSummary(server));
            foreach (var line in lines) list.Children.Add(CodeBlock(line));
            body.Children.Add(DetailSection("\uE7BA", servers.Count + lines.Count == 1 ? "Runs on your PC" : "Run on your PC", "RuWarningBrush", list));
        }

        var note = new Grid { ColumnSpacing = 8 };
        note.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        note.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var lockIcon = new FontIcon { Glyph = "\uE72E", FontSize = AppearanceResources.ScaleFont(12), Foreground = Brush("RuMutedBrush"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
        var noteText = Text("Only allow plugins you trust. If the plugin changes these later, they stop until you approve again. Tool calls still follow your permission preset.",
            12, "RuMutedBrush", wrap: true);
        Grid.SetColumn(noteText, 1);
        note.Children.Add(lockIcon);
        note.Children.Add(noteText);
        body.Children.Add(note);

        var approved = plugin.Consent == "approved";
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = turningOn ? $"Turn on {plugin.Name}?" : $"Commands of {plugin.Name}",
            Content = new ScrollViewer
            {
                MaxHeight = 480,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = new Grid { Padding = new Thickness(0, 0, 16, 0), Children = { body } },
            },
            PrimaryButtonText = approved ? string.Empty : turningOn ? (plugin.NeedsRuntime ? "Allow and download" : "Allow and turn on") : "Allow",
            SecondaryButtonText = turningOn ? "Without commands" : approved ? "Stop allowing" : string.Empty,
            CloseButtonText = turningOn ? "Cancel" : "Close",
            DefaultButton = ContentDialogButton.Close,
        };
        // A wider dialog than the default 548 px, so paths and hashes wrap less.
        dialog.Resources["ContentDialogMaxWidth"] = 720.0;
        return await ContentDialogGate.ShowAsync(dialog) switch
        {
            ContentDialogResult.Primary => PluginConsentChoice.Allow,
            ContentDialogResult.Secondary => turningOn ? PluginConsentChoice.WithoutCommands : PluginConsentChoice.Revoke,
            _ => PluginConsentChoice.Cancel,
        };
    }

    /// <summary>One MCP server in plain terms: the command a person would recognise, then the details.</summary>
    private static FrameworkElement ServerSummary(PluginServerItem server)
    {
        var stack = new StackPanel { Spacing = 8 };
        var command = $"{Path.GetFileName(server.Command)} {string.Join(' ', server.Args ?? [])}".TrimEnd();
        stack.Children.Add(CodeBlock(command));
        var facts = new StackPanel { Spacing = 6 };
        facts.Children.Add(Fact("Server", server.Name));
        facts.Children.Add(Fact("Program", server.Command));
        if (server.Env is { Count: > 0 } env) facts.Children.Add(Fact("Environment", string.Join(", ", env) + " (values are not shown)"));
        stack.Children.Add(facts);
        return stack;
    }

    private void OnOpenPluginFolderClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string directory }) OpenFolder(directory);
    }

    private void OnOpenPluginsFolderClick(object sender, RoutedEventArgs e)
    {
        if (_pluginsRoot is null) return;
        try { Directory.CreateDirectory(_pluginsRoot); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return; }
        OpenFolder(_pluginsRoot);
    }

    private static void OpenFolder(string directory)
    {
        if (!Directory.Exists(directory)) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{directory}\"") { UseShellExecute = false })?.Dispose();
        }
        catch (Exception error)
        {
            GuiDiagnosticWriter.AppendTraceLine($"[Customize] Open folder failed: {error.GetType().Name}");
        }
    }

    private async void OnNewPluginClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var name = new TextBox { Header = "Name", PlaceholderText = "My team rules", MaxLength = 64, IsSpellCheckEnabled = false };
            var id = new TextBox { Header = "Id", PlaceholderText = "my-team-rules", MaxLength = 24, IsSpellCheckEnabled = false };
            var description = new TextBox { Header = "Description (optional)", MaxLength = 512, TextWrapping = TextWrapping.Wrap, IsSpellCheckEnabled = false };
            var instructions = new CheckBox { Content = "Instructions (AGENTS.md)", IsChecked = true };
            var skill = new CheckBox { Content = "An example skill", IsChecked = true };
            var error = Text(string.Empty, 12, "RuDangerBrush", wrap: true);
            bool idEdited = false;
            name.TextChanged += (_, _) => { if (!idEdited) id.Text = SuggestPluginId(name.Text); };
            id.TextChanged += (_, _) => idEdited = id.FocusState != FocusState.Unfocused;

            var form = new StackPanel { Spacing = 12, MinWidth = 380 };
            form.Children.Add(name);
            form.Children.Add(id);
            form.Children.Add(description);
            form.Children.Add(Text("Start with", 12.5, "RuMutedBrush"));
            form.Children.Add(instructions);
            form.Children.Add(skill);
            form.Children.Add(error);

            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "New plugin",
                Content = form,
                PrimaryButtonText = "Create",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
            };
            dialog.PrimaryButtonClick += (_, args) =>
            {
                if (string.IsNullOrWhiteSpace(name.Text)) { error.Text = "Give the plugin a name."; args.Cancel = true; }
                else if (!RuAgent.Protocol.UserPlugins.IsValidId(id.Text))
                { error.Text = "The id is 1 to 24 lowercase letters, digits or dashes, starting with a letter."; args.Cancel = true; }
            };
            if (await ContentDialogGate.ShowAsync(dialog) != ContentDialogResult.Primary) return;

            await UpdatePluginsAsync(new PluginSettingsRequest("create", id.Text, Name: name.Text.Trim(),
                Description: description.Text, WithInstructions: instructions.IsChecked == true, WithSkill: skill.IsChecked == true));
            if (_pluginsRoot is not null) OpenFolder(Path.Combine(_pluginsRoot, id.Text));
        }
        catch (Exception error)
        {
            GuiDiagnosticWriter.AppendTraceLine($"[Customize] New plugin failed: {error.GetType().Name}");
        }
    }

    private async void OnInstallPluginPackageClick(object sender, RoutedEventArgs e)
    {
        try
        {
            bool update = sender is FrameworkElement { Tag: "update" };
            var url = new TextBox
            {
                Header = "GitHub folder URL, pinned to a commit",
                PlaceholderText = "https://github.com/owner/repo/tree/<40-character commit>/plugins/my-plugin",
                MinWidth = 460,
                IsSpellCheckEnabled = false,
            };
            var form = new StackPanel { Spacing = 12 };
            form.Children.Add(url);
            form.Children.Add(Text(update
                ? "Replaces a plugin Ru installed from the same repository and folder, if you have not changed its files. If its commands changed, they stay paused until you allow them again."
                : "Ru downloads only that folder at that exact commit and runs nothing while installing. The plugin stays off until you turn it on, and any commands it has wait for your approval.",
                12, "RuMutedBrush", wrap: true));
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = update ? "Update a plugin from GitHub" : "Install a plugin from GitHub",
                Content = form,
                PrimaryButtonText = update ? "Update" : "Install",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
            };
            if (await ContentDialogGate.ShowAsync(dialog) != ContentDialogResult.Primary || string.IsNullOrWhiteSpace(url.Text)) return;
            await InstallPluginPackageAsync(url.Text.Trim(), update);
        }
        catch (Exception error)
        {
            GuiDiagnosticWriter.AppendTraceLine($"[Customize] Plugin install failed: {error.GetType().Name}");
        }
    }

    /// <summary>
    /// Copies a plugin draft (for example one Ru wrote with the create-plugin skill) into your
    /// plugins. It is added switched off; turning it on asks before any of its commands run.
    /// </summary>
    private async void OnImportPluginClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var folder = await AskAsync("Add a plugin from a folder", "Full path of a folder with ru-plugin.json", "Add");
            if (folder is not null) await ImportPluginAsync(folder);
        }
        catch (Exception error)
        {
            GuiDiagnosticWriter.AppendTraceLine($"[Customize] Plugin import failed: {error.GetType().Name}");
        }
    }

    private async Task ImportPluginAsync(string folder)
    {
        if (CreatePluginsClient() is not { } client) return;
        ShowStatus("Adding the plugin…");
        try
        {
            RenderPlugins(await client.ImportAsync(folder));
            ShowStatus("Added the plugin. Turn it on when you are ready.");
        }
        catch (Exception error) when (error is AgentApiException or HttpRequestException or TaskCanceledException)
        {
            ShowStatus(error is AgentApiException api ? api.Message : "Could not add the plugin.", error.Message);
        }
    }

    private async Task InstallPluginPackageAsync(string sourceUrl, bool update)
    {
        if (CreatePluginsClient() is not { } client) return;
        ShowStatus(update ? "Updating the plugin…" : "Installing the plugin…");
        try
        {
            var result = await client.InstallPackageAsync(sourceUrl, update);
            RenderPlugins(result);
            var receipt = result.Receipt!;
            ShowStatus($"{(receipt.Action == "updated" ? "Updated" : "Installed")} {receipt.Name} at commit {receipt.Commit[..7]}. Turn it on when you are ready.");
        }
        catch (Exception error) when (error is AgentApiException or HttpRequestException or TaskCanceledException)
        {
            ShowStatus(error is AgentApiException api ? api.Message : "Could not install the plugin.", error.Message);
        }
    }

    /// <summary>A valid plugin id from a display name: lowercase ASCII, dashes, at most 24 characters.</summary>
    internal static string SuggestPluginId(string name)
    {
        var builder = new System.Text.StringBuilder();
        foreach (var character in name.Trim().ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD))
        {
            if (character is >= 'a' and <= 'z' or >= '0' and <= '9') builder.Append(character);
            else if (character == 'đ') builder.Append('d');
            else if (char.IsWhiteSpace(character) || character is '-' or '_' or '.')
            {
                if (builder.Length > 0 && builder[^1] != '-') builder.Append('-');
            }
        }

        var id = builder.ToString().Trim('-');
        while (id.Length > 0 && !char.IsAsciiLetter(id[0])) id = id[1..];
        if (id.Length > 24) id = id[..24].TrimEnd('-');
        return id;
    }
}
