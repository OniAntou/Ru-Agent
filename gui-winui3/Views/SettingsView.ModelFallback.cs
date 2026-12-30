using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RuApp.Models;
using RuApp.Services;

namespace RuApp.Views;

/// <summary>
/// The "Model fallback" card (ADR 0066): up to four models Ru moves to, in order, when a run
/// ends on a quota, payment or rate limit. All four rows empty, the default, means never. Each
/// row opens the same provider/model picker as the chat. The card keeps its own catalog
/// controller, so searching or marking a model here never moves the chat's picker. The Host
/// validates every save, and the card reads the stored chain back after each one.
/// </summary>
public sealed partial class SettingsView
{
    private sealed record ModelFallbackRow(Button Pick, FontIcon AddIcon, TextBlock Label, TextBlock Provider, Button Effort,
        TextBlock EffortLabel, Button Remove, FrameworkElement Warning, TextBlock WarningText);

    private static readonly string[] ModelFallbackOrdinals =
        ["First fallback", "Second fallback", "Third fallback", "Fourth fallback"];

    private ApiService? _modelFallbackApi;
    private GroupedProviderCatalogController? _modelFallbackCatalogs;
    private ModelFallbackRow[]? _modelFallbackRows;
    private IReadOnlyList<ModelFallbackEntry> _modelFallbackChain = [];
    // What the card last read about each fallback's provider, so a row can say why Ru would
    // skip it. Null custom ids: the settings read failed, so a removed provider is unknown.
    private Dictionary<string, ProviderCatalogState> _modelFallbackChecks = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string>? _modelFallbackCustomBackends;
    private int _modelFallbackPicking = -1;
    private bool _modelFallbackSaving;

    private ModelFallbackRow[] ModelFallbackRows => _modelFallbackRows ??=
    [
        new(FirstFallbackButton, FirstFallbackIcon, FirstFallbackText, FirstFallbackProvider, FirstFallbackEffortButton,
            FirstFallbackEffortText, FirstFallbackRemoveButton, FirstFallbackWarning, FirstFallbackWarningText),
        new(SecondFallbackButton, SecondFallbackIcon, SecondFallbackText, SecondFallbackProvider, SecondFallbackEffortButton,
            SecondFallbackEffortText, SecondFallbackRemoveButton, SecondFallbackWarning, SecondFallbackWarningText),
        new(ThirdFallbackButton, ThirdFallbackIcon, ThirdFallbackText, ThirdFallbackProvider, ThirdFallbackEffortButton,
            ThirdFallbackEffortText, ThirdFallbackRemoveButton, ThirdFallbackWarning, ThirdFallbackWarningText),
        new(FourthFallbackButton, FourthFallbackIcon, FourthFallbackText, FourthFallbackProvider, FourthFallbackEffortButton,
            FourthFallbackEffortText, FourthFallbackRemoveButton, FourthFallbackWarning, FourthFallbackWarningText),
    ];

    private void AttachModelFallback(ApiService api)
    {
        DisposeModelFallbackCatalogs();
        _modelFallbackApi = api;
        _modelFallbackCatalogs = new GroupedProviderCatalogController(new ProviderCatalogService(api));
        _modelFallbackCatalogs.StateChanged += OnModelFallbackCatalogChanged;
        _ = LoadModelFallbackAsync();
    }

    private void DisposeModelFallbackCatalogs()
    {
        if (_modelFallbackCatalogs is not { } catalogs) return;
        catalogs.StateChanged -= OnModelFallbackCatalogChanged;
        GuiDiagnosticWriter.DisposeInBackground(catalogs, "[SettingsView] Fallback catalog");
        _modelFallbackCatalogs = null;
    }

    private async Task LoadModelFallbackAsync()
    {
        if (_modelFallbackApi is not { } api) return;
        var chain = await api.GetModelFallbackChainAsync();
        if (chain is null)
        {
            SetModelFallbackEnabled(false);
            return;
        }

        _modelFallbackChain = chain;
        await LoadModelFallbackProvidersAsync(api);
        ShowModelFallback();
        await CheckModelFallbacksAsync(api, chain);
    }

    /// <summary>
    /// Reads each fallback provider's catalog once, so a row can say why Ru would skip its
    /// model; the picker's catalogs only load while it is open.
    /// </summary>
    private async Task CheckModelFallbacksAsync(ApiService api, IReadOnlyList<ModelFallbackEntry> chain)
    {
        var checks = new Dictionary<string, ProviderCatalogState>(StringComparer.OrdinalIgnoreCase);
        foreach (var backend in chain.Select(entry => entry.Backend).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (_modelFallbackCustomBackends is { } custom && CustomProviderPolicy.IsCustomChoice(backend)
                && !custom.Contains(backend))
            {
                continue;
            }

            try
            {
                if (await api.GetProviderCatalogAsync(backend) is { } snapshot)
                    checks[backend] = ProviderCatalogState.FromSnapshot(snapshot, string.Empty);
            }
            catch (Exception ex)
            {
                GuiDiagnosticWriter.AppendTraceLine($"[SettingsView] Fallback check failed: {ex.GetType().Name}");
            }
        }

        if (!ReferenceEquals(chain, _modelFallbackChain)) return;
        _modelFallbackChecks = checks;
        ShowModelFallback();
    }

    private string? ModelFallbackProblem(ModelFallbackEntry entry)
    {
        bool? configured = CustomProviderPolicy.IsCustomChoice(entry.Backend)
            ? _modelFallbackCustomBackends?.Contains(entry.Backend)
            : null;
        // The picker's catalog is newer while it polls; otherwise the card's own read.
        var catalog = ModelFallbackCatalog(entry.Backend) is { IsSuccess: true, Stale: false } live
            ? live
            : _modelFallbackChecks.GetValueOrDefault(entry.Backend);
        return ModelFallbackAvailability.Problem(entry, ProviderName(entry.Backend), configured, catalog);
    }

    /// <summary>The picker's provider groups: named custom providers, then every Models.dev provider.</summary>
    private async Task LoadModelFallbackProvidersAsync(ApiService api)
    {
        if (_modelFallbackCatalogs is not { } catalogs) return;
        try
        {
            var settings = await api.GetSettingsAsync();
            var custom = settings?.CustomProviders?
                .Select(provider => new ModelsDevEntry(CustomProviderPolicy.Backend(provider.Id), provider.DisplayName)) ?? [];
            _modelFallbackCustomBackends = settings is null
                ? null
                : new HashSet<string>(custom.Select(provider => provider.Id), StringComparer.OrdinalIgnoreCase);
            var modelsDev = await api.GetModelsDevAsync();
            await catalogs.SetModelsDevProvidersAsync(
                custom.Concat(modelsDev.Select(entry => new ModelsDevEntry(entry.Id, entry.Name))).ToArray());
        }
        catch (Exception ex)
        {
            GuiDiagnosticWriter.AppendTraceLine($"[SettingsView] Fallback providers failed: {ex.GetType().Name}");
        }
    }

    private void ShowModelFallback()
    {
        for (int index = 0; index < ModelFallbackRows.Length; index++)
        {
            var row = ModelFallbackRows[index];
            var entry = index < _modelFallbackChain.Count ? _modelFallbackChain[index] : null;
            // The model leads; its provider follows in muted text, since a chain may keep the model and change only the provider.
            row.Label.Text = entry is null ? "Choose a model" : entry.Model;
            row.Label.Foreground = (Brush)Application.Current.Resources[entry is null ? "RuMutedBrush" : "RuInkBrush"];
            row.Provider.Text = entry is null ? string.Empty : ProviderName(entry.Backend);
            row.Provider.Visibility = entry is null ? Visibility.Collapsed : Visibility.Visible;
            row.AddIcon.Visibility = entry is null ? Visibility.Visible : Visibility.Collapsed;
            row.Remove.Visibility = entry is null ? Visibility.Collapsed : Visibility.Visible;
            row.Remove.IsEnabled = !_modelFallbackSaving;
            row.EffortLabel.Text = ModelFallbackEffortLabel(entry?.ReasoningEffort);
            row.Effort.Visibility = entry is null ? Visibility.Collapsed : Visibility.Visible;
            row.Effort.IsEnabled = !_modelFallbackSaving;
            string? problem = entry is null ? null : ModelFallbackProblem(entry);
            row.WarningText.Text = problem ?? string.Empty;
            row.Warning.Visibility = problem is null ? Visibility.Collapsed : Visibility.Visible;
            string ordinal = ModelFallbackOrdinals[index];
            string named = entry is null ? row.Label.Text : $"{entry.Model} · {row.Provider.Text}";
            AutomationProperties.SetName(row.Pick, problem is null ? $"{ordinal}: {named}" : $"{ordinal}: {named}. {problem}");
            AutomationProperties.SetName(row.Effort, $"{ordinal} reasoning effort: {row.EffortLabel.Text}");
        }

        // A row can be filled only when every row before it is: an empty earlier fallback would
        // only be skipped. The row after the last saved model stays enabled so a model can be added.
        for (int index = 0; index < ModelFallbackRows.Length; index++)
            ModelFallbackRows[index].Pick.IsEnabled = !_modelFallbackSaving
                && (index == 0 || _modelFallbackChain.Count >= index);
        ClearModelFallbackButton.IsEnabled = _modelFallbackChain.Count > 0 && !_modelFallbackSaving;
    }

    private string ProviderName(string backend) =>
        (_modelFallbackCatalogs?.CurrentDefinitions ?? ProviderGroupDefinitions.All)
            .FirstOrDefault(provider => string.Equals(provider.Backend, backend, StringComparison.OrdinalIgnoreCase)
                || string.Equals(provider.Alias, backend, StringComparison.OrdinalIgnoreCase))?.DisplayName
        ?? (backend.StartsWith("models.dev:", StringComparison.Ordinal) ? backend["models.dev:".Length..] : backend);

    private void SetModelFallbackEnabled(bool enabled)
    {
        foreach (var row in ModelFallbackRows)
        {
            row.Pick.IsEnabled = enabled;
            row.Effort.IsEnabled = enabled;
            row.Remove.IsEnabled = enabled;
        }

        ClearModelFallbackButton.IsEnabled = enabled && _modelFallbackChain.Count > 0;
    }

    private void OnModelFallbackPickClick(object sender, RoutedEventArgs e)
    {
        var index = Array.FindIndex(ModelFallbackRows, row => ReferenceEquals(row.Pick, sender));
        if (index < 0 || _modelFallbackCatalogs is null) return;
        _modelFallbackPicking = index;
        ModelFallbackFlyout.ShowAt((FrameworkElement)sender);
    }

    private void OnModelFallbackFlyoutOpened(object sender, object e)
    {
        ModelFallbackPicker.FocusSearch();
        ShowModelFallbackStatus(null);
        // A catalog only fetches while it polls: a child that is not polling is never due.
        _modelFallbackCatalogs?.SetPollingActive(true);
        PublishModelFallbackPicker();
        _ = RefreshModelFallbackCatalogsAsync();
    }

    private void OnModelFallbackFlyoutClosed(object sender, object e)
    {
        _modelFallbackPicking = -1;
        _modelFallbackCatalogs?.SetSearchText(string.Empty);
        _modelFallbackCatalogs?.SetPollingActive(false);
    }

    private async Task RefreshModelFallbackCatalogsAsync()
    {
        if (_modelFallbackCatalogs is not { } catalogs || _modelFallbackApi is not { } api) return;
        try
        {
            // Providers added while polling is on start polling with it.
            if (catalogs.CurrentDefinitions.Count <= ProviderGroupDefinitions.All.Count)
                await LoadModelFallbackProvidersAsync(api);

            await catalogs.RefreshAsync(force: false);
        }
        catch (Exception ex)
        {
            GuiDiagnosticWriter.AppendTraceLine($"[SettingsView] Fallback catalog refresh failed: {ex.GetType().Name}");
        }
        finally
        {
            ShowModelFallbackCatalogs();
        }
    }

    private void OnModelFallbackCatalogChanged(object? sender, GroupedProviderCatalogState state) =>
        DispatcherQueue.TryEnqueue(ShowModelFallbackCatalogs);

    /// <summary>Redraws whichever of the card's flyouts is open from the newest catalogs.</summary>
    private void ShowModelFallbackCatalogs()
    {
        PublishModelFallbackPicker();
        BuildModelFallbackEffortMenu();
    }

    private void PublishModelFallbackPicker()
    {
        if (_modelFallbackCatalogs is not { } catalogs || _modelFallbackPicking < 0) return;
        var state = catalogs.State;
        var marked = _modelFallbackPicking < _modelFallbackChain.Count ? _modelFallbackChain[_modelFallbackPicking] : null;
        var projection = ProviderModelPickerProjection.Create(
            state.Catalogs.Values, marked?.Backend ?? string.Empty, marked?.Model ?? string.Empty,
            state.SearchText, catalogs.CurrentDefinitions);
        if (projection.Groups.Count == 0 && string.IsNullOrWhiteSpace(state.SearchText))
            projection = projection with { EmptyStateText = "Loading models…" };
        ModelFallbackPicker.Apply(projection);
    }

    private void OnModelFallbackSearchTextChanged(object? sender, string searchText) =>
        _modelFallbackCatalogs?.SetSearchText(searchText);

    private void OnModelFallbackDismissRequested(object? sender, EventArgs e) => ModelFallbackFlyout.Hide();

    private async void OnModelFallbackModelSelected(object? sender, ProviderModelSelectionEventArgs e)
    {
        // Read before Hide: closing the flyout ends the pick.
        int index = _modelFallbackPicking;
        ModelFallbackFlyout.Hide();
        if (index < 0) return;
        if (ModelFallbackChainSetting.RepeatsAnotherRow(_modelFallbackChain, index, e.Backend, e.Model))
        {
            // Saving would quietly drop the repeat; say why the row did not change instead.
            ShowModelFallbackStatus("That model is already in the list. Pick a different model or provider.");
            return;
        }

        var rows = _modelFallbackChain
            .Select(entry => ((string?)entry.Backend, (string?)entry.Model, entry.ReasoningEffort)).ToList();
        while (rows.Count <= index) rows.Add((null, null, null));
        // A new model starts at its default effort: the old level may not exist on it.
        var kept = index < _modelFallbackChain.Count && _modelFallbackChain[index].IsSameModel(e.Backend, e.Model)
            ? _modelFallbackChain[index].ReasoningEffort
            : null;
        rows[index] = (e.Backend, e.Model, kept);
        await SaveModelFallbackAsync(ModelFallbackChainSetting.FromRows(rows));
    }

    private async void OnModelFallbackRemoveClick(object sender, RoutedEventArgs e)
    {
        var index = Array.FindIndex(ModelFallbackRows, row => ReferenceEquals(row.Remove, sender));
        if (index < 0) return;
        await SaveModelFallbackAsync(_modelFallbackChain.Where((_, i) => i != index).ToArray());
    }

    private async void OnClearModelFallbackClick(object sender, RoutedEventArgs e) =>
        await SaveModelFallbackAsync([]);

    private async Task SaveModelFallbackAsync(IReadOnlyList<ModelFallbackEntry> chain)
    {
        if (_modelFallbackApi is not { } api) return;
        _modelFallbackSaving = true;
        SetModelFallbackEnabled(false);
        string? code;
        try
        {
            code = await api.SaveModelFallbackChainAsync(chain);
        }
        finally
        {
            _modelFallbackSaving = false;
        }

        ShowModelFallbackStatus(code is null ? null : "Ru could not save the fallback models.");
        await LoadModelFallbackAsync();
    }

    private void ShowModelFallbackStatus(string? message)
    {
        ModelFallbackStatus.Text = message ?? string.Empty;
        ModelFallbackStatus.Visibility = message is null ? Visibility.Collapsed : Visibility.Visible;
    }
}
