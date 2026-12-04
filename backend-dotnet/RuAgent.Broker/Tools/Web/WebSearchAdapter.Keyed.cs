using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RuAgent.Broker.Tools.Web;

/// <summary>
/// web_search through a search API with the user's own key (Brave, Tavily, Exa). The
/// endpoints are fixed public services and every request still passes WebPolicy. The
/// key goes only in a request header, and redirects are refused so it can never be
/// replayed to another host.
/// </summary>
public sealed partial class WebSearchAdapter
{
    internal static readonly Uri BraveEndpoint = new("https://api.search.brave.com/res/v1/web/search");
    internal static readonly Uri TavilyEndpoint = new("https://api.tavily.com/search");
    internal static readonly Uri ExaEndpoint = new("https://api.exa.ai/search");

    private async Task<IReadOnlyList<SourceCitation>> SearchWithKeyAsync(
        WebSearchKey key,
        string query,
        int maxResults,
        CancellationToken cancellationToken)
    {
        using var request = BuildKeyedRequest(key, query, maxResults);
        await _policy.ValidateAsync(request.RequestUri!, cancellationToken).ConfigureAwait(false);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        var status = (int)response.StatusCode;
        if (status is < 200 or >= 300) throw new InvalidDataException(FailureCode(key.Provider, status));
        var contentType = response.Content.Headers.ContentType?.MediaType ?? string.Empty;
        if (!contentType.Contains("json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("web_search_provider_failed");

        var body = await WebResponseReader.ReadAsync(response, _maxResponseBytes, cancellationToken).ConfigureAwait(false);
        var candidates = ParseKeyedCandidates(key.Provider, body);
        var results = await ProjectAsync(request.RequestUri!, candidates, maxResults, cancellationToken).ConfigureAwait(false);
        // A search API that found nothing is an answer, but never a silent empty one.
        if (results.Count == 0) throw new InvalidDataException("web_search_no_results");
        return results;
    }

    /// <summary>
    /// Each provider's documented statuses: Brave reports an invalid key as 422 and a key
    /// without a plan as 404; Tavily's 432/433 and Exa's 402 are plan or credit limits.
    /// </summary>
    internal static string FailureCode(WebSearchProvider provider, int status) => (provider, status) switch
    {
        (_, 401 or 403) => "web_search_key_rejected",
        (WebSearchProvider.Brave, 404 or 422) => "web_search_key_rejected",
        (_, 429) => "web_search_quota_exceeded",
        (WebSearchProvider.Tavily, 432 or 433) => "web_search_quota_exceeded",
        (WebSearchProvider.Exa, 402) => "web_search_quota_exceeded",
        _ => "web_search_provider_failed",
    };

    private static HttpRequestMessage BuildKeyedRequest(WebSearchKey key, string query, int maxResults)
    {
        HttpRequestMessage request;
        switch (key.Provider)
        {
            case WebSearchProvider.Brave:
                request = new HttpRequestMessage(HttpMethod.Get, new UriBuilder(BraveEndpoint)
                {
                    Query = "q=" + Uri.EscapeDataString(query) + "&count=" + maxResults,
                }.Uri);
                request.Headers.TryAddWithoutValidation("X-Subscription-Token", key.Secret);
                break;
            case WebSearchProvider.Tavily:
                request = new HttpRequestMessage(HttpMethod.Post, TavilyEndpoint)
                {
                    Content = Json(new JsonObject { ["query"] = query, ["max_results"] = maxResults }),
                };
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key.Secret);
                break;
            case WebSearchProvider.Exa:
                request = new HttpRequestMessage(HttpMethod.Post, ExaEndpoint)
                {
                    Content = Json(new JsonObject
                    {
                        ["query"] = query,
                        ["numResults"] = maxResults,
                        ["contents"] = new JsonObject { ["text"] = new JsonObject { ["maxCharacters"] = 512 } },
                    }),
                };
                request.Headers.TryAddWithoutValidation("x-api-key", key.Secret);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(key));
        }

        request.Headers.Accept.ParseAdd("application/json");
        return request;
    }

    private static StringContent Json(JsonObject body) =>
        new(body.ToJsonString(), Encoding.UTF8, "application/json");

    /// <summary>The provider's own result shape; anything else is a provider failure.</summary>
    internal static IReadOnlyList<SearchCandidate> ParseKeyedCandidates(WebSearchProvider provider, string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("web_search_provider_failed");
            // Brave nests web results under "web"; a query with no web results omits it.
            var container = provider == WebSearchProvider.Brave
                ? root.TryGetProperty("web", out var web) && web.ValueKind == JsonValueKind.Object ? web : default
                : root;
            if (container.ValueKind != JsonValueKind.Object) return [];
            if (!container.TryGetProperty("results", out var items) || items.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("web_search_provider_failed");

            var snippetField = provider switch
            {
                WebSearchProvider.Brave => "description",
                WebSearchProvider.Tavily => "content",
                _ => "text",
            };
            var candidates = new List<SearchCandidate>();
            foreach (var item in items.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                var url = ReadJsonString(item, "url");
                if (string.IsNullOrWhiteSpace(url) || url.Length > 2048) continue;
                candidates.Add(new SearchCandidate(
                    url,
                    ReadJsonString(item, "title") ?? string.Empty,
                    ReadJsonString(item, snippetField)));
            }

            return candidates;
        }
        catch (JsonException)
        {
            throw new InvalidDataException("web_search_provider_failed");
        }
    }
}
