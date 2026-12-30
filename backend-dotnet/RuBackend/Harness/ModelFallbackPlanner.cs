using System.Text;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Persistence;
using RuBackend.Business.Settings;
using RuBackend.Providers;

namespace RuBackend.Harness;

/// <summary>
/// The run a model fallback creates (ADR 0066): its chain position, model, the effort the chain
/// names for that model ("default" for the provider's own; null when unreadable) and request.
/// </summary>
public sealed record ModelFallbackPlan(
    RunModelFallback Fallback,
    RunProviderIntent Target,
    WorkspaceId WorkspaceId,
    string Prompt,
    IReadOnlyList<string> Images,
    string? ReasoningEffort = null,
    IReadOnlyList<string>? SessionReferences = null);

/// <summary>Whether a fallback model can be pinned now: signed in and listed by its provider.</summary>
public interface IModelFallbackCandidates
{
    /// <summary>
    /// Whether <paramref name="candidate"/> would pin now with its own effort; with
    /// <paramref name="needsImageInput"/>, also whether it would read the request's images.
    /// </summary>
    Task<bool> IsPinnableAsync(SettingsSnapshot current, ModelFallbackCandidate candidate, bool needsImageInput,
        CancellationToken ct);
}

/// <summary>Checks a candidate the way a pin would resolve it, as the advisor's pin does (ADR 0047).</summary>
public sealed class SnapshotModelFallbackCandidates(AgentProviderSnapshotFactory snapshots) : IModelFallbackCandidates
{
    public async Task<bool> IsPinnableAsync(SettingsSnapshot current, ModelFallbackCandidate candidate, bool needsImageInput,
        CancellationToken ct)
    {
        try
        {
            // The same effort the fallback run's pin will use: one the model no longer offers
            // fails here (reasoning_unsupported) and the candidate is skipped.
            var selection = await snapshots.DescribeSelectionAsync(
                    AdvisorPolicy.CandidateFor(current, candidate.Intent.Backend, candidate.Intent.Model), ct,
                    requireCatalogModel: true, reasoningEffort: candidate.ReasoningEffort ?? "default")
                .ConfigureAwait(false);
            return !needsImageInput || ImageInputPolicy.IsPinned(selection);
        }
        catch (Exception error) when (error is ProviderCatalogException or ArgumentException or HttpRequestException
            or IOException or UnknownProviderAliasException
            || (error is OperationCanceledException && !ct.IsCancellationRequested))
        {
            // Signed out, removed from the catalog, or the catalog is unreachable: skip it.
            return false;
        }
    }
}

/// <summary>A named reason no fallback run is created, with the HTTP status it answers.</summary>
public sealed record ModelFallbackRefusal(int StatusCode, string Code, string Message);

/// <summary>
/// Decides a model fallback (ADR 0066). The client only names the failed run; the Host checks
/// that it is a root run of the session that failed with an eligible code, takes the next model
/// of the chain the run pinned, skips a model it cannot pin now, and repeats the failed run's
/// own request. A skipped model never runs, so it consumes neither a hop nor a model slot: a
/// chain whose first candidate is unusable still reaches the later ones, and at most five models
/// answer one request (the selected model and four fallbacks).
/// </summary>
public sealed class ModelFallbackPlanner(
    IHarnessEventStore store,
    SqliteAgentRunProviderSelectionStore selections,
    IModelFallbackCandidates candidates,
    ISettingsStore settings,
    HarnessPayloadStore payloads,
    AgentRunQueryService runs)
{
    public async Task<(ModelFallbackPlan? Plan, ModelFallbackRefusal? Refusal)> PlanAsync(
        string sessionId, string fallbackOf, CancellationToken ct)
    {
        RunId runId;
        try { runId = new RunId(fallbackOf); }
        catch (ArgumentException) { return Refuse(400, "invalid_fallback_of", "fallback_of_run_id invalid."); }

        var run = await store.GetRunAsync(runId, ct).ConfigureAwait(false);
        if (run is null || !string.Equals(run.SessionId.Value, sessionId, StringComparison.Ordinal))
            return Refuse(404, "run_not_found", "Run not found in this session.");
        if (run.State != HarnessRunState.Failed || !ModelFallbackPolicy.IsEligibleCode(run.TerminalErrorCode))
            return Refuse(409, ModelFallbackPolicy.IneligibleCode, "The run did not end with a quota, payment or rate limit.");
        var pinned = (await selections.GetAsync(runId, ct).ConfigureAwait(false))?.Selection;
        var pin = ModelFallbackPolicy.ReadPinned(pinned);
        // A second client asking for the same fallback gets the plan of the run already created,
        // so creation replays that run through its idempotency key instead of refusing.
        if (await selections.GetModelFallbackRunAsync(runId, ct).ConfigureAwait(false) is { } existing)
        {
            var record = await selections.GetModelFallbackAsync(existing, ct).ConfigureAwait(false);
            var target = await selections.GetIntentAsync(existing, ct).ConfigureAwait(false);
            if (record is null || target is null)
                return Refuse(409, ModelFallbackPolicy.ExistsCode, "The run already has a fallback run.");
            return (new ModelFallbackPlan(record, target, run.WorkspaceId,
                await ReadPromptAsync(runId, ct).ConfigureAwait(false),
                await ReadImagesAsync(runId, ct).ConfigureAwait(false),
                ModelFallbackPolicy.EffortFor(pin, target),
                await ReadSessionReferencesAsync(runId, ct).ConfigureAwait(false)), null);
        }

        if (pin is null || pin.Remaining.Count == 0)
            return Refuse(409, pin is null ? ModelFallbackPolicy.UnavailableCode : ModelFallbackPolicy.ExhaustedCode,
                pin is null ? "No model fallback chain applies to this run." : "The model fallback chain is used up.");

        var current = await settings.ReadAsync(ct).ConfigureAwait(false);
        var images = await ReadImagesAsync(runId, ct).ConfigureAwait(false);
        // A request whose images the failed model could see goes only to a model that sees them
        // too; a text-only model would answer without them. A text-only source sets no such bar.
        var needsImageInput = images.Count > 0 && ImageInputPolicy.IsPinned(pinned);
        for (var index = 0; index < pin.Remaining.Count; index++)
        {
            var candidate = pin.Remaining[index];
            if (!await candidates.IsPinnableAsync(current, candidate, needsImageInput, ct).ConfigureAwait(false)) continue;
            // Only an actual fallback run advances the hop: skipped candidates above were not
            // tried, so they do not consume the four-fallback budget.
            var fallback = new RunModelFallback(runId, pin.Hop + 1, run.TerminalErrorCode!,
                pin.Remaining.Skip(index + 1).ToArray());
            var prompt = await ReadPromptAsync(runId, ct).ConfigureAwait(false);
            return (new ModelFallbackPlan(fallback, candidate.Intent, run.WorkspaceId, prompt, images,
                candidate.ReasoningEffort ?? "default", await ReadSessionReferencesAsync(runId, ct).ConfigureAwait(false)), null);
        }

        return Refuse(409, ModelFallbackPolicy.ExhaustedCode, "No model left in the fallback chain can be used now.");
    }

    /// <summary>
    /// Whether a client may ask for a fallback of <paramref name="run"/>: it failed with an
    /// eligible code, its pin (<paramref name="selection"/>) has a model left, and no fallback
    /// was created yet.
    /// </summary>
    internal static async Task<bool> IsAvailableAsync(AgentRun run, AgentRunProviderSelection? selection,
        SqliteAgentRunProviderSelectionStore selections, CancellationToken ct)
    {
        if (run.State != HarnessRunState.Failed || !ModelFallbackPolicy.IsEligibleCode(run.TerminalErrorCode))
            return false;
        return ModelFallbackPolicy.ReadPinned(selection) is { Remaining.Count: > 0 }
            && await selections.GetModelFallbackRunAsync(run.RunId, ct).ConfigureAwait(false) is null;
    }

    private async Task<string> ReadPromptAsync(RunId runId, CancellationToken ct)
    {
        var ids = await payloads.ListPayloadIdsAsync(runId, HarnessPayloadKind.UserPrompt, ct).ConfigureAwait(false);
        if (ids.Count == 0) return string.Empty;
        var content = await payloads.ReadForModelAsync(runId, ids[0], ct).ConfigureAwait(false);
        return Encoding.UTF8.GetString(content.Plaintext.Span);
    }

    /// <summary>
    /// The session snapshots the failed run took (ADR 0071), in order: the fallback run reads the
    /// same background, not a newer or missing copy of a session that changed since.
    /// </summary>
    private async Task<IReadOnlyList<string>> ReadSessionReferencesAsync(RunId runId, CancellationToken ct)
    {
        var ids = await payloads.ListPayloadIdsAsync(runId, HarnessPayloadKind.SessionReference, ct).ConfigureAwait(false);
        var references = new List<string>(ids.Count);
        foreach (var id in ids)
        {
            var content = await payloads.ReadForModelAsync(runId, id, ct).ConfigureAwait(false);
            references.Add(Encoding.UTF8.GetString(content.Plaintext.Span));
        }
        return references;
    }

    /// <summary>The images the failed run's own prompt carried; a steer's images stay with its run.</summary>
    private async Task<IReadOnlyList<string>> ReadImagesAsync(RunId runId, CancellationToken ct)
    {
        var stored = await runs.ReadImagePayloadsAsync(runId, ct).ConfigureAwait(false) ?? [];
        var images = new List<string>(stored.Count);
        foreach (var image in stored.Where(image => image.SteerId is null))
        {
            var content = await payloads.ReadForModelAsync(runId, new PayloadId(image.PayloadId), ct).ConfigureAwait(false);
            images.Add(Encoding.UTF8.GetString(content.Plaintext.Span));
        }

        return images;
    }

    private static (ModelFallbackPlan?, ModelFallbackRefusal?) Refuse(int status, string code, string message) =>
        (null, new ModelFallbackRefusal(status, code, message));
}
