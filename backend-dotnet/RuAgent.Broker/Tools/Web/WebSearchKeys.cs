namespace RuAgent.Broker.Tools.Web;

/// <summary>A search API that answers web_search with the user's own key.</summary>
public enum WebSearchProvider { Brave, Tavily, Exa }

/// <summary>
/// The key for the provider the user chose. The secret travels only in a request
/// header; it never reaches a URL, a result, a failure code or a log, so this type
/// does not print it.
/// </summary>
public sealed class WebSearchKey
{
    public WebSearchKey(WebSearchProvider provider, string secret)
    {
        if (!Enum.IsDefined(provider)) throw new ArgumentOutOfRangeException(nameof(provider));
        ArgumentException.ThrowIfNullOrWhiteSpace(secret);
        Provider = provider;
        Secret = secret;
    }

    public WebSearchProvider Provider { get; }
    public string Secret { get; }

    public override string ToString() => $"WebSearchKey({Provider})";
}

/// <summary>A chosen provider whose key could not be read; the code names why.</summary>
public sealed class WebSearchKeyException(WebSearchProvider provider, string code) : Exception(code)
{
    public WebSearchProvider Provider { get; } = provider;
}

/// <summary>Results and, when the chosen provider could not answer, why the free engines did.</summary>
public sealed record WebSearchOutcome(IReadOnlyList<SourceCitation> Results, WebSearchFallback? Fallback);

/// <summary>The chosen provider's failure that sent this search to the free engines.</summary>
public sealed record WebSearchFallback(WebSearchProvider Provider, string Code)
{
    /// <summary>A wrong or unreadable key and a spent quota fall back; other failures do not.</summary>
    public static bool Covers(string code) => code is "web_search_key_rejected" or "web_search_quota_exceeded"
        or "web_search_key_missing" or "web_search_key_unavailable";

    public string ProviderId => Provider.ToString().ToLowerInvariant();

    public string ProviderName => Provider switch
    {
        WebSearchProvider.Brave => "Brave Search",
        _ => Provider.ToString(),
    };

    /// <summary>One sentence for the user, also shown on the activity row.</summary>
    public string Notice => Code switch
    {
        "web_search_key_rejected" => $"{ProviderName} rejected the saved API key, so the free engines searched instead.",
        "web_search_quota_exceeded" => $"{ProviderName}'s rate limit or quota is used up, so the free engines searched instead.",
        _ => $"The {ProviderName} API key could not be read, so the free engines searched instead.",
    };
}

/// <summary>
/// Reads the configured search provider and its key at call time, so a key saved or
/// removed in Settings applies to the next search without a restart.
/// </summary>
public interface IWebSearchKeySource
{
    /// <summary>
    /// Null when no provider is configured. A configured provider whose key cannot be read
    /// throws <see cref="WebSearchKeyException"/> (<c>web_search_key_missing</c> or
    /// <c>web_search_key_unavailable</c>); web_search then uses the free engines and says why.
    /// </summary>
    Task<WebSearchKey?> GetAsync(CancellationToken cancellationToken);
}
