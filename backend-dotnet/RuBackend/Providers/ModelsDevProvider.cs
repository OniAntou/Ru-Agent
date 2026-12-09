namespace RuBackend.Providers;

/// <summary>
/// One Models.dev provider entry: its endpoint root and the wire protocol Ru reaches it
/// with (<see cref="ProviderRoutes"/>, ADR 0052).
/// </summary>
public sealed record ModelsDevProvider(
    string Id,
    string Name,
    string BaseUrl,
    IReadOnlyList<string> Models,
    IReadOnlyDictionary<string, CatalogReasoning>? Reasoning = null,
    IReadOnlyDictionary<string, CatalogCost>? Costs = null,
    IReadOnlyDictionary<string, bool>? Vision = null,
    IReadOnlyDictionary<string, int>? Contexts = null,
    IReadOnlyDictionary<string, int>? OutputLimits = null,
    IReadOnlyCollection<string>? ReasoningContentReplay = null,
    string Protocol = RuAgent.Runtime.Adapters.Bootstrap.ProviderProtocols.ChatCompletions,
    IReadOnlyDictionary<string, ModelsDevModelRoute>? ModelRoutes = null);

/// <summary>
/// A model that one Models.dev entry serves over a protocol or root other than the
/// entry's own, as its own <c>provider</c> declaration says (ADR 0052). The root is
/// always on the entry's own host.
/// </summary>
public sealed record ModelsDevModelRoute(string Protocol, string BaseUrl);
