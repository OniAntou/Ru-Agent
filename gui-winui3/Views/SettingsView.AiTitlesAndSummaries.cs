using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using RuApp.Services;

namespace RuApp.Views;

/// <summary>
/// The global AI session titles &amp; activity toggle (ADR 0076). The Host validates
/// partial saves and owns the stored default (on); this card always re-reads the stored
/// value after a save so a refused write never leaves a false toggle on screen.
/// </summary>
public sealed partial class SettingsView
{
    private ApiService? _aiTitlesAndSummariesApi;
    private bool _applyingAiTitlesAndSummaries;

    private async Task LoadAiTitlesAndSummariesAsync()
    {
        if (_aiTitlesAndSummariesApi is not { } api) return;
        var enabled = await api.GetAiTitlesAndSummariesEnabledAsync();
        _applyingAiTitlesAndSummaries = true;
        try
        {
            AiTitlesAndSummariesToggle.IsEnabled = enabled is not null;
            if (enabled is { } value) AiTitlesAndSummariesToggle.IsOn = value;
        }
        finally
        {
            _applyingAiTitlesAndSummaries = false;
        }
    }

    private async void OnAiTitlesAndSummariesToggled(object sender, RoutedEventArgs e)
    {
        if (_applyingAiTitlesAndSummaries || _aiTitlesAndSummariesApi is not { } api) return;
        AiTitlesAndSummariesToggle.IsEnabled = false;
        await api.SaveAiTitlesAndSummariesEnabledAsync(AiTitlesAndSummariesToggle.IsOn);
        await LoadAiTitlesAndSummariesAsync();
    }
}
