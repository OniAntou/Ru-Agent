using RuApp.Models;

namespace RuApp.Services;

public static class RetainedRunPresentation
{
    public static int? PublishedContextWindow(AgentRunModel? run, string? activeSessionId)
    {
        if (run is null
            || !string.Equals(run.SessionId, activeSessionId, StringComparison.Ordinal)
            || run.ContextWindowTokens is null or <= 0 or > int.MaxValue)
        {
            return null;
        }

        return (int)run.ContextWindowTokens.Value;
    }

    /// <summary>
    /// The context budget the meter paints against. A run created in this view starts
    /// from CreateAgentRunResponse, which is produced before the provider pin resolves,
    /// so its pinned window arrives only with a later run read or the history reload.
    /// Until then the selected model's catalog window is the same budget the idle meter
    /// shows; preferring the pinned window whenever the run publishes one preserves
    /// exact provider metadata on adopted or reloaded runs. A foreign or unpublished
    /// run never leaks its window into the active session's meter.
    /// </summary>
    public static int? MeterContextWindow(bool isRetainedRun, int? publishedRetainedWindow, int? selectedCatalogWindow)
    {
        if (isRetainedRun && publishedRetainedWindow is > 0)
        {
            return publishedRetainedWindow;
        }

        return selectedCatalogWindow is > 0 ? selectedCatalogWindow : null;
    }

    public static string Identity(AgentRunModel run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var model = run.ProviderModel ?? "model unknown";
        var modelLabel = string.IsNullOrWhiteSpace(run.ProviderModelLabel) ? model : run.ProviderModelLabel;
        var provider = string.IsNullOrWhiteSpace(run.ProviderBackend)
            ? "provider unknown"
            : run.ProviderBackend;
        var protocol = string.IsNullOrWhiteSpace(run.ProviderProtocol)
            ? "protocol unknown"
            : run.ProviderProtocol;
        var mode = string.IsNullOrWhiteSpace(run.ProviderCallingMode)
            ? "mode unknown"
            : run.ProviderCallingMode;

        var context = ModelContextSpecs.FormatPublishedContext(
            run.ContextWindowTokens is > 0 and <= int.MaxValue ? (int)run.ContextWindowTokens.Value : null) ?? "unknown";
        var source = string.IsNullOrWhiteSpace(run.ContextWindowSource) ? "source unknown" : run.ContextWindowSource;
        var version = string.IsNullOrWhiteSpace(run.ContextWindowVersion) ? "version unknown" : run.ContextWindowVersion;
        var reserve = run.OutputTokenReserve?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unknown";

        return $"Run pin: {modelLabel} [{model}] · {provider} · {protocol}/{mode} · window {context} ({source}/{version}) · output reserve {reserve}";
    }
}
