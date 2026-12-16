using RuAgent.Harness.Core;
using RuAgent.Harness.Persistence;
using RuAgent.Harness.Persistence.Subagents;
using RuAgent.Protocol.Subagents;
using RuBackend.Business.Settings;
using RuBackend.Providers;

namespace RuBackend.Harness.Subagents;

/// <summary>
/// The user's model and reasoning choice for one child's next attempt (ADR 0022 amendment,
/// 2026-12-16). The choice is resolved now, as a run pin would be, against a signed-in
/// provider's catalog with the chosen effort, so an unavailable model or effort fails here
/// with a named code instead of at the continuation. It never touches a running attempt's
/// pin, never sends the child a message and grants no execution authority. Like the
/// spawn-time model override, the provider must have a stored sign-in, even a custom
/// endpoint that ordinarily supports keyless use.
/// </summary>
public sealed class SubagentModelOverrideService(SqliteSubagentStore agents, ISettingsStore settings,
    AgentProviderSnapshotFactory snapshots, ICredentialStore credentials, ITimeProvider time)
{
    private const int MaxModelChars = 256;
    private const int MaxEffortChars = 32;

    public async Task SetAsync(RunId root, string agentId, SubagentModelRequest request, CancellationToken ct)
    {
        var backend = SettingsTransitionService.TryNormalizeBackend(request.Backend?.Trim() ?? "")
            ?? throw new HarnessStoreException("invalid_subagent_arguments");
        var model = request.Model?.Trim() ?? "";
        var effort = string.IsNullOrWhiteSpace(request.ReasoningEffort) ? "default" : request.ReasoningEffort.Trim();
        if (model.Length is 0 or > MaxModelChars || model.Any(char.IsControl)
            || effort.Length > MaxEffortChars || effort.Any(char.IsControl))
            throw new HarnessStoreException("invalid_subagent_arguments");
        AgentRunProviderSelection selection;
        try
        {
            var account = ProviderSelection.CredentialAccountForAlias(backend);
            if (account is null || string.IsNullOrWhiteSpace(await credentials.GetAsync("Ru", account, ct).ConfigureAwait(false)))
                throw new HarnessStoreException("subagent_model_unavailable_signed_in");
            var current = await settings.ReadAsync(ct).ConfigureAwait(false);
            selection = await snapshots.DescribeSelectionAsync(AdvisorPolicy.CandidateFor(current, backend, model), ct,
                requireCatalogModel: true, reasoningEffort: effort).ConfigureAwait(false);
        }
        catch (ProviderCatalogException error) { throw new HarnessStoreException(error.Code); }
        catch (Exception error) when (error is ArgumentException or HttpRequestException or IOException
            or UnknownProviderAliasException || (error is OperationCanceledException && !ct.IsCancellationRequested))
        { throw new HarnessStoreException("subagent_model_unavailable"); }
        await agents.SetModelOverrideAsync(root, agentId, selection, effort, time.UtcNow, ct).ConfigureAwait(false);
    }

    public Task ClearAsync(RunId root, string agentId, CancellationToken ct) => agents.ClearModelOverrideAsync(root, agentId, ct);
}
