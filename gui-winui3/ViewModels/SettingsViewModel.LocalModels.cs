using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RuApp.Models;
using RuApp.Services;

namespace RuApp.ViewModels;

/// <summary>
/// The Local models card (ADR 0063): Ollama or LM Studio found on this PC is added, on
/// request, as an ordinary named custom provider. A server already added shows again only
/// when it has something new to offer or a context window to warn about.
/// </summary>
public sealed partial class SettingsViewModel
{
    /// <summary>Ollama's documented minimum context for agents and coding tools.</summary>
    internal const int RecommendedLocalContextWindow = 64_000;

    private IReadOnlyList<LocalModelServerDto> _localServers = [];
    private int _localDetection;

    public ObservableCollection<LocalServerRow> LocalServerRows { get; } = new();

    [ObservableProperty]
    public partial bool HasLocalServers { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLocalModelsMessage))]
    public partial string LocalModelsMessage { get; private set; } = string.Empty;

    public bool HasLocalModelsMessage => LocalModelsMessage.Length > 0;

    [RelayCommand]
    private async Task DetectLocalModelsAsync()
    {
        var backend = _backend;
        if (backend is null) return;
        var detection = ++_localDetection;
        try
        {
            var servers = await backend.GetLocalModelServersAsync();
            if (detection != _localDetection || !ReferenceEquals(backend, _backend)) return;
            _localServers = servers;
        }
        catch (Exception ex)
        {
            // Started without being awaited: trace instead of faulting unobserved.
            GuiDiagnosticWriter.AppendTraceLine($"[SettingsViewModel] Local model detection failed: {ex.Message}");
            return;
        }

        RefreshLocalModels();
    }

    private void RefreshLocalModels()
    {
        LocalServerRows.Clear();
        // Without the stored list, an added server would be offered a second time.
        if (_lastSettings is not null)
        {
            foreach (var server in _localServers)
            {
                if (DescribeLocalServer(server, _lastSettings.CustomProviders) is { } row) LocalServerRows.Add(row);
            }
        }

        HasLocalServers = LocalServerRows.Count > 0;
    }

    [RelayCommand]
    private async Task AddLocalServerAsync(string? kind)
    {
        var backend = _backend;
        var server = _localServers.FirstOrDefault(server => server.Kind == kind);
        if (backend is null || server is null || !IsProviderNavigationEnabled || IsLoading) return;
        IsProviderNavigationEnabled = false;
        try
        {
            LocalModelsMessage = string.Empty;
            // The save replaces the whole list, so it is built from what is stored now.
            var settings = await backend.GetSettingsAsync();
            if (settings is null)
            {
                LocalModelsMessage = "Could not read your settings. Try again.";
                return;
            }

            var providers = (settings.CustomProviders ?? new()).ToList();
            var index = providers.FindIndex(provider => IsSameServer(provider.BaseUrl, server.BaseUrl));
            if (index >= 0) providers[index] = Merge(providers[index], server);
            else providers.Add(NewProvider(server, providers));
            var result = await backend.SaveCustomProvidersAsync(providers);
            if (!result.Success)
            {
                LocalModelsMessage = result.Message.Length > 0 ? result.Message : $"Could not save {server.Name}.";
                return;
            }

            await LoadAsync();
        }
        finally
        {
            IsProviderNavigationEnabled = true;
        }
    }

    private static LocalServerRow? DescribeLocalServer(LocalModelServerDto server, List<CustomProviderDto>? providers)
    {
        var added = providers?.FirstOrDefault(provider => IsSameServer(provider.BaseUrl, server.BaseUrl));
        // What Ru will believe about each model: the server's window, else the one stored.
        var models = added is null ? server.Models : Merge(added, server).Models;
        var detected = server.Models.Select(model => model.Id).ToHashSet(StringComparer.Ordinal);
        var inUse = models.Where(model => detected.Contains(model.Id)).ToList();
        var small = inUse.Where(model => model.ContextWindow < RecommendedLocalContextWindow).ToList();
        var unknown = inUse.Count(model => model.ContextWindow is null);

        var action = string.Empty;
        if (added is null && server.Models.Count > 0) action = "Add";
        else if (added is not null && !SameModels(added.Models, models)) action = "Update";
        if (added is not null && action.Length == 0 && small.Count == 0 && unknown == 0) return null;

        var summary = server.Models.Count switch
        {
            0 when server.SkippedWithoutTools > 0 =>
                "Running, but no model here can call tools. Ru needs a model with tool calling.",
            0 => "Running, but it has no model for Ru yet. Download one with tool calling, then choose Check again.",
            1 => "Running with 1 model.",
            var count => $"Running with {count} models.",
        };
        if (server.Models.Count > 0 && server.SkippedWithoutTools > 0)
            summary += $" Left out {server.SkippedWithoutTools} without tool calling.";

        var warnings = new List<string>();
        if (small.Count > 0)
        {
            var smallest = small.Min(model => model.ContextWindow!.Value);
            warnings.Add($"Context window is small ({smallest:N0} tokens; {RecommendedLocalContextWindow:N0} or more is recommended). "
                + "Ru's instructions and tools may not fit: runs can fail or lose earlier instructions. " + HowToRaise(server.Kind));
        }

        if (unknown > 0)
        {
            warnings.Add($"Context window not verified for {(unknown == 1 ? "1 model" : $"{unknown} models")}: "
                + $"Ru assumes a very large one, and {server.Name} may silently cut off long tasks. "
                + (action == "Add" ? "Add, send" : "Send")
                + " one message with the model, then choose Check again and Update.");
        }

        return new LocalServerRow(server.Kind, server.Name, summary, string.Join(Environment.NewLine, warnings), action);
    }

    private static string HowToRaise(string kind) => kind == "ollama"
        ? "Raise the context length in Ollama's settings (or set OLLAMA_CONTEXT_LENGTH) and restart Ollama."
        : "Reload the model in LM Studio with a larger context length.";

    private static CustomProviderDto NewProvider(LocalModelServerDto server, IReadOnlyList<CustomProviderDto> existing)
    {
        var stem = server.Kind == "lmstudio" ? "lm-studio" : server.Kind;
        var id = stem;
        for (var number = 2; existing.Any(provider => provider.Id == id); number++) id = $"{stem}-{number}";
        return new CustomProviderDto
        {
            Id = id,
            DisplayName = server.Name,
            BaseUrl = server.BaseUrl,
            Protocol = "chat_completions",
            Models = server.Models.ToList(),
        };
    }

    /// <summary>Keeps the user's models, adds new ones, and takes a window only when the server reports one.</summary>
    private static CustomProviderDto Merge(CustomProviderDto provider, LocalModelServerDto server)
    {
        var detected = server.Models.ToDictionary(model => model.Id, StringComparer.Ordinal);
        var models = provider.Models.Select(model => new CustomProviderModelDto
        {
            Id = model.Id,
            ContextWindow = detected.GetValueOrDefault(model.Id)?.ContextWindow ?? model.ContextWindow,
        }).ToList();
        var known = models.Select(model => model.Id).ToHashSet(StringComparer.Ordinal);
        models.AddRange(server.Models.Where(model => !known.Contains(model.Id)));
        return new CustomProviderDto
        {
            Id = provider.Id,
            DisplayName = provider.DisplayName,
            BaseUrl = provider.BaseUrl,
            Protocol = provider.Protocol,
            Models = models,
        };
    }

    private static bool SameModels(IReadOnlyList<CustomProviderModelDto> left, IReadOnlyList<CustomProviderModelDto> right) =>
        left.Select(model => (model.Id, model.ContextWindow)).SequenceEqual(right.Select(model => (model.Id, model.ContextWindow)));

    /// <summary>The same local server, however its loopback address was typed.</summary>
    private static bool IsSameServer(string stored, string detected) =>
        Uri.TryCreate(stored, UriKind.Absolute, out var left) && Uri.TryCreate(detected, UriKind.Absolute, out var right)
        && left.IsLoopback && right.IsLoopback && left.Port == right.Port;
}

/// <summary>One detected server. <paramref name="Action"/> is "Add", "Update" or empty.</summary>
public sealed record LocalServerRow(string Kind, string Name, string Summary, string Warning, string Action)
{
    public bool HasWarning => Warning.Length > 0;
    public bool HasAction => Action.Length > 0;
    public string ActionAutomationName => $"{Action} {Name}";
}
