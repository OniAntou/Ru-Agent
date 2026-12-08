using RuApp.Models;
using RuApp.ViewModels;
using Xunit;

namespace RuApp.Tests;

public sealed partial class SettingsViewModelTests
{
    private static LocalModelServerDto Ollama(params (string Id, int? Window)[] models) => new()
    {
        Kind = "ollama",
        Name = "Ollama",
        BaseUrl = "http://127.0.0.1:11434/v1",
        Models = models.Select(model => new CustomProviderModelDto { Id = model.Id, ContextWindow = model.Window }).ToList(),
    };

    private static CustomProviderDto Added(string baseUrl, params (string Id, int? Window)[] models) => new()
    {
        Id = "mine",
        DisplayName = "Mine",
        BaseUrl = baseUrl,
        Models = models.Select(model => new CustomProviderModelDto { Id = model.Id, ContextWindow = model.Window }).ToList(),
    };

    [Fact]
    public async Task A_detected_server_is_added_as_a_custom_provider_and_keeps_the_others()
    {
        var other = Added("https://example.com/v1", ("remote", null));
        other.Id = "ollama";
        var backend = new FakeBackend { LocalServers = [Ollama(("qwen:7b", 65536))] };
        backend.Settings.CustomProviders = [other];
        using var viewModel = NewViewModel();
        await viewModel.AttachAsync(backend, new FakeCatalog());

        var row = Assert.Single(viewModel.LocalServerRows);
        Assert.Equal("Add", row.Action);
        Assert.False(row.HasWarning);

        await viewModel.AddLocalServerCommand.ExecuteAsync("ollama");

        var saved = Assert.Single(backend.SavedProviders);
        Assert.Equal(["ollama", "ollama-2"], saved.Select(provider => provider.Id));
        Assert.Equal("http://127.0.0.1:11434/v1", saved[1].BaseUrl);
        Assert.Equal("chat_completions", saved[1].Protocol);
        Assert.Equal(65536, Assert.Single(saved[1].Models).ContextWindow);
        // Added and healthy: nothing left to offer, so the card goes.
        Assert.False(viewModel.HasLocalServers);
    }

    [Theory]
    [InlineData(4096, "small")]
    [InlineData(null, "not verified")]
    public async Task A_small_or_unknown_context_window_is_warned_about(int? window, string expected)
    {
        var backend = new FakeBackend { LocalServers = [Ollama(("qwen:7b", window))] };
        backend.Settings.CustomProviders = [Added("http://localhost:11434/v1", ("qwen:7b", window))];
        using var viewModel = NewViewModel();
        await viewModel.AttachAsync(backend, new FakeCatalog());

        var row = Assert.Single(viewModel.LocalServerRows);
        Assert.Contains(expected, row.Warning);
        Assert.False(row.HasAction);
    }

    [Fact]
    public async Task Update_keeps_the_users_models_and_takes_only_windows_the_server_reports()
    {
        var backend = new FakeBackend { LocalServers = [Ollama(("a", 65536), ("b", null), ("new", 128000))] };
        backend.Settings.CustomProviders = [Added("http://localhost:11434/v1", ("gone", 9000), ("a", 4096), ("b", 70000))];
        using var viewModel = NewViewModel();
        await viewModel.AttachAsync(backend, new FakeCatalog());
        Assert.Equal("Update", Assert.Single(viewModel.LocalServerRows).Action);

        await viewModel.AddLocalServerCommand.ExecuteAsync("ollama");

        var saved = Assert.Single(Assert.Single(backend.SavedProviders));
        Assert.Equal("mine", saved.Id);
        Assert.Equal("http://localhost:11434/v1", saved.BaseUrl);
        Assert.Equal(
            [("gone", 9000), ("a", 65536), ("b", 70000), ("new", 128000)],
            saved.Models.Select(model => (model.Id, model.ContextWindow!.Value)));
    }

    [Theory]
    [InlineData(0, "no model for Ru yet")]
    [InlineData(2, "can call tools")]
    public async Task A_server_with_nothing_to_add_says_why(int skipped, string expected)
    {
        var server = Ollama();
        server.SkippedWithoutTools = skipped;
        using var viewModel = NewViewModel();
        await viewModel.AttachAsync(new FakeBackend { LocalServers = [server] }, new FakeCatalog());

        var row = Assert.Single(viewModel.LocalServerRows);
        Assert.Contains(expected, row.Summary);
        Assert.False(row.HasAction);
    }

    [Fact]
    public async Task Nothing_is_saved_when_the_stored_list_cannot_be_read()
    {
        var backend = new FakeBackend { LocalServers = [Ollama(("a", 65536))] };
        using var viewModel = NewViewModel();
        await viewModel.AttachAsync(backend, new FakeCatalog());
        backend.GetSettingsOverride = _ => Task.FromResult<AppSettingsDto?>(null);

        await viewModel.AddLocalServerCommand.ExecuteAsync("ollama");

        Assert.Empty(backend.SavedProviders);
        Assert.True(viewModel.HasLocalModelsMessage);
    }
}
