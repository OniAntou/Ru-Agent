using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RuApp.Models;
using RuApp.Services;

namespace RuApp.Views;

/// <summary>
/// The Plugins tab's web search card: which search API web_search uses with the user's own
/// key. The Host keeps the choice and the keys (one per provider, in Windows Credential
/// Manager); this card only shows whether a key is stored, never the key.
/// </summary>
public sealed partial class CustomizeView
{
    private IReadOnlyCollection<string> _webSearchKeys = [];
    private string? _savedWebSearchProvider;
    private bool _applyingWebSearch;

    private async Task LoadWebSearchSettingsAsync(ApiService api, long generation)
    {
        var settings = await api.GetWebSearchSettingsAsync();
        if (!_active || generation != _activationGeneration || !ReferenceEquals(api, _api) || settings is null) return;
        _savedWebSearchProvider = settings.Provider;
        _webSearchKeys = settings.KeyedProviders.ToHashSet(StringComparer.Ordinal);
        _applyingWebSearch = true;
        try
        {
            WebSearchProviderBox.SelectedItem = WebSearchProviderBox.Items.OfType<ComboBoxItem>()
                .FirstOrDefault(item => (string)item.Tag == (_savedWebSearchProvider ?? string.Empty))
                ?? WebSearchProviderBox.Items[0];
        }
        finally { _applyingWebSearch = false; }
        WebSearchKeyBox.Password = string.Empty;
        UpdateWebSearchCard();
        WebSearchStatusText.Text = _savedWebSearchProvider is null
            ? "Using the built-in engines."
            : $"Using {ProviderName(_savedWebSearchProvider)} with your key{OnProviderSearchNote}";
    }

    private string? SelectedWebSearchProvider =>
        WebSearchProviderBox.SelectedItem is ComboBoxItem { Tag: string tag } && tag.Length > 0 ? tag : null;

    private void OnWebSearchProviderChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_applyingWebSearch) return;
        WebSearchKeyBox.Password = string.Empty;
        WebSearchStatusText.Text = string.Empty;
        UpdateWebSearchCard();
    }

    private void UpdateWebSearchCard()
    {
        var provider = SelectedWebSearchProvider;
        WebSearchKeyBox.IsEnabled = provider is not null;
        WebSearchKeyBox.PlaceholderText = provider is null
            ? "No key needed"
            : _webSearchKeys.Contains(provider) ? "Key saved; paste a new one to replace it" : "API key";
    }

    private async void OnWebSearchSaveClick(object sender, RoutedEventArgs e)
    {
        if (_api is not { } api) return;
        var provider = SelectedWebSearchProvider;
        var key = WebSearchKeyBox.Password;
        if (provider is not null && key.Length == 0 && !_webSearchKeys.Contains(provider))
        {
            WebSearchStatusText.Text = $"Paste your {ProviderName(provider)} API key first.";
            return;
        }

        WebSearchSaveButton.IsEnabled = false;
        try
        {
            var code = await api.SaveWebSearchProviderAsync(provider, key);
            if (code is null)
            {
                if (provider is not null && key.Length > 0)
                    _webSearchKeys = _webSearchKeys.Append(provider).ToHashSet(StringComparer.Ordinal);
                _savedWebSearchProvider = provider;
                WebSearchKeyBox.Password = string.Empty;
                UpdateWebSearchCard();
                WebSearchStatusText.Text = provider is null
                    ? "Saved. New searches use the built-in engines."
                    : $"Saved. New searches use {ProviderName(provider)}{OnProviderSearchNote}";
            }
            else
            {
                WebSearchStatusText.Text = code switch
                {
                    "web_search_key_required" => $"Paste your {ProviderName(provider ?? string.Empty)} API key first.",
                    "provider_key_malformed" => "Not saved: the key contains a line break or another control character.",
                    "provider_key_too_long" => "Not saved: the key is too long for Windows Credential Manager.",
                    _ => "Could not save the web search setting.",
                };
            }
        }
        catch (Exception error)
        {
            // async void: a failed save must leave the card usable and say so.
            GuiDiagnosticWriter.AppendTraceLine($"[Customize] Web search save failed: {error.GetType().Name}");
            WebSearchStatusText.Text = "Could not save the web search setting.";
        }
        finally
        {
            WebSearchSaveButton.IsEnabled = true;
        }
    }

    // ADR 0033: first-party Anthropic and OpenAI runs search through the model provider.
    private const string OnProviderSearchNote =
        ". Runs on Anthropic's or OpenAI's own API keep searching through that provider instead.";

    private static string ProviderName(string id) => id switch
    {
        "brave" => "Brave Search",
        "tavily" => "Tavily",
        "exa" => "Exa",
        _ => "the provider",
    };
}
