namespace RuApp.Models;

/// <summary>The search API web_search uses (null: the free engines) and the providers with a stored key.</summary>
public sealed record WebSearchSettings(string? Provider, IReadOnlyList<string> KeyedProviders);
