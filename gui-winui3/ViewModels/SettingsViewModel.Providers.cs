using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RuApp.Models;
using RuApp.Services;

namespace RuApp.ViewModels;

/// <summary>The provider overview and its inline editor; credentials keep their existing owner.</summary>
public sealed partial class SettingsViewModel
{
    public ObservableCollection<ProviderRow> CatalogProviderRows { get; } = new();
    public ObservableCollection<ConfiguredProviderRow> ConfiguredProviders { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsProviderOverviewVisible))]
    public partial bool IsProviderEditorOpen { get; private set; }

    /// <summary>The "Custom model API" editor for named custom providers (ADR 0034).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsProviderOverviewVisible))]
    public partial bool IsCustomEditorOpen { get; private set; }

    public bool IsProviderOverviewVisible => !IsProviderEditorOpen && !IsCustomEditorOpen;

    public CustomProviderEditorViewModel? CustomEditor { get; private set; }

    /// <summary>Connects the editor; closing it reloads the providers it may have changed.</summary>
    internal void AttachCustomEditor(CustomProviderEditorViewModel editor)
    {
        if (CustomEditor is not null) CustomEditor.Closed -= OnCustomEditorClosed;
        CustomEditor = editor ?? throw new ArgumentNullException(nameof(editor));
        CustomEditor.Closed += OnCustomEditorClosed;
    }

    private void OnCustomEditorClosed(object? sender, bool changed)
    {
        IsCustomEditorOpen = false;
        if (changed) _ = LoadAsync();
    }

    private void OpenCustomEditor(string? id)
    {
        if (CustomEditor is null || IsLoading || !IsProviderNavigationEnabled) return;
        CustomEditor.Open(_lastSettings, id);
        IsCustomEditorOpen = true;
    }

    [ObservableProperty] public partial bool HasNoConfiguredProviders { get; private set; } = true;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsProviderManagementEnabled))]
    public partial bool IsProviderNavigationEnabled { get; private set; } = true;
    [ObservableProperty] public partial bool IsCustomSignOutVisible { get; private set; }
    [ObservableProperty] public partial bool IsSavedProviderKeyVisible { get; private set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProviderOverviewMessage))]
    public partial string ProviderOverviewMessage { get; private set; } = string.Empty;

    public bool IsProviderManagementEnabled => !IsLoading && IsProviderNavigationEnabled;
    public bool HasProviderOverviewMessage => ProviderOverviewMessage.Length > 0;

    partial void OnIsLoadingChanged(bool value) => RefreshProviderManagement();
    partial void OnProviderOverviewMessageChanged(string value) => RefreshProviderManagement();

    [RelayCommand]
    private Task ReloadProvidersAsync() => LoadAsync();

    [RelayCommand]
    private void AddCustomProvider() => OpenCustomEditor(null);

    [RelayCommand]
    private void EditProvider(string? choice)
    {
        if (CustomProviderPolicy.IsCustomChoice(choice)) OpenCustomEditor(CustomProviderPolicy.IdOf(choice!));
        else OpenProviderEditor(choice);
    }

    private void OpenProviderEditor(string? choice)
    {
        if (IsLoading || !IsProviderNavigationEnabled || string.IsNullOrWhiteSpace(choice)) return;
        var row = ProviderRows.FirstOrDefault(row => row.Value == choice)
            ?? (ConfiguredProviders.Any(row => row.Choice == choice)
                ? new ProviderRow(choice, ProviderSetupGuidance.DisplayName(choice)) : null);
        if (row is null) return;
        SelectProvider(row);
    }

    [RelayCommand]
    private async Task ReturnToProvidersAsync()
    {
        if (IsLoading) return;
        IsProviderNavigationEnabled = false;
        try
        {
            CancelDelay(ref _autoSaveDelay);
            // Don't discard a pending key or let it follow the next editor selection.
            if (!await SettlePendingKeyAsync())
            {
                return;
            }
            CancelDelay(ref _customKeyProbeDelay);
            if (HasUnsavedCustomKey)
            {
                await ProbeCustomKeyAsync();
                if (HasUnsavedCustomKey) return;
            }
            if (!await SaveSettingsAsync())
            {
                ShowProviderTest(new ProviderConnectionTest(ProviderConnectionTest.ErrorTone,
                    "Could not save changes. Try again before leaving this provider."));
                return;
            }
            await LoadAsync();
            IsProviderEditorOpen = false;
        }
        finally
        {
            IsProviderNavigationEnabled = true;
        }
    }

    private void RefreshProviderManagement()
    {
        RefreshChatGptPlan();
        RefreshOpenRouter();
        RefreshLocalModels();
        IsCustomSignOutVisible = _lastSettings?.HasCustomKey == true;
        IsSavedProviderKeyVisible = ProviderChoice is "openai" or "anthropic";
        var rows = _modelsDevKeyIds.Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(id => new ConfiguredProviderRow(ProviderSetupGuidance.ModelsDevPrefix + id,
                _modelsDevNames.TryGetValue(id, out var name) ? name : id, false,
                ProviderKeyStatusText.Saved(_lastSettings, ProviderSetupGuidance.ModelsDevPrefix + id.ToLowerInvariant())))
            .ToList();
        if (_lastSettings?.HasCustomKey == true ||
            string.Equals(_lastSettings?.BackendChoice, "custom", StringComparison.OrdinalIgnoreCase))
        {
            rows.Add(new("custom", "Custom OpenAI server (saved key)", true,
                _lastSettings?.HasCustomKey == true ? ProviderKeyStatusText.Saved(_lastSettings, "Custom OpenAI") : "Endpoint configured"));
        }
        foreach (var provider in _lastSettings?.CustomProviders ?? new())
        {
            var hasKey = _lastSettings?.CustomProviderKeys?.Contains(provider.Id) == true;
            var models = provider.Models.Count == 1 ? "1 model" : $"{provider.Models.Count} models";
            var key = hasKey
                ? ProviderKeyStatusText.Saved(_lastSettings, CustomProviderPolicy.Backend(provider.Id)).ToLowerInvariant()
                : "no key";
            rows.Add(new(CustomProviderPolicy.Backend(provider.Id), provider.DisplayName, true,
                $"{CustomProviderPolicy.ProtocolLabel(provider.Protocol)} · {models} · {key}"));
        }
        if (_lastSettings?.HasOpenAiKey == true)
            rows.Add(new("openai", "OpenAI (saved key)", false, ProviderKeyStatusText.Saved(_lastSettings, "OpenAI")));
        if (_lastSettings?.HasAnthropicKey == true)
            rows.Add(new("anthropic", "Anthropic (saved key)", false, ProviderKeyStatusText.Saved(_lastSettings, "Anthropic")));
        ConfiguredProviders.Clear();
        foreach (var row in rows.OrderBy(row => row.DisplayName, StringComparer.OrdinalIgnoreCase))
            ConfiguredProviders.Add(row);
        HasNoConfiguredProviders = ConfiguredProviders.Count == 0 && !IsLoading && !HasProviderOverviewMessage;
    }
}

public sealed record ConfiguredProviderRow(string Choice, string DisplayName, bool IsCustom, string Status)
{
    public string EditAutomationName => $"Edit {DisplayName}";
}
