using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RuApp.Services;

namespace RuApp.Views;

/// <summary>
/// The "Auto-compact" card: for the main agent and, separately, for subagents, the Host's
/// automatic trigger or a token count the user sets. The Host stores and validates both;
/// this card reads them back after every failed save.
/// </summary>
public sealed partial class SettingsView
{
    private sealed record AutoCompactControls(string Field, ComboBox Mode, Grid TokensRow, NumberBox Tokens);

    private ApiService? _autoCompactApi;
    private bool _applyingAutoCompact;
    private AutoCompactControls[]? _autoCompactControls;

    private AutoCompactControls[] AutoCompactTargets => _autoCompactControls ??=
    [
        new(CompactionTriggerSetting.Field, AutoCompactModeBox, AutoCompactTokensRow, AutoCompactTokensBox),
        new(CompactionTriggerSetting.SubagentField, SubagentAutoCompactModeBox, SubagentAutoCompactTokensRow,
            SubagentAutoCompactTokensBox),
    ];

    private async Task LoadAutoCompactAsync()
    {
        if (_autoCompactApi is not { } api) return;
        var (loaded, run, subagent) = await api.GetCompactionTriggersAsync();
        SetAutoCompactEnabled(loaded);
        if (!loaded) return;
        ShowAutoCompact(AutoCompactTargets[0], run);
        ShowAutoCompact(AutoCompactTargets[1], subagent);
    }

    private void SetAutoCompactEnabled(bool enabled)
    {
        foreach (var target in AutoCompactTargets)
        {
            target.Mode.IsEnabled = enabled;
            target.Tokens.IsEnabled = enabled;
        }
    }

    private void ShowAutoCompact(AutoCompactControls target, long? tokens)
    {
        _applyingAutoCompact = true;
        try
        {
            target.Mode.SelectedIndex = tokens is null ? 0 : 1;
            target.Tokens.Value = tokens is { } value ? value : double.NaN;
            target.TokensRow.Visibility = tokens is null ? Visibility.Collapsed : Visibility.Visible;
        }
        finally
        {
            _applyingAutoCompact = false;
        }
    }

    private AutoCompactControls? AutoCompactTargetOf(object sender)
    {
        foreach (var target in AutoCompactTargets)
            if (ReferenceEquals(sender, target.Mode) || ReferenceEquals(sender, target.Tokens)) return target;
        return null;
    }

    private async void OnAutoCompactModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_applyingAutoCompact || AutoCompactTargetOf(sender) is not { } target) return;
        var custom = (target.Mode.SelectedItem as ComboBoxItem)?.Tag as string == "custom";
        target.TokensRow.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
        if (!custom)
        {
            await SaveAutoCompactAsync(target, null);
            return;
        }

        // Switching to a token count saves once a valid number is in the box.
        if (CompactionTriggerSetting.FromInput(target.Tokens.Value) is { } tokens)
            await SaveAutoCompactAsync(target, tokens);
        else
            target.Tokens.Focus(FocusState.Programmatic);
    }

    private async void OnAutoCompactTokensChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_applyingAutoCompact || AutoCompactTargetOf(sender) is not { } target) return;
        if (CompactionTriggerSetting.FromInput(args.NewValue) is { } tokens)
            await SaveAutoCompactAsync(target, tokens);
    }

    private async Task SaveAutoCompactAsync(AutoCompactControls target, long? tokens)
    {
        if (_autoCompactApi is not { } api) return;
        SetAutoCompactEnabled(false);
        // The API call reports failures as a code; a refused save shows what the Host kept.
        if (await api.SaveCompactionTriggerTokensAsync(target.Field, tokens) is null)
        {
            SetAutoCompactEnabled(true);
            return;
        }

        await LoadAutoCompactAsync();
    }
}
