using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using RuApp.Services;

namespace RuApp.Views;

/// <summary>
/// The Plugins tab's Marketplace (ADR 0044): a featured banner and shelves of the ready-made
/// plugins that ship with the app, each with a tinted icon, a plugin page that shows exactly
/// what it contains, and an Add button that copies it through the Host's import, switched off.
/// </summary>
public sealed partial class CustomizeView
{
    private const double HeroCollageMinimumWidth = 620;

    private BundledCatalogView? _catalogView;
    private readonly List<Grid> _marketGrids = [];

    /// <summary>Rebuilds the banner and shelves for the current search; no query shows everything.</summary>
    private void FilterMarketplace()
    {
        _catalogView ??= BundledPluginCatalog.Layout();
        var query = PluginsSearchBox.Text.Trim();
        PluginsMarketGroups.Children.Clear();
        _marketGrids.Clear();
        var shown = 0;
        foreach (var group in _catalogView.Groups)
        {
            var members = group.Plugins
                .Where(item => query.Length == 0 || MatchesQuery(query, item.Name, item.Id, item.Description))
                .ToList();
            if (members.Count == 0) continue;
            shown += members.Count;
            PluginsMarketGroups.Children.Add(MarketShelf(group, members));
        }

        var featured = query.Length == 0 ? _catalogView.Featured : null;
        PluginsFeatured.Child = featured is null ? null : MarketHero(featured, _catalogView.Groups.SelectMany(group => group.Plugins));
        PluginsFeatured.Visibility = featured is null ? Visibility.Collapsed : Visibility.Visible;
        PluginCatalogEmpty.Visibility = shown == 0 ? Visibility.Visible : Visibility.Collapsed;
        PluginCatalogEmpty.Text = _catalogView.Groups.Count == 0 ? "No ready-made plugins are available." : "No ready-made plugin matches the search.";
        LayoutPluginGrids();
    }

    private FrameworkElement MarketShelf(BundledGroup group, List<BundledPlugin> members)
    {
        var heading = new Grid { ColumnSpacing = 12 };
        heading.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titles = new StackPanel { Spacing = 2 };
        titles.Children.Add(Text(group.Title, 16, "RuInkBrush", bold: true));
        if (!string.IsNullOrWhiteSpace(group.Description)) titles.Children.Add(Text(group.Description, 12.5, "RuMutedBrush", wrap: true));
        var count = Text(members.Count == 1 ? "1 plugin" : $"{members.Count} plugins", 12, "RuMutedBrush");
        count.VerticalAlignment = VerticalAlignment.Bottom;
        Grid.SetColumn(count, 1);
        heading.Children.Add(titles);
        heading.Children.Add(count);

        var grid = new Grid { ColumnSpacing = 16, RowSpacing = 4 };
        foreach (var plugin in members) grid.Children.Add(MarketRow(plugin));
        _marketGrids.Add(grid);

        var shelf = new StackPanel { Spacing = 10 };
        shelf.Children.Add(heading);
        shelf.Children.Add(grid);
        AutomationProperties.SetName(shelf, group.Title);
        return shelf;
    }

    private FrameworkElement MarketHero(BundledPlugin plugin, IEnumerable<BundledPlugin> all)
    {
        var tint = TintColor(plugin.Tint);
        var panel = new Border
        {
            CornerRadius = Services.UiCornerRadius.Modal,
            Padding = new Thickness(36, 30, 36, 30),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(WithAlpha(tint, 0x44)),
            Background = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 0),
                EndPoint = new Windows.Foundation.Point(1, 1),
                GradientStops =
                {
                    new GradientStop { Color = WithAlpha(tint, 0x55), Offset = 0 },
                    new GradientStop { Color = WithAlpha(tint, 0x16), Offset = 0.6 },
                    new GradientStop { Color = WithAlpha(tint, 0x06), Offset = 1 },
                },
            },
        };

        var label = Chip("Featured", "RuInkBrush");
        label.HorizontalAlignment = HorizontalAlignment.Left;
        // Left-aligned on purpose: a stretched stack with a MaxWidth is centred in its column.
        var text = new StackPanel { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 460 };
        text.Children.Add(label);
        text.Children.Add(Text(plugin.Name, 30, "RuInkBrush", bold: true));
        if (plugin.Credits is { } credits) text.Children.Add(Text("by " + credits.Author + (credits.License is { Length: > 0 } licence ? " · " + licence + " licence" : string.Empty), 13, "RuMutedBrush"));
        if (!string.IsNullOrWhiteSpace(plugin.Description)) text.Children.Add(Text(plugin.Description, 14, "RuMutedBrush", wrap: true));
        var chips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var part in PartsList(plugin)) chips.Children.Add(Chip(part, part == RunsProgramLabel ? "RuWarningBrush" : "RuMutedBrush"));
        if (chips.Children.Count > 0) text.Children.Add(chips);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(BundledAddButton(plugin, primary: true));
        var details = new Button { Style = (Style)Application.Current.Resources["RuSecondaryButtonStyle"], Padding = new Thickness(16, 6, 16, 6), Tag = plugin, Content = "Details" };
        AutomationProperties.SetName(details, $"Details of the {plugin.Name} plugin");
        details.Click += OnBundledDetailsClick;
        buttons.Children.Add(details);
        text.Children.Add(buttons);

        var layout = new Grid { ColumnSpacing = 24 };
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.Children.Add(text);
        var collage = HeroCollage(plugin, tint, all.Where(item => item.Id != plugin.Id).Take(4).ToList());
        Grid.SetColumn(collage, 1);
        layout.Children.Add(collage);
        panel.Child = layout;
        panel.SizeChanged += (_, args) => collage.Visibility = args.NewSize.Width >= HeroCollageMinimumWidth ? Visibility.Visible : Visibility.Collapsed;
        return panel;
    }

    /// <summary>
    /// The featured icon on soft rings of its tint, with the shelf's other icons orbiting it when there
    /// are any, as in the Customizations marketplace.
    /// </summary>
    private static FrameworkElement HeroCollage(BundledPlugin featured, Windows.UI.Color tint, List<BundledPlugin> others)
    {
        const double Width = 260, Height = 180;
        var canvas = new Canvas { Width = Width, Height = Height, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAccessibilityView(canvas, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);

        void Ring(double size, byte fill, byte stroke)
        {
            var ring = new Microsoft.UI.Xaml.Shapes.Ellipse
            {
                Width = size,
                Height = size,
                Fill = new SolidColorBrush(WithAlpha(tint, fill)),
                Stroke = new SolidColorBrush(WithAlpha(tint, stroke)),
                StrokeThickness = 1,
            };
            Canvas.SetLeft(ring, (Width - size) / 2);
            Canvas.SetTop(ring, (Height - size) / 2);
            canvas.Children.Add(ring);
        }

        Ring(176, 0x00, 0x30);
        Ring(124, 0x1A, 0x40);

        (double X, double Y, double Size, double Angle)[] orbit =
        [
            (8, 20, 44, -8), (206, 14, 44, 7), (212, 112, 40, -6), (14, 118, 38, 9),
        ];
        for (var index = 0; index < others.Count && index < orbit.Length; index++)
        {
            var slot = orbit[index];
            var tile = IconTile(others[index], slot.Size, 0.4);
            tile.RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5);
            tile.RenderTransform = new RotateTransform { Angle = slot.Angle };
            Canvas.SetLeft(tile, slot.X);
            Canvas.SetTop(tile, slot.Y);
            canvas.Children.Add(tile);
        }

        var centre = IconTile(featured, 92, 0.55);
        Canvas.SetLeft(centre, (Width - 92) / 2);
        Canvas.SetTop(centre, (Height - 92) / 2);
        canvas.Children.Add(centre);
        return canvas;
    }

    /// <summary>A shelf entry as a card: tinted icon, name, description, badges and an Add button.</summary>
    private FrameworkElement MarketRow(BundledPlugin plugin)
    {
        var details = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        details.Children.Add(Text(plugin.Name, 14.5, "RuInkBrush", bold: true));
        if (plugin.Credits is { } credits) details.Children.Add(Text("by " + credits.Author, 12, "RuMutedBrush"));
        if (!string.IsNullOrWhiteSpace(plugin.Description))
        {
            var description = Text(plugin.Description, 12.5, "RuMutedBrush", wrap: true);
            description.MaxLines = 2;
            details.Children.Add(description);
        }

        var chips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 4, 0, 0) };
        foreach (var part in PartsList(plugin)) chips.Children.Add(Chip(part, part == RunsProgramLabel ? "RuWarningBrush" : "RuMutedBrush"));
        if (chips.Children.Count > 0) details.Children.Add(chips);

        var add = BundledAddButton(plugin, primary: false);
        add.VerticalAlignment = VerticalAlignment.Center;
        var icon = IconTile(plugin, 52, 0.22);
        icon.VerticalAlignment = VerticalAlignment.Center;

        var row = new Grid { ColumnSpacing = 16 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(details, 1);
        Grid.SetColumn(add, 2);
        row.Children.Add(icon);
        row.Children.Add(details);
        row.Children.Add(add);

        var card = new Border
        {
            Padding = new Thickness(16),
            CornerRadius = (CornerRadius)Application.Current.Resources["AppCardCornerRadius"],
            BorderThickness = new Thickness(1),
            BorderBrush = Brush("RuHairlineBrush"),
            Background = Brush("RuSurfaceBrush"),
            Tag = plugin,
            Child = row,
        };
        // The whole card opens the plugin page; the accent border says it is clickable.
        card.PointerEntered += (_, _) => card.BorderBrush = Brush("RuAccentBrush");
        card.PointerExited += (_, _) => card.BorderBrush = Brush("RuHairlineBrush");
        card.Tapped += OnBundledRowTapped;
        return card;
    }

    private Button BundledAddButton(BundledPlugin plugin, bool primary)
    {
        var installed = _pluginsById.ContainsKey(plugin.Id);
        var button = new Button
        {
            Tag = plugin,
            IsEnabled = !installed,
            Padding = primary ? new Thickness(22, 9, 22, 9) : new Thickness(16, 6, 16, 6),
            FontSize = primary ? 14 : 13,
            Style = (Style)Application.Current.Resources[primary && !installed ? "RuPrimaryButtonStyle" : "RuSecondaryButtonStyle"],
        };
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        content.Children.Add(new FontIcon { Glyph = installed ? "\uE73E" : "\uE710", FontSize = 12 });
        content.Children.Add(new TextBlock { Text = installed ? "Added" : "Add" });
        button.Content = content;
        ToolTipService.SetToolTip(button, installed ? "Already in your plugins" : "Add to your plugins, switched off");
        AutomationProperties.SetName(button, installed ? $"{plugin.Name} is already added" : $"Add the {plugin.Name} plugin");
        button.Click += OnAddBundledPluginClick;
        return button;
    }

    private const string RunsProgramLabel = "Runs a program";

    private static List<string> PartsList(BundledPlugin plugin)
    {
        var parts = new List<string>();
        if (plugin.HasSkills) parts.Add("Skills");
        if (plugin.HasInstructions) parts.Add("Instructions");
        if (plugin.RunsCommands) parts.Add(RunsProgramLabel);
        return parts;
    }

    /// <summary>A rounded square with the plugin's glyph in its tint, over a wash of the same tint.</summary>
    private static Border IconTile(BundledPlugin plugin, double size, double washOpacity)
    {
        if (plugin.Logo is not null) return LogoTile(plugin.Logo, size);
        var tint = TintColor(plugin.Tint);
        return new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(Math.Max(10, size * 0.26)),
            Background = new SolidColorBrush(WithAlpha(tint, (byte)(washOpacity * 255))),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(WithAlpha(tint, 0x55)),
            Child = new FontIcon
            {
                Glyph = plugin.Glyph,
                FontSize = size * 0.42,
                Foreground = new SolidColorBrush(tint),
            },
        };
    }

    /// <summary>
    /// A plugin's own logo on a light rounded tile, so a dark mark reads in both themes. A logo that
    /// cannot be loaded leaves the tile empty rather than failing the page.
    /// </summary>
    private static Border LogoTile(string logoFile, double size)
    {
        var image = new Image
        {
            Width = size * 0.58,
            Height = size * 0.58,
            Stretch = Stretch.Uniform,
            Source = new Microsoft.UI.Xaml.Media.Imaging.SvgImageSource(new Uri(logoFile)),
        };
        AutomationProperties.SetAccessibilityView(image, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        return new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(Math.Max(10, size * 0.26)),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0xFF, 0xF4, 0xF4, 0xF6)),
            BorderThickness = new Thickness(1),
            BorderBrush = Brush("RuHairlineBrush"),
            Child = image,
        };
    }

    private static Windows.UI.Color TintColor(string? hex)
    {
        if (hex is { Length: 7 } && hex[0] == '#'
            && byte.TryParse(hex.AsSpan(1, 2), System.Globalization.NumberStyles.HexNumber, null, out var r)
            && byte.TryParse(hex.AsSpan(3, 2), System.Globalization.NumberStyles.HexNumber, null, out var g)
            && byte.TryParse(hex.AsSpan(5, 2), System.Globalization.NumberStyles.HexNumber, null, out var b))
            return Windows.UI.Color.FromArgb(0xFF, r, g, b);
        return ((SolidColorBrush)Brush("RuAccentBrush")).Color;
    }

    private static Windows.UI.Color WithAlpha(Windows.UI.Color color, byte alpha) =>
        Windows.UI.Color.FromArgb(alpha, color.R, color.G, color.B);

    private async void OnAddBundledPluginClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not FrameworkElement { Tag: BundledPlugin plugin }) return;
            await AddBundledPluginAsync(plugin);
        }
        catch (Exception error)
        {
            GuiDiagnosticWriter.AppendTraceLine($"[Customize] Add bundled plugin failed: {error.GetType().Name}");
        }
    }

    private async Task AddBundledPluginAsync(BundledPlugin plugin)
    {
        await ImportPluginAsync(plugin.Directory);
        // From a list, show where it landed (the switch is in Installed); on its own page, stay and show the switch.
        if (_detailId is null && _pluginsById.ContainsKey(plugin.Id)) SetPluginsMode("installed");
    }

    private void OnBundledRowTapped(object sender, TappedRoutedEventArgs e)
    {
        // The Add button inside the row handles its own click.
        if (e.OriginalSource is FrameworkElement source && IsInsideButton(source)) return;
        if (sender is FrameworkElement { Tag: BundledPlugin plugin }) OpenPluginDetail(DetailFor(plugin));
    }

    private static bool IsInsideButton(DependencyObject element)
    {
        for (var node = element; node is not null; node = VisualTreeHelper.GetParent(node))
            if (node is Microsoft.UI.Xaml.Controls.Primitives.ButtonBase or ToggleSwitch) return true;
        return false;
    }

    private void OnBundledDetailsClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: BundledPlugin plugin }) OpenPluginDetail(DetailFor(plugin));
    }

    private const int MaxDetailFileBytes = 8 * 1024;

    /// <summary>Name and description from each bundled skill's front matter, at most twelve.</summary>
    private static List<(string Name, string Description)> ReadBundledSkills(string directory)
    {
        var skills = new List<(string, string)>();
        var root = Path.Combine(directory, "skills");
        if (!Directory.Exists(root)) return skills;
        foreach (var folder in new DirectoryInfo(root).EnumerateDirectories().OrderBy(item => item.Name, StringComparer.Ordinal).Take(12))
        {
            var file = new FileInfo(Path.Combine(folder.FullName, "SKILL.md"));
            if (!file.Exists || file.Length > MaxDetailFileBytes) continue;
            string name = folder.Name, description = string.Empty;
            var lines = File.ReadLines(file.FullName).Take(12).ToList();
            if (lines.Count > 0 && lines[0].Trim() == "---")
            {
                foreach (var line in lines.Skip(1))
                {
                    if (line.Trim() == "---") break;
                    if (line.StartsWith("name:", StringComparison.Ordinal)) name = line[5..].Trim();
                    else if (line.StartsWith("description:", StringComparison.Ordinal)) description = line[12..].Trim();
                }
            }

            skills.Add((name, description));
        }

        return skills;
    }

    private static string ReadBundledInstructions(string directory)
    {
        var file = new FileInfo(Path.Combine(directory, "AGENTS.md"));
        if (!file.Exists || file.Length > MaxDetailFileBytes) return "The instructions file is too large to preview.";
        return File.ReadAllText(file.FullName).Trim();
    }
}
