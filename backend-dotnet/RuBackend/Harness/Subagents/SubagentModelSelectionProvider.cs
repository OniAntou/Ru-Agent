using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Harness.Persistence;
using RuAgent.Protocol.Subagents;
using RuBackend.Business.Settings;
using RuBackend.Providers;

namespace RuBackend.Harness.Subagents;

public interface ISubagentModelSelectionProvider
{
    Task<AgentRunProviderSelection> ResolveAsync(RunId rootRunId, SubagentRole role, CancellationToken ct,
        string? model = null, string? providerId = null);
}

public sealed class SubagentModelSelectionProvider(SqliteAgentRunProviderSelectionStore selections,
    ISettingsStore settings, AgentProviderSnapshotFactory snapshots, HarnessPayloadStore payloads,
    ProviderCatalogService catalog, ICredentialStore credentials) : ISubagentModelSelectionProvider
{
    public async Task<AgentRunProviderSelection> ResolveAsync(RunId rootRunId, SubagentRole role, CancellationToken ct,
        string? model = null, string? providerId = null)
    {
        var parent = (await selections.GetAsync(rootRunId, ct).ConfigureAwait(false))?.Selection
            ?? throw new SubagentConfigurationException("subagent_parent_model_missing");
        // Only the original authenticated prompt can opt in; never workspace or tool output.
        // The allowlist is host settings, read only for an explicit override, so inheritance
        // still reads neither settings nor the catalog.
        SettingsSnapshot? current = null;
        IReadOnlyList<SubagentModelRoute> allowlist = [];
        var prompt = "";
        if (model is not null || providerId is not null)
        {
            current = await settings.ReadAsync(ct).ConfigureAwait(false);
            allowlist = current.SubagentModelAllowlist;
            var ids = await payloads.ListPayloadIdsAsync(rootRunId, HarnessPayloadKind.UserPrompt, ct).ConfigureAwait(false);
            if (ids.Count > 0)
            {
                var content = await payloads.ReadForModelAsync(rootRunId, ids[0], ct).ConfigureAwait(false);
                prompt = Encoding.UTF8.GetString(content.Plaintext.Span);
            }
        }
        return await SubagentSelectionResolver.ResolveAsync(parent, role, model, providerId, prompt,
            (name, provider, allowedBackends, token) =>
                ResolveRequestedAsync(parent, name, provider, allowedBackends, current!, token), ct, allowlist)
            .ConfigureAwait(false);
    }

    private async Task<AgentRunProviderSelection> ResolveRequestedAsync(AgentRunProviderSelection parent,
        string requested, string? providerId, IReadOnlyList<string>? allowedBackends, SettingsSnapshot current,
        CancellationToken ct)
    {
        var routes = current.SubagentModelAllowlist;
        var requestedBackend = providerId is null ? null : SubagentModelAllowlist.CanonicalBackend(providerId);
        var providers = new List<string> { "openai", "anthropic", Providers.ChatGptPlan.ChatGptPlan.Alias, "custom" };
        providers.AddRange(CustomProviders.Read(current).Select(provider => provider.Backend));
        if (requestedBackend is null || ProviderSelection.NormalizeModelsDevBackend(requestedBackend) is not null)
            providers.AddRange((await catalog.GetModelsDevAsync(ct).ConfigureAwait(false))
                .Select(p => ProviderSelection.NormalizeModelsDevBackend("models.dev:" + p.Id)).OfType<string>());
        var matches = new List<SettingsSnapshot>();
        var catalogUnavailable = false;
        foreach (var provider in providers.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var backend = SubagentModelAllowlist.CanonicalBackend(provider);
            if (allowedBackends is not null
                && !allowedBackends.Any(allowed => SubagentModelAllowlist.SameBackend(allowed, backend))) continue;
            if (requestedBackend is not null && !SubagentModelAllowlist.SameBackend(requestedBackend, backend)) continue;
            var account = ProviderSelection.CredentialAccountForAlias(provider);
            // Overrides require sign-in even for custom endpoints that ordinarily support keyless use.
            if (account is null || string.IsNullOrWhiteSpace(await credentials.GetAsync("Ru", account, ct).ConfigureAwait(false))) continue;
            try
            {
                var candidate = current with { Backend = backend };
                var available = await catalog.GetAsync(candidate, false, ct).ConfigureAwait(false);
                if (available.ErrorCode is not null || available.Stale) { catalogUnavailable = true; continue; }
                foreach (var item in available.Catalog.Where(m => m.Supported && SubagentModelAllowlist.MatchesModel(m.Id, requested)))
                    matches.Add(candidate with { Model = item.Id, CustomModel = item.Id, OpenAiModel = item.Id, AnthropicModel = item.Id });
            }
            catch (Exception e) when (e is ProviderCatalogException or ArgumentException or HttpRequestException)
            { catalogUnavailable = true; }
        }
        var preferred = matches.Where(m => SubagentModelAllowlist.SameBackend(m.Backend, parent.Backend)).ToArray();
        var choices = preferred.Length == 1 ? preferred : matches.ToArray();
        if (choices.Length == 0) throw new SubagentConfigurationException(catalogUnavailable
            ? "subagent_model_catalog_unavailable" : "subagent_model_unavailable_signed_in");
        if (choices.Length != 1) throw new SubagentConfigurationException("subagent_model_provider_ambiguous");
        var route = routes.FirstOrDefault(route => SubagentModelAllowlist.ModelMatches(route.Model, requested)
            && SubagentModelAllowlist.SameBackend(route.Backend, choices[0].Backend));
        AgentRunProviderSelection described;
        try
        {
            described = await snapshots.DescribeSelectionAsync(choices[0], ct, requireCatalogModel: true,
                reasoningEffort: route?.ReasoningEffort).ConfigureAwait(false);
        }
        catch (ProviderCatalogException error)
        {
            // A route's configured effort no longer offered by the model is a named refusal,
            // never a silent downgrade to another effort or route.
            throw new SubagentConfigurationException(error.Code == "reasoning_unsupported"
                ? "subagent_model_reasoning_unsupported" : "subagent_model_catalog_unavailable");
        }
        return WithParentAdvisorMarker(described, parent);
    }

    /// <summary>
    /// A child's advisor marker comes from the parent's authenticated session, not from the
    /// child's own settings-derived pin, so an overridden child model can still consult the
    /// same pinned advisor as its parent. Runs pinned before the marker still get none.
    /// </summary>
    private static AgentRunProviderSelection WithParentAdvisorMarker(AgentRunProviderSelection described,
        AgentRunProviderSelection parent)
    {
        JsonObject? parentOptions;
        JsonObject? options;
        try
        {
            parentOptions = JsonNode.Parse(parent.RequestOptionsJson) as JsonObject;
            options = JsonNode.Parse(described.RequestOptionsJson) as JsonObject;
        }
        catch (JsonException) { return described; }
        if (parentOptions is null || options is null
            || !parentOptions.TryGetPropertyValue(AdvisorPolicy.PinField, out var marker) || marker is null)
            return described;
        options[AdvisorPolicy.PinField] = marker.DeepClone();
        return described with { RequestOptionsJson = options.ToJsonString() };
    }
}