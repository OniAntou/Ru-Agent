using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using RuApp.Models;
using RuApp.Services;

namespace RuApp.Views;

/// <summary>
/// The reasoning effort of each fallback model (ADR 0066). A fallback run uses the level its
/// row names, or the provider's default for "Default", never the level saved for that model in
/// the chat. The levels come from the model's own catalog, the same list the chat offers. The
/// Host checks the level again when it falls back: one the model no longer offers skips it.
/// </summary>
public sealed partial class SettingsView
{
    private Flyout? _modelFallbackEffortFlyout;
    private int _modelFallbackEffortRow = -1;
    // What the open menu shows, so a catalog update that changes nothing does not rebuild it
    // under the pointer.
    private string? _modelFallbackEffortShown;

    private static string ModelFallbackEffortLabel(string? effort)
    {
        string value = ModelFallbackChainSetting.NormalizeEffort(effort) ?? "default";
        return char.ToUpperInvariant(value[0]) + value[1..];
    }

    private void OnModelFallbackEffortClick(object sender, RoutedEventArgs e)
    {
        var index = Array.FindIndex(ModelFallbackRows, row => ReferenceEquals(row.Effort, sender));
        if (index < 0 || index >= _modelFallbackChain.Count || _modelFallbackCatalogs is null) return;
        _modelFallbackEffortRow = index;
        (_modelFallbackEffortFlyout ??= CreateModelFallbackEffortFlyout()).ShowAt((FrameworkElement)sender);
    }

    private Flyout CreateModelFallbackEffortFlyout()
    {
        var resources = Application.Current.Resources;
        var presenter = new Style(typeof(FlyoutPresenter));
        presenter.Setters.Add(new Setter(Control.BackgroundProperty, resources["RuSurfaceBrush"]));
        presenter.Setters.Add(new Setter(Control.BorderBrushProperty, resources["RuHairlineBrush"]));
        presenter.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
        presenter.Setters.Add(new Setter(Control.CornerRadiusProperty, resources["AppFlyoutCornerRadius"]));
        presenter.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(6)));
        presenter.Setters.Add(new Setter(FrameworkElement.MinWidthProperty, 280d));
        presenter.Setters.Add(new Setter(FrameworkElement.MaxWidthProperty, 280d));
        var flyout = new Flyout
        {
            Placement = FlyoutPlacementMode.Bottom,
            AreOpenCloseAnimationsEnabled = false,
            FlyoutPresenterStyle = presenter,
            Content = new StackPanel { Spacing = 2 },
        };
        flyout.Opened += OnModelFallbackEffortOpened;
        flyout.Closed += OnModelFallbackEffortClosed;
        return flyout;
    }

    private void OnModelFallbackEffortOpened(object? sender, object e)
    {
        ShowModelFallbackStatus(null);
        _modelFallbackEffortShown = null;
        // The levels come from the model's catalog, which only fetches while it polls.
        _modelFallbackCatalogs?.SetPollingActive(true);
        BuildModelFallbackEffortMenu();
        _ = RefreshModelFallbackCatalogsAsync();
    }

    private void OnModelFallbackEffortClosed(object? sender, object e)
    {
        _modelFallbackEffortRow = -1;
        _modelFallbackCatalogs?.SetPollingActive(false);
    }

    /// <summary>The catalog of a stored backend; the controller keys catalogs by client alias.</summary>
    private ProviderCatalogState? ModelFallbackCatalog(string backend)
    {
        if (_modelFallbackCatalogs is not { } catalogs) return null;
        var states = catalogs.State.Catalogs;
        if (states.TryGetValue(backend, out var state)) return state;
        var definition = catalogs.CurrentDefinitions.FirstOrDefault(provider =>
            string.Equals(provider.Backend, backend, StringComparison.OrdinalIgnoreCase)
            || string.Equals(provider.Alias, backend, StringComparison.OrdinalIgnoreCase));
        return definition is not null && states.TryGetValue(definition.Alias, out state) ? state : null;
    }

    /// <summary>
    /// One row per level with a check on the chosen one. Until the catalog arrives the chosen
    /// level stays listed, so a saved choice is never shown as gone before the catalog says so.
    /// </summary>
    private void BuildModelFallbackEffortMenu()
    {
        if (_modelFallbackEffortFlyout?.Content is not StackPanel panel
            || _modelFallbackEffortRow < 0 || _modelFallbackEffortRow >= _modelFallbackChain.Count)
            return;
        var entry = _modelFallbackChain[_modelFallbackEffortRow];
        var catalog = ModelFallbackCatalog(entry.Backend);
        bool ready = catalog is { IsSuccess: true, Stale: false };
        var options = catalog is null
            ? new List<ProviderReasoningOption> { new("default", "default") }
            : ProviderReasoningOptions.For(catalog, entry.Model).ToList();
        string selected = entry.ReasoningEffort ?? "default";
        if (!ready && options.All(option => !string.Equals(option.Value, selected, StringComparison.OrdinalIgnoreCase)))
            options.Add(new ProviderReasoningOption(selected, selected));

        string? note = ready
            ? options.Count == 1 ? ReasoningEffortDescriptions.NotAdjustable : null
            : catalog is { IsSuccess: false, ErrorCode: not null }
                ? "Ru could not load this model's levels. Check the provider's sign-in or key."
                : "Loading levels…";
        string shown = string.Join('|', options.Select(option => $"{option.Value}:{option.IsEnabled}"))
            + $"|{_modelFallbackEffortRow}|{entry}|{note}|{_modelFallbackSaving}";
        if (shown == _modelFallbackEffortShown) return;
        _modelFallbackEffortShown = shown;

        var resources = Application.Current.Resources;
        var muted = (Brush)resources["RuMutedBrush"];
        var ink = (Brush)resources["RuInkBrush"];
        var selectedBackground = (Brush)resources["RuAccentSoftBrush"];
        var rowStyle = (Style)resources["RuDropdownItemButtonStyle"];
        panel.Children.Clear();
        panel.Children.Add(new TextBlock
        {
            Text = $"Reasoning effort · {entry.Model}",
            FontSize = AppearanceResources.ScaleFont(12),
            Foreground = muted,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 260,
            Margin = new Thickness(8, 4, 8, 6),
        });

        foreach (var option in options)
        {
            bool isSelected = string.Equals(option.Value, selected, StringComparison.OrdinalIgnoreCase);
            // The level, what it does in a muted line under it, and a check on the chosen one.
            var content = new Grid { ColumnSpacing = 12 };
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var text = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock
            {
                Text = ModelFallbackEffortLabel(option.Label ?? option.Value),
                FontSize = AppearanceResources.ScaleFont(13),
                FontWeight = isSelected ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
                Foreground = ink,
            });
            text.Children.Add(new TextBlock
            {
                Text = ReasoningEffortDescriptions.For(option.Value),
                FontSize = AppearanceResources.ScaleFont(11.5),
                Foreground = muted,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            content.Children.Add(text);
            if (isSelected)
            {
                var check = new FontIcon { Glyph = "", FontSize = AppearanceResources.ScaleFont(12), Foreground = ink, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(check, 1);
                content.Children.Add(check);
            }

            var button = new Button
            {
                Style = rowStyle,
                Content = content,
                Padding = new Thickness(10, 6, 10, 6),
                Background = isSelected ? selectedBackground : new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                IsEnabled = option.IsEnabled && !_modelFallbackSaving,
                Tag = option.Value,
            };
            AutomationProperties.SetName(button, $"Reasoning effort: {ModelFallbackEffortLabel(option.Label ?? option.Value)}");
            AutomationProperties.SetHelpText(button, ReasoningEffortDescriptions.For(option.Value));
            if (isSelected) AutomationProperties.SetItemStatus(button, "Selected");
            button.Click += OnModelFallbackEffortChosen;
            panel.Children.Add(button);
        }

        if (note is not null)
        {
            panel.Children.Add(new TextBlock
            {
                Text = note,
                FontSize = AppearanceResources.ScaleFont(12),
                Foreground = muted,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 260,
                Margin = new Thickness(8, 6, 8, 4),
            });
        }
    }

    private async void OnModelFallbackEffortChosen(object sender, RoutedEventArgs e)
    {
        // Read before Hide: closing the flyout ends the choice.
        int index = _modelFallbackEffortRow;
        _modelFallbackEffortFlyout?.Hide();
        if (sender is not Button { Tag: string effort } || index < 0 || index >= _modelFallbackChain.Count) return;
        var chosen = _modelFallbackChain[index] with { ReasoningEffort = ModelFallbackChainSetting.NormalizeEffort(effort) };
        if (chosen == _modelFallbackChain[index]) return;
        await SaveModelFallbackAsync(_modelFallbackChain.Select((entry, i) => i == index ? chosen : entry).ToArray());
    }
}
