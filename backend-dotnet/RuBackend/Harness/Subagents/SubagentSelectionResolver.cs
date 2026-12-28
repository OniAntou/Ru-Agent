using RuAgent.Harness.Persistence;
using RuAgent.Protocol.Subagents;
using RuBackend.Business.Settings;

namespace RuBackend.Harness.Subagents;

public sealed class SubagentConfigurationException(string code) : Exception(code)
{
    public string Code { get; } = code;
}

/// <summary>
/// Inheritance never reads settings. Overrides require authenticated user-prompt evidence,
/// unless the exact requested route matches a host-configured allowlist entry; catalog
/// validation and the exact pin check still apply and no route is ever substituted.
/// </summary>
public static class SubagentSelectionResolver
{
    public static Task<AgentRunProviderSelection> ResolveAsync(AgentRunProviderSelection parent,
        SubagentRole role, string? model, string? provider, string userPrompt,
        Func<string, string?, CancellationToken, Task<AgentRunProviderSelection>> resolve, CancellationToken ct,
        IReadOnlyList<SubagentModelRoute>? allowlist = null) =>
        ResolveAsync(parent, role, model, provider, userPrompt,
            (requested, requestedProvider, _, token) => resolve(requested, requestedProvider, token), ct, allowlist);

    public static async Task<AgentRunProviderSelection> ResolveAsync(AgentRunProviderSelection parent,
        SubagentRole role, string? model, string? provider, string userPrompt,
        Func<string, string?, IReadOnlyList<string>?, CancellationToken, Task<AgentRunProviderSelection>> resolve,
        CancellationToken ct, IReadOnlyList<SubagentModelRoute>? allowlist = null)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(resolve);
        if (!Enum.IsDefined(role)) throw new SubagentConfigurationException("subagent_role_invalid");
        if (model is null && provider is null) return parent;
        if (string.IsNullOrWhiteSpace(model) || model.Length > SubagentModelAllowlist.MaximumModelChars || model.Any(char.IsControl))
            throw new SubagentConfigurationException("subagent_model_user_request_required");
        var routes = allowlist ?? [];
        var hasPromptEvidence = MentionsModel(userPrompt, model);
        var allowlisted = IsAllowlisted(routes, model, provider);
        if (!allowlisted && !hasPromptEvidence)
            throw new SubagentConfigurationException("subagent_model_user_request_required");
        // Without user-prompt evidence the allowlist is the only authority: constrain the
        // catalog search to the allowlisted backends so parent preference and ambiguity are
        // computed among them, never resolving to some other signed-in provider.
        IReadOnlyList<string>? allowedBackends = !hasPromptEvidence && allowlisted
            ? AllowedBackends(routes, model, provider)
            : null;
        var selected = await resolve(model, provider, allowedBackends, ct).ConfigureAwait(false);
        if (!MatchesModel(selected.Model, model))
            throw new SubagentConfigurationException("subagent_model_override_mismatch");
        if (!hasPromptEvidence && !SelectedRouteIsAllowlisted(routes, selected, model, provider))
            throw new SubagentConfigurationException("subagent_model_user_request_required");
        return selected;
    }

    private static bool IsAllowlisted(IReadOnlyList<SubagentModelRoute> routes, string model, string? provider) =>
        routes.Any(route => SubagentModelAllowlist.ModelMatches(route.Model, model)
            && (provider is null || SubagentModelAllowlist.SameBackend(route.Backend, provider)));

    private static IReadOnlyList<string> AllowedBackends(IReadOnlyList<SubagentModelRoute> routes, string model, string? provider) =>
        routes.Where(route => SubagentModelAllowlist.ModelMatches(route.Model, model)
                && (provider is null || SubagentModelAllowlist.SameBackend(route.Backend, provider)))
            .Select(route => SubagentModelAllowlist.CanonicalBackend(route.Backend))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private static bool SelectedRouteIsAllowlisted(IReadOnlyList<SubagentModelRoute> routes,
        AgentRunProviderSelection selected, string model, string? provider) =>
        routes.Any(route => SubagentModelAllowlist.ModelMatches(route.Model, model)
            && SubagentModelAllowlist.ModelMatches(route.Model, selected.Model)
            && SubagentModelAllowlist.SameBackend(route.Backend, selected.Backend)
            && (provider is null || SubagentModelAllowlist.SameBackend(provider, selected.Backend)));

    public static string Normalize(string value) => SubagentModelAllowlist.NormalizeModel(value);
    public static bool MatchesModel(string catalogId, string requested) =>
        SubagentModelAllowlist.MatchesModel(catalogId, requested);

    public static bool MentionsModel(string prompt, string requested)
    {
        var words = System.Text.RegularExpressions.Regex.Matches(requested, @"[\p{L}\p{N}]+")
            .Select(m => System.Text.RegularExpressions.Regex.Escape(m.Value));
        var pattern = @"(?<![\p{L}\p{N}])" + string.Join(@"[^\p{L}\p{N}]*", words) + @"(?![\p{L}\p{N}])";
        return Normalize(requested).Length > 0 && System.Text.RegularExpressions.Regex.Matches(prompt, pattern,
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1)).Any(m => Normalize(m.Value) == Normalize(requested));
    }
}
