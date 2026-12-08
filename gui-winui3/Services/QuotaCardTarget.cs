using RuAgent.Protocol.Providers;

namespace RuApp.Services;

/// <summary>
/// What the quota card describes (ADR 0064). A new <see cref="Key"/> is the only thing that
/// makes the card read again.
/// </summary>
internal sealed record QuotaCardTarget(string Backend, string Key)
{
    /// <summary>Only catalog providers report a quota; others are not asked about.</summary>
    internal bool Reads => Backend.StartsWith("models.dev:", StringComparison.OrdinalIgnoreCase);

    internal static QuotaCardTarget For(string? sessionId, AgentRunModel? run, string selectedBackend)
    {
        // A live run keeps the provider it was pinned to; otherwise the next run's.
        var live = run is not null && run.SessionId == sessionId
            && !AgentRunController.IsTerminalStatus(run.Status) ? run : null;
        var backend = live?.ProviderBackend is { Length: > 0 } pinned ? pinned : selectedBackend;
        backend = ProviderAliases.Normalize(backend) ?? backend;
        return new(backend, $"{sessionId}|{backend}|{live?.RunId}");
    }
}
