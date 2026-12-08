using RuApp.Models;
using Xunit;

namespace RuApp.Tests;

/// <summary>The OpenRouter card in Settings (ADR 0062).</summary>
public sealed partial class SettingsViewModelTests
{
    [Fact]
    public async Task A_saved_openrouter_key_hides_the_card_and_its_editor_says_the_key_is_saved()
    {
        var backend = new FakeBackend
        {
            Settings = new AppSettingsDto { BackendChoice = "models.dev:openrouter" },
            KeyIds = ["openrouter"],
        };
        using var viewModel = NewViewModel();
        await viewModel.AttachAsync(backend, new FakeCatalog());

        Assert.False(viewModel.IsOpenRouterCardVisible);
        Assert.Contains(viewModel.ConfiguredProviders, row => row.Choice == "models.dev:openrouter");
        Assert.StartsWith("Saved", viewModel.ModelsDevKeyPlaceholder, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Signing_in_to_openrouter_replaces_the_card_with_a_provider_row()
    {
        var backend = new FakeBackend { Settings = new AppSettingsDto { BackendChoice = "models.dev:302ai" } };
        using var viewModel = NewViewModel();
        viewModel.OpenBrowser = _ => Task.CompletedTask;
        await viewModel.AttachAsync(backend, new FakeCatalog());
        Assert.True(viewModel.IsOpenRouterCardVisible);
        Assert.Equal("sk-...", viewModel.ModelsDevKeyPlaceholder);

        backend.KeyIds = ["openrouter"];
        await viewModel.SignInWithOpenRouterCommand.ExecuteAsync(null);

        Assert.False(viewModel.IsOpenRouterCardVisible);
        Assert.False(viewModel.HasOpenRouterMessage);
        Assert.Contains(viewModel.ConfiguredProviders, row => row.Choice == "models.dev:openrouter");
    }
}
