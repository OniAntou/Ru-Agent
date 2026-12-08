using RuAgent.Protocol.Providers;

namespace RuApp.Services;

/// <summary>
/// What the quota card describes (ADR 0064). A new <see cref="Key"/> is the only thing that
/// makes the card read again.
/// </summary>
internal sealed record QuotaCardTarget(string Backend, string Key, bool Working)
{
    /// <summary>Only catalog providers report a quota; others are not asked about.</summary>
    internal bool Reads => Backend.StartsWith("models.dev:", StringComparison.OrdinalIgnoreCase);

    /// <summary>The figures can be moving, so they are worth asking for again.</summary>
    internal bool Polls => Reads && Working;

    internal static QuotaCardTarget For(string? sessionId, AgentRunModel? run, string selectedBackend)
    {
        // A live run keeps the provider it was pinned to; otherwise the next run's.
        var live = run is not null && run.SessionId == sessionId
            && !AgentRunController.IsTerminalStatus(run.Status) ? run : null;
        var backend = live?.ProviderBackend is { Length: > 0 } pinned ? pinned : selectedBackend;
        backend = ProviderAliases.Normalize(backend) ?? backend;
        return new(backend, $"{sessionId}|{backend}|{live?.RunId}",
            live is not null && !WaitsOnTheUser(live.Status) && !WaitsOnTheUser(live.HistoryWaitKind));
    }

    // A run parked on a prompt spends nothing, however long the answer takes.
    private static bool WaitsOnTheUser(string? status) => status is
        "waiting_approval" or "waiting_user" or "waiting_input" or "waiting_user_input" or "waiting_workspace_trust";
}
