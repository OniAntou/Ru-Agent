using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using RuApp.Services;

namespace RuApp.Views;

/// <summary>
/// The global AI session titles toggle (ADR 0076). The Host validates partial saves
/// and owns the stored default (on); this card always re-reads the stored value after
/// a save so a refused write never leaves a false toggle on screen.
/// </summary>
public sealed partial class SettingsView
{
    private ApiService? _aiSessionTitlesApi;
    private bool _applyingAiSessionTitles;

    private async Task LoadAiSessionTitlesAsync()
    {
        if (_aiSessionTitlesApi is not { } api) return;
        var enabled = await api.GetAiSessionTitlesEnabledAsync();
        _applyingAiSessionTitles = true;
        try
        {
            AiSessionTitlesToggle.IsEnabled = enabled is not null;
            if (enabled is { } value) AiSessionTitlesToggle.IsOn = value;
        }
        finally
        {
            _applyingAiSessionTitles = false;
        }
    }

    private async void OnAiSessionTitlesToggled(object sender, RoutedEventArgs e)
    {
        if (_applyingAiSessionTitles || _aiSessionTitlesApi is not { } api) return;
        AiSessionTitlesToggle.IsEnabled = false;
        await api.SaveAiSessionTitlesEnabledAsync(AiSessionTitlesToggle.IsOn);
        await LoadAiSessionTitlesAsync();
    }
}
