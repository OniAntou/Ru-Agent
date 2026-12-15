using RuAgent.Harness.Core;
using RuAgent.Harness.Persistence;

namespace RuBackend.Providers;

public sealed record AgentRunModelMetadata(
    string ModelLabel,
    string Protocol,
    long? ContextWindowTokens,
    string ContextWindowSource,
    string ContextWindowVersion,
    int OutputTokenReserve,
    string ToolProfile = RuAgent.Protocol.AgentToolProfiles.Current,
    bool ComputerUse = false,
    bool ProviderWebSearch = false,
    bool ImageInputAccepted = false,
    bool Advisor = false,
    bool AdvisorSelected = false,
    bool Browser = false,
    bool Goal = false,
    bool Present = false);

public interface IAgentRunModelMetadataResolver
{
    Task<AgentRunModelMetadata> ResolveAsync(RunId runId, CancellationToken cancellationToken);
}

public sealed class AgentRunModelMetadataResolver(
    AgentProviderSnapshotFactory snapshots,
    SqliteAgentRunProviderSelectionStore selections) : IAgentRunModelMetadataResolver
{
    public async Task<AgentRunModelMetadata> ResolveAsync(RunId runId, CancellationToken cancellationToken)
    {
        try
        {
            var bootstrap = await snapshots.GetAsync(runId, cancellationToken).ConfigureAwait(false);
            var state = await selections.GetAsync(runId, cancellationToken).ConfigureAwait(false);
            var selection = state?.Selection
                ?? throw new ProviderCatalogException("provider_selection_missing");
            var modelLabel = selection.ModelLabel
                ?? throw new ProviderCatalogException("provider_selection_invalid");
            AgentRunCallingModeCodec.RequireNative(selection.CallingMode);
            var advisor = AdvisorPolicy.ReadPinned(selection);
            return new AgentRunModelMetadata(
                modelLabel,
                selection.Protocol,
                selection.ContextWindowTokens,
                selection.ContextWindowSource,
                selection.ContextWindowVersion,
                selection.OutputTokenReserve,
                RuAgent.Protocol.AgentToolProfiles.ReadPin(System.Text.Json.Nodes.JsonNode.Parse(selection.RequestOptionsJson)!.AsObject()),
                ComputerUsePolicy.IsPinned(selection),
                ProviderWebSearchPolicy.IsPinned(selection),
                bootstrap.AcceptsImageInput,
                // Any marker, even "none selected": the user may still name a model (ADR 0047).
                advisor is not null,
                // Only a resolved selection is recommended; an unavailable one would just fail.
                advisor?.Selection is not null,
                BrowserPolicy.IsPinned(selection),
                GoalPolicy.IsPinned(selection),
                PresentPolicy.IsPinned(selection));
        }
        catch (HarnessStoreException error)
        {
            throw new ProviderCatalogException(error.Code);
        }
    }
}
