using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RuAgent.Client;
using RuApp.Services;

namespace RuApp.Views;

/// <summary>
/// The plugin page (ADR 0044): one plugin on its own page inside the Plugins tab, reached from a
/// Marketplace card or an installed row, with Back to return. It shows what the plugin holds, read
/// from its own files, the commands it would run, and the actions that fit its state: Add before it
/// is installed; the switch, Remove and its folder after.
/// </summary>
public sealed partial class CustomizeView
{
    private const double DetailNarrowWidth = 860;

    private sealed record PluginDetail(
        string Id,
        string Name,
        string? Description,
        string? Version,
        string Directory,
        BundledPlugin Style,
        IReadOnlyList<string> Commands,
        string? Setup,
        bool HasSkills,
        bool HasInstructions,
        BundledPlugin? Bundled,
        PluginItem? Installed);

    private string _pluginsMode = "installed";
    private string? _detailId;
    private Grid? _detailGrid;
    private StackPanel? _detailMain;
    private StackPanel? _detailSide;

    private PluginDetail DetailFor(BundledPlugin plugin)
    {
        _pluginsById.TryGetValue(plugin.Id, out var installed);
        return new PluginDetail(plugin.Id, plugin.Name, plugin.Description, plugin.Version, installed?.Directory ?? plugin.Directory,
            plugin, installed?.Executable is { Count: > 0 } running ? running : plugin.Commands, plugin.Setup,
            plugin.HasSkills, plugin.HasInstructions, plugin, installed);
    }

    private PluginDetail DetailFor(PluginItem plugin)
    {
        _catalogView ??= BundledPluginCatalog.Layout();
        var bundled = _catalogView.Groups.SelectMany(group => group.Plugins).FirstOrDefault(item => item.Id == plugin.Id);
        return new PluginDetail(plugin.Id, plugin.Name, plugin.Description, plugin.Version, plugin.Directory, StyleFor(plugin),
            plugin.Executable ?? [], bundled?.Setup, plugin.HasSkills, plugin.HasInstructions, bundled, plugin);
    }

    private void OpenPluginDetail(PluginDetail detail)
    {
        ShowPluginDetail(detail);
        PluginsPanel.ChangeView(null, 0, null, disableAnimation: true);
    }

    private void ShowPluginDetail(PluginDetail detail)
    {
        _detailId = detail.Id;
        PluginDetailBody.Children.Clear();
        PluginDetailBody.Children.Add(DetailHeader(detail));
        PluginDetailBody.Children.Add(DetailColumns(detail));
        PluginsToolbar.Visibility = Visibility.Collapsed;
        PluginsInstalledView.Visibility = Visibility.Collapsed;
        PluginsMarketView.Visibility = Visibility.Collapsed;
        PluginsDetailView.Visibility = Visibility.Visible;
        LayoutDetailColumns();
    }

    /// <summary>Leaves the plugin page for the list the user came from.</summary>
    private void ClosePluginDetail()
    {
        _detailId = null;
        PluginDetailBody.Children.Clear();
        PluginsDetailView.Visibility = Visibility.Collapsed;
        PluginsToolbar.Visibility = Visibility.Visible;
        SetPluginsMode(_pluginsMode);
    }

    /// <summary>Redraws an open plugin page after the list changed, so its switch and chips stay true.</summary>
    private void RefreshOpenDetail()
    {
        if (_detailId is not { } id) return;
        if (_pluginsById.TryGetValue(id, out var installed)) ShowPluginDetail(DetailFor(installed));
        else if (_catalogView?.Groups.SelectMany(group => group.Plugins).FirstOrDefault(item => item.Id == id) is { } bundled)
            ShowPluginDetail(DetailFor(bundled));
        else ClosePluginDetail();
    }

    private void OnPluginsBackClick(object sender, RoutedEventArgs e) => ClosePluginDetail();

    private void OnPluginDetailSizeChanged(object sender, SizeChangedEventArgs e) => LayoutDetailColumns();

    /// <summary>Two columns when there is room; the side cards drop below the main ones when narrow.</summary>
    private void LayoutDetailColumns()
    {
        if (_detailGrid is null || _detailMain is null || _detailSide is null) return;
        var narrow = PluginsPanel.ActualWidth < DetailNarrowWidth;
        _detailGrid.ColumnDefinitions[1].Width = narrow ? new GridLength(0) : new GridLength(340);
        _detailGrid.ColumnSpacing = narrow ? 0 : 20;
        Grid.SetColumn(_detailSide, narrow ? 0 : 1);
        Grid.SetRow(_detailSide, narrow ? 1 : 0);
        _detailSide.Margin = narrow ? new Thickness(0, 16, 0, 0) : new Thickness(0);
    }

    private FrameworkElement DetailHeader(PluginDetail detail)
    {
        var tint = TintColor(detail.Style.Tint);
        var panel = new Border
        {
            CornerRadius = Services.UiCornerRadius.Modal,
            Padding = new Thickness(36, 32, 36, 30),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(WithAlpha(tint, 0x44)),
            Background = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 0),
                EndPoint = new Windows.Foundation.Point(1, 1),
                GradientStops =
                {
                    new GradientStop { Color = WithAlpha(tint, 0x52), Offset = 0 },
                    new GradientStop { Color = WithAlpha(tint, 0x16), Offset = 0.6 },
                    new GradientStop { Color = WithAlpha(tint, 0x06), Offset = 1 },
                },
            },
        };

        var text = new StackPanel { Spacing = 10, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
        var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        title.Children.Add(Text(detail.Name, 32, "RuInkBrush", bold: true));
        if (!string.IsNullOrWhiteSpace(detail.Version))
        {
            var version = Chip("v" + detail.Version, "RuMutedBrush");
            version.VerticalAlignment = VerticalAlignment.Center;
            title.Children.Add(version);
        }

        text.Children.Add(title);
        if (detail.Bundled?.Credits is { } credits) text.Children.Add(AuthorLine(credits));
        if (!string.IsNullOrWhiteSpace(detail.Description))
        {
            var description = Text(detail.Description, 14, "RuMutedBrush", wrap: true);
            description.MaxWidth = 640;
            text.Children.Add(description);
        }

        var strip = CapabilityStrip(detail, tint);
        if (strip.Children.Count > 0) text.Children.Add(strip);
        text.Children.Add(DetailActions(detail));

        var layout = new Grid { ColumnSpacing = 28 };
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var tile = IconTile(detail.Style, 112, 0.3);
        tile.VerticalAlignment = VerticalAlignment.Top;
        Grid.SetColumn(text, 1);
        layout.Children.Add(tile);
        layout.Children.Add(text);
        // Rings on the right keep a wide banner from looking empty; they drop out when the page is narrow.
        var rings = HeroCollage(detail.Style, tint, []);
        Grid.SetColumn(rings, 2);
        layout.Children.Add(rings);
        panel.Child = layout;
        panel.SizeChanged += (_, args) => rings.Visibility = args.NewSize.Width >= 980 ? Visibility.Visible : Visibility.Collapsed;
        return panel;
    }

    /// <summary>"by Author · MIT licence": the name links to the author's site when the catalog gave one.</summary>
    private static FrameworkElement AuthorLine(BundledCredits credits)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        var by = Text("by", 13, "RuMutedBrush");
        by.VerticalAlignment = VerticalAlignment.Center;
        line.Children.Add(by);
        if (credits.AuthorUrl is { } url) line.Children.Add(Link(credits.Author, url, 13));
        else line.Children.Add(Text(credits.Author, 13, "RuInkBrush", bold: true));
        if (!string.IsNullOrWhiteSpace(credits.License))
        {
            var licence = Text("·  " + credits.License + " licence", 13, "RuMutedBrush");
            licence.VerticalAlignment = VerticalAlignment.Center;
            line.Children.Add(licence);
        }

        return line;
    }

    /// <summary>A compact accent link with a small arrow, so it reads as a link and opens in the browser.</summary>
    private static HyperlinkButton Link(string label, string url, double size = 12.5)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        content.Children.Add(new TextBlock { Text = label, FontSize = size, TextWrapping = TextWrapping.Wrap });
        content.Children.Add(new FontIcon { Glyph = "\uE8A7", FontSize = size - 3, VerticalAlignment = VerticalAlignment.Center });
        var link = new HyperlinkButton
        {
            Content = content,
            NavigateUri = new Uri(url),
            Style = (Style)Application.Current.Resources["RuLinkStyle"],
            Padding = new Thickness(0),
            MinHeight = 0,
            MinWidth = 0,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = Brush("RuAccentBrush"),
        };
        ToolTipService.SetToolTip(link, url);
        AutomationProperties.SetName(link, label);
        return link;
    }

    /// <summary>Small tiles that say what is inside: skills, rules, commands.</summary>
    private static StackPanel CapabilityStrip(PluginDetail detail, Windows.UI.Color tint)
    {
        var strip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(0, 4, 0, 0) };
        void Add(string glyph, string value, string label, string brush)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            content.Children.Add(new FontIcon { Glyph = glyph, FontSize = AppearanceResources.ScaleFont(16), Foreground = Brush(brush), VerticalAlignment = VerticalAlignment.Center });
            var words = new StackPanel { Spacing = 0 };
            words.Children.Add(Text(value, 15, "RuInkBrush", bold: true));
            words.Children.Add(Text(label, 11.5, "RuMutedBrush"));
            content.Children.Add(words);
            strip.Children.Add(new Border
            {
                Padding = new Thickness(14, 9, 18, 9),
                CornerRadius = Services.UiCornerRadius.Card,
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(WithAlpha(tint, 0x38)),
                Background = new SolidColorBrush(WithAlpha(tint, 0x14)),
                Child = content,
            });
        }

        var skills = detail.HasSkills ? ReadBundledSkills(detail.Directory).Count : 0;
        if (skills > 0) Add("", skills.ToString(), skills == 1 ? "skill" : "skills", "RuAccentBrush");
        var rules = detail.HasInstructions ? ParseRules(ReadBundledInstructions(detail.Directory)).Bullets.Count : 0;
        if (rules > 0) Add("", rules.ToString(), rules == 1 ? "rule" : "rules", "RuAccentBrush");
        if (detail.Commands.Count > 0)
            Add("", detail.Commands.Count.ToString(), detail.Commands.Count == 1 ? "command to run" : "commands to run", "RuWarningBrush");
        return strip;
    }

    /// <summary>Add before the plugin is installed; its switch, folder and Remove after.</summary>
    private FrameworkElement DetailActions(PluginDetail detail)
    {
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(0, 12, 0, 0) };
        if (detail.Installed is not { } plugin)
        {
            if (detail.Bundled is { } bundled) actions.Children.Add(BundledAddButton(bundled, primary: true));
            return actions;
        }

        var toggle = new ToggleSwitch
        {
            IsOn = plugin.Enabled,
            OnContent = "On",
            OffContent = "Off",
            MinWidth = 0,
            VerticalAlignment = VerticalAlignment.Center,
            Tag = plugin.Id,
        };
        AutomationProperties.SetName(toggle, $"Use the {plugin.Name} plugin");
        toggle.Toggled += OnPluginToggled;
        actions.Children.Add(toggle);

        var open = new Button
        {
            Style = (Style)Application.Current.Resources["RuSecondaryButtonStyle"],
            Padding = new Thickness(14, 6, 14, 6),
            Tag = plugin.Directory,
            Content = "Open folder",
        };
        open.Click += OnOpenPluginFolderClick;
        actions.Children.Add(open);

        var remove = new Button
        {
            Style = (Style)Application.Current.Resources["RuSecondaryButtonStyle"],
            Padding = new Thickness(14, 6, 14, 6),
            Tag = plugin,
            Foreground = Brush("RuDangerBrush"),
        };
        var removeContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        removeContent.Children.Add(new FontIcon { Glyph = "", FontSize = AppearanceResources.ScaleFont(12) });
        removeContent.Children.Add(new TextBlock { Text = "Remove" });
        remove.Content = removeContent;
        AutomationProperties.SetName(remove, $"Remove the {plugin.Name} plugin");
        remove.Click += OnRemovePluginClick;
        actions.Children.Add(remove);
        return actions;
    }

    private FrameworkElement DetailColumns(PluginDetail detail)
    {
        var tint = TintColor(detail.Style.Tint);
        var main = new StackPanel { Spacing = 16 };
        var side = new StackPanel { Spacing = 16 };

        var skills = detail.HasSkills ? ReadBundledSkills(detail.Directory) : [];
        if (skills.Count > 0)
        {
            var list = new StackPanel { Spacing = 10 };
            foreach (var (name, description) in skills) list.Children.Add(SkillCard(name, description, tint));
            main.Children.Add(SectionTitled(skills.Count == 1 ? "Skill" : "Skills", "Workflows Ru loads when they help.", list));
        }

        if (detail.HasInstructions)
        {
            var (_, bullets) = ParseRules(ReadBundledInstructions(detail.Directory));
            var rules = new StackPanel { Spacing = 8 };
            foreach (var bullet in bullets) rules.Children.Add(RuleRow(bullet));
            rules.Children.Add(new Expander
            {
                Header = "View the instructions file",
                Margin = new Thickness(0, 6, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = CodeBlock(ReadBundledInstructions(detail.Directory)),
            });
            main.Children.Add(SectionTitled("Rules while it is on", "Ru follows these in every message. They guide it; they never grant permission.", rules));
        }

        if (main.Children.Count == 0)
            main.Children.Add(SectionTitled("About", null, Text("This plugin holds no skills or instructions of its own.", 12.5, "RuMutedBrush", wrap: true)));

        if (detail.Commands.Count > 0)
        {
            var commands = new StackPanel { Spacing = 8 };
            foreach (var line in detail.Commands) commands.Children.Add(CodeBlock(line));
            commands.Children.Add(Text(detail.Installed is null
                    ? "Turning the plugin on shows these commands again and asks first. In Standard, Ru asks before each call."
                    : "Ru asks before each call in Standard, and runs these only while the plugin is on and approved.",
                12, "RuMutedBrush", wrap: true));
            if (detail.Installed is { Consent: not "not_needed" } plugin)
            {
                commands.Children.Add(Chip(plugin.Consent switch
                {
                    "approved" => "Commands approved",
                    "changed" => "Commands changed, review again",
                    _ => "Commands need approval",
                }, plugin.Consent == "approved" ? "RuInkBrush" : "RuWarningBrush"));
                var review = new HyperlinkButton { Content = plugin.NeedsConsent ? "Review commands" : "View commands", Style = (Style)Application.Current.Resources["RuLinkStyle"], Padding = new Thickness(0), Tag = plugin };
                AutomationProperties.SetName(review, $"Review the commands of the {plugin.Name} plugin");
                review.Click += OnReviewPluginCommandsClick;
                commands.Children.Add(review);
            }

            side.Children.Add(Callout("", "Runs on your PC", Windows.UI.Color.FromArgb(0xFF, 0xF5, 0xA5, 0x24), commands));
        }

        if (detail.Installed is { Credentials: { Count: > 0 } stored } holder)
            side.Children.Add(CredentialsCard(holder, stored, detail.Bundled?.CredentialHints ?? [], tint));

        if (!string.IsNullOrWhiteSpace(detail.Setup))
        {
            var setup = new StackPanel { Spacing = 8 };
            setup.Children.Add(Text(detail.Setup, 12.5, "RuMutedBrush", wrap: true));
            if (detail.Bundled?.SetupLink is { } link) setup.Children.Add(Link(link.Label, link.Url, 13));
            side.Children.Add(Callout("", "When you turn it on", tint, setup));
        }

        if (detail.Bundled?.Credits is { } credits) side.Children.Add(CreditsCard(credits, detail.Directory));

        var facts = new StackPanel { Spacing = 8 };
        facts.Children.Add(Fact("Version", string.IsNullOrWhiteSpace(detail.Version) ? "—" : detail.Version));
        facts.Children.Add(Fact("From", detail.Installed is { Source: "managed" } ? "GitHub" : detail.Bundled is not null ? "Ships with Ru" : "Your computer"));
        facts.Children.Add(Fact("Folder", detail.Directory));
        side.Children.Add(DetailSection("", "Details", "RuMutedBrush", facts));

        var grid = new Grid { RowSpacing = 0 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetColumn(side, 1);
        grid.Children.Add(main);
        grid.Children.Add(side);
        _detailGrid = grid;
        _detailMain = main;
        _detailSide = side;
        return grid;
    }

    /// <summary>What the page's Save button needs: which plugin, which Credential Manager entry, and the box holding the value.</summary>
    private sealed record CredentialEditor(string PluginId, string Name, PasswordBox Box);

    /// <summary>
    /// The secrets the plugin's servers read: whether each is stored, a box to paste a value into, and Save and Remove.
    /// The value goes to the Host, which keeps it in Windows Credential Manager; it is never shown again.
    /// </summary>
    private Border CredentialsCard(PluginItem plugin, IReadOnlyList<PluginCredentialItem> credentials, IReadOnlyList<BundledCredentialHint> hints, Windows.UI.Color tint)
    {
        var list = new StackPanel { Spacing = 16 };
        foreach (var credential in credentials)
        {
            var hint = hints.FirstOrDefault(item => item.Name == credential.Name);
            var block = new StackPanel { Spacing = 8 };
            var title = new Grid { ColumnSpacing = 8 };
            title.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            title.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var label = Text(hint?.Label ?? credential.Name, 13, "RuInkBrush", bold: true, wrap: true);
            var state = Chip(credential.Present ? "Stored" : "Not set", credential.Present ? "RuInkBrush" : "RuWarningBrush");
            Grid.SetColumn(state, 1);
            title.Children.Add(label);
            title.Children.Add(state);
            block.Children.Add(title);
            if (!string.IsNullOrWhiteSpace(hint?.Help)) block.Children.Add(Text(hint!.Help!, 12, "RuMutedBrush", wrap: true));

            var box = new PasswordBox
            {
                PlaceholderText = credential.Present ? "Paste a new value to replace it" : "Paste the value",
                MaxLength = 1024,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            AutomationProperties.SetName(box, $"Value for {hint?.Label ?? credential.Name}");
            block.Children.Add(box);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var editor = new CredentialEditor(plugin.Id, credential.Name, box);
            var save = new Button { Style = (Style)Application.Current.Resources["RuPrimaryButtonStyle"], Padding = new Thickness(16, 6, 16, 6), Content = "Save", Tag = editor };
            save.Click += OnSaveCredentialClick;
            buttons.Children.Add(save);
            if (credential.Present)
            {
                var remove = new Button { Style = (Style)Application.Current.Resources["RuSecondaryButtonStyle"], Padding = new Thickness(16, 6, 16, 6), Content = "Remove", Tag = editor };
                remove.Click += OnClearCredentialClick;
                buttons.Children.Add(remove);
            }

            block.Children.Add(buttons);
            list.Children.Add(block);
        }

        list.Children.Add(Text("Kept in Windows Credential Manager. Ru gives it to the plugin's server when it starts and never shows it again.", 11.5, "RuMutedBrush", wrap: true));
        return Callout("\uE72E", credentials.Count == 1 ? "Credential" : "Credentials", tint, list);
    }

    private async void OnSaveCredentialClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not FrameworkElement { Tag: CredentialEditor editor } || CreatePluginsClient() is not { } client) return;
            var secret = editor.Box.Password;
            if (string.IsNullOrWhiteSpace(secret))
            {
                ShowStatus("Paste a value first.");
                return;
            }

            try
            {
                RenderPlugins(await client.UpdateAsync(new PluginSettingsRequest("set_credential", editor.PluginId, Name: editor.Name, Secret: secret)));
                ShowStatus("Saved. Ru gives it to the plugin's server the next time it starts.");
            }
            catch (Exception error) when (error is AgentApiException or HttpRequestException or TaskCanceledException)
            {
                ShowStatus(error is AgentApiException api ? api.Message : "Could not save the value.", error.Message);
            }
            finally
            {
                editor.Box.Password = string.Empty;
            }
        }
        catch (Exception error)
        {
            GuiDiagnosticWriter.AppendTraceLine($"[Customize] Save credential failed: {error.GetType().Name}");
        }
    }

    private async void OnClearCredentialClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not FrameworkElement { Tag: CredentialEditor editor } || CreatePluginsClient() is not { } client) return;
            try
            {
                RenderPlugins(await client.UpdateAsync(new PluginSettingsRequest("clear_credential", editor.PluginId, Name: editor.Name)));
                ShowStatus("Removed the stored value.");
            }
            catch (Exception error) when (error is AgentApiException or HttpRequestException or TaskCanceledException)
            {
                ShowStatus(error is AgentApiException api ? api.Message : "Could not remove the value.", error.Message);
            }
        }
        catch (Exception error)
        {
            GuiDiagnosticWriter.AppendTraceLine($"[Customize] Clear credential failed: {error.GetType().Name}");
        }
    }

    /// <summary>Author, licence, links, who packaged it and the notices, with a pointer to NOTICE.md when the plugin ships one.</summary>
    private static Border CreditsCard(BundledCredits credits, string directory)
    {
        var body = new StackPanel { Spacing = 10 };
        var facts = new StackPanel { Spacing = 8 };
        facts.Children.Add(FactRow("Author", credits.AuthorUrl is { } authorUrl ? Link(credits.Author, authorUrl) : Text(credits.Author, 12, "RuInkBrush", wrap: true)));
        if (!string.IsNullOrWhiteSpace(credits.License))
            facts.Children.Add(FactRow("Licence", credits.LicenseUrl is { } licenseUrl ? Link(credits.License, licenseUrl) : Text(credits.License, 12, "RuInkBrush")));
        foreach (var link in credits.Links) facts.Children.Add(FactRow("Link", Link(link.Label, link.Url)));
        if (!string.IsNullOrWhiteSpace(credits.PackagedBy)) facts.Children.Add(FactRow("Packaging", Text(credits.PackagedBy, 12, "RuInkBrush", wrap: true)));
        body.Children.Add(facts);
        foreach (var note in credits.Notes) body.Children.Add(Text(note, 11.5, "RuMutedBrush", wrap: true));
        if (File.Exists(Path.Combine(directory, "NOTICE.md")))
            body.Children.Add(Text("The full notice and licence text are in NOTICE.md in the plugin's folder.", 11.5, "RuMutedBrush", wrap: true));
        return DetailSection("", "Credits", "RuAccentBrush", body);
    }

    private static FrameworkElement FactRow(string label, UIElement value)
    {
        var row = new Grid { ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(84) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var name = Text(label, 12, "RuMutedBrush");
        name.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn((FrameworkElement)value, 1);
        row.Children.Add(name);
        row.Children.Add(value);
        return row;
    }

    private static FrameworkElement Fact(string label, string value)
    {
        var content = Text(value, 12, "RuInkBrush", wrap: true);
        content.IsTextSelectionEnabled = true;
        return FactRow(label, content);
    }

    /// <summary>One skill as a card: tinted icon, its name and what it is for.</summary>
    private static FrameworkElement SkillCard(string name, string description, Windows.UI.Color tint)
    {
        var row = new Grid { ColumnSpacing = 14 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var icon = new Border
        {
            Width = 40,
            Height = 40,
            CornerRadius = Services.UiCornerRadius.Card,
            Background = new SolidColorBrush(WithAlpha(tint, 0x26)),
            Child = new FontIcon { Glyph = "", FontSize = AppearanceResources.ScaleFont(16), Foreground = new SolidColorBrush(tint) },
        };
        var words = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        var title = Text(name, 13.5, "RuInkBrush", bold: true);
        title.FontFamily = (FontFamily)Application.Current.Resources["RuMonoFontFamily"];
        words.Children.Add(title);
        if (description.Length > 0) words.Children.Add(Text(description, 12.5, "RuMutedBrush", wrap: true));
        Grid.SetColumn(words, 1);
        row.Children.Add(icon);
        row.Children.Add(words);
        return new Border
        {
            Padding = new Thickness(14, 12, 14, 12),
            CornerRadius = Services.UiCornerRadius.Card,
            BorderThickness = new Thickness(1),
            BorderBrush = Brush("RuHairlineBrush"),
            Background = Brush("RuCanvasBrush"),
            Child = row,
        };
    }

    /// <summary>One rule: a check mark and the sentence.</summary>
    private static FrameworkElement RuleRow(string rule)
    {
        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var check = new FontIcon { Glyph = "", FontSize = AppearanceResources.ScaleFont(12), Foreground = Brush("RuAccentBrush"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 0, 0) };
        var text = Text(rule, 13, "RuInkBrush", wrap: true);
        Grid.SetColumn(text, 1);
        row.Children.Add(check);
        row.Children.Add(text);
        return row;
    }

    /// <summary>The first prose line and the bullets of an instructions file; headings are dropped.</summary>
    internal static (string Intro, List<string> Bullets) ParseRules(string markdown)
    {
        var intro = new List<string>();
        var bullets = new List<string>();
        foreach (var raw in markdown.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            if (line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal)) bullets.Add(line[2..].Trim());
            else if (bullets.Count > 0) bullets[^1] += " " + line;
            else intro.Add(line);
        }

        return (string.Join(' ', intro), bullets);
    }

    /// <summary>A heading with an optional line of help above its content.</summary>
    private static FrameworkElement SectionTitled(string title, string? help, UIElement content)
    {
        var stack = new StackPanel { Spacing = 12 };
        var heading = new StackPanel { Spacing = 2 };
        heading.Children.Add(Text(title, 16, "RuInkBrush", bold: true));
        if (!string.IsNullOrWhiteSpace(help)) heading.Children.Add(Text(help, 12.5, "RuMutedBrush", wrap: true));
        stack.Children.Add(heading);
        stack.Children.Add(content);
        return new Border
        {
            Padding = new Thickness(22, 20, 22, 20),
            CornerRadius = (CornerRadius)Application.Current.Resources["AppCardCornerRadius"],
            BorderThickness = new Thickness(1),
            BorderBrush = Brush("RuHairlineBrush"),
            Background = Brush("RuSurfaceBrush"),
            Child = stack,
        };
    }

    /// <summary>A card washed in a colour, for what the user should read before turning the plugin on.</summary>
    private static Border Callout(string glyph, string title, Windows.UI.Color colour, UIElement content)
    {
        var heading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        heading.Children.Add(new FontIcon { Glyph = glyph, FontSize = AppearanceResources.ScaleFont(14), Foreground = new SolidColorBrush(colour) });
        heading.Children.Add(Text(title, 13.5, "RuInkBrush", bold: true));
        var stack = new StackPanel { Spacing = 12 };
        stack.Children.Add(heading);
        stack.Children.Add(content);
        return new Border
        {
            Padding = new Thickness(18, 16, 18, 16),
            CornerRadius = (CornerRadius)Application.Current.Resources["AppCardCornerRadius"],
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(WithAlpha(colour, 0x55)),
            Background = new SolidColorBrush(WithAlpha(colour, 0x12)),
            Child = stack,
        };
    }

    /// <summary>A titled card: a small glyph and heading above the content.</summary>
    private static Border DetailSection(string glyph, string title, string accentBrush, UIElement content)
    {
        var heading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        heading.Children.Add(new FontIcon { Glyph = glyph, FontSize = AppearanceResources.ScaleFont(13), Foreground = Brush(accentBrush) });
        heading.Children.Add(Text(title, 13.5, "RuInkBrush", bold: true));
        var stack = new StackPanel { Spacing = 12 };
        stack.Children.Add(heading);
        stack.Children.Add(content);
        return new Border
        {
            Padding = new Thickness(18, 16, 18, 16),
            CornerRadius = (CornerRadius)Application.Current.Resources["AppCardCornerRadius"],
            BorderThickness = new Thickness(1),
            BorderBrush = Brush("RuHairlineBrush"),
            Background = Brush("RuSurfaceBrush"),
            Child = stack,
        };
    }

    /// <summary>Monospace text on a recessed block, selectable so a command can be copied.</summary>
    private static Border CodeBlock(string text)
    {
        var block = Text(text, 12, "RuInkBrush", wrap: true);
        block.FontFamily = (FontFamily)Application.Current.Resources["RuMonoFontFamily"];
        block.IsTextSelectionEnabled = true;
        return new Border
        {
            Padding = new Thickness(12, 10, 12, 10),
            CornerRadius = (CornerRadius)Application.Current.Resources["AppControlCornerRadius"],
            Background = Brush("RuCanvasBrush"),
            BorderThickness = new Thickness(1),
            BorderBrush = Brush("RuHairlineBrush"),
            Child = block,
        };
    }

    /// <summary>Asks, then deletes the plugin's folder through the Host; it is turned off first.</summary>
    private async void OnRemovePluginClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not FrameworkElement { Tag: PluginItem plugin }) return;
            var body = new StackPanel { Spacing = 10, MaxWidth = 460 };
            body.Children.Add(Text("This turns the plugin off and deletes its folder. It cannot be undone.", 13, "RuInkBrush", wrap: true));
            var path = Text(plugin.Directory, 12, "RuMutedBrush", wrap: true);
            path.IsTextSelectionEnabled = true;
            body.Children.Add(path);
            _catalogView ??= BundledPluginCatalog.Layout();
            if (_catalogView.Groups.Any(group => group.Plugins.Any(item => item.Id == plugin.Id)))
                body.Children.Add(Text("You can add it again from the Marketplace.", 12, "RuMutedBrush", wrap: true));
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = $"Remove {plugin.Name}?",
                Content = body,
                PrimaryButtonText = "Remove",
                PrimaryButtonStyle = (Microsoft.UI.Xaml.Style)Microsoft.UI.Xaml.Application.Current.Resources["RuDangerButtonStyle"],
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close,
            };
            if (await ContentDialogGate.ShowAsync(dialog) != ContentDialogResult.Primary) return;

            await UpdatePluginsAsync(new PluginSettingsRequest("remove", plugin.Id));
            if (_pluginsById.ContainsKey(plugin.Id)) return;
            if (_detailId == plugin.Id) ClosePluginDetail();
            ShowStatus($"Removed {plugin.Name}.");
        }
        catch (Exception error)
        {
            GuiDiagnosticWriter.AppendTraceLine($"[Customize] Plugin remove failed: {error.GetType().Name}");
        }
    }
}
