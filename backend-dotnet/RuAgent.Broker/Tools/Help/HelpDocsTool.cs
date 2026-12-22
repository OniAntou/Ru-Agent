using System.Text;
using System.Text.Json.Nodes;

namespace RuAgent.Broker.Tools.Help;

public sealed class HelpDocsTool
{
    public const int MaxOutputBytes = 64 * 1024;
    public const int MaxQueryRunes = 256;
    public const int MaxSectionSelectorLength = 160;
    private readonly HelpDocsSearch _search;

    public HelpDocsTool(BundledHelpDocsCatalog catalog)
    {
        _search = new HelpDocsSearch(catalog);
    }

    public static HelpDocsTool CreateDefault() => new(BundledHelpDocsCatalog.LoadDefault());

    public JsonObject Execute(JsonObject arguments, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        cancellationToken.ThrowIfCancellationRequested();
        // help is its own tool, so there is no op discriminator. Its strict schema rejects
        // unknown properties; this checks the cross-field rule that at least one selector
        // is present and bounds each selector the same way the schema does.
        string? query = null;
        if (arguments.TryGetPropertyValue("query", out var queryNode) && queryNode is not null)
        {
            query = queryNode.GetValue<string>().Trim();
            if (query.Length == 0 || query.EnumerateRunes().Count() > MaxQueryRunes)
            {
                throw new ArgumentException("invalid_query");
            }
        }

        string? documentId = null;
        if (arguments.TryGetPropertyValue("doc_id", out var documentNode) && documentNode is not null)
        {
            documentId = documentNode.GetValue<string>();
            if (!_search.DocumentIds.Contains(documentId, StringComparer.Ordinal))
            {
                throw new ArgumentException("invalid_doc_id");
            }
        }

        string? section = null;
        if (arguments.TryGetPropertyValue("section", out var sectionNode) && sectionNode is not null)
        {
            section = sectionNode.GetValue<string>().Trim();
            if (section.Length is < 1 or > MaxSectionSelectorLength)
            {
                throw new ArgumentException("invalid_section");
            }
        }

        if (query is null && documentId is null && section is null)
        {
            throw new ArgumentException("invalid_query");
        }

        var maxResults = arguments["max_results"]?.GetValue<int>() ?? 3;
        if (maxResults is < 1 or > 5)
        {
            throw new ArgumentException("invalid_max_results");
        }

        var results = _search.Search(query, maxResults, documentId, section, out var moreResults);
        var output = new JsonObject
        {
            ["query"] = query ?? string.Empty,
            ["results"] = new JsonArray(results.Select(result =>
            {
                var item = new JsonObject
                {
                    ["doc_id"] = result.DocumentId,
                    ["title"] = result.Title,
                    ["section"] = result.Section,
                    ["excerpt"] = result.Excerpt,
                };
                if (result.Content is not null)
                {
                    item["content"] = result.Content;
                }

                return (JsonNode)item;
            }).ToArray()),
            ["truncated"] = moreResults || results.Any(result => result.WasExcerptTruncated),
        };

        while (Encoding.UTF8.GetByteCount(output.ToJsonString()) > MaxOutputBytes && output["results"] is JsonArray resultArray && resultArray.Count > 0)
        {
            resultArray.RemoveAt(resultArray.Count - 1);
            output["truncated"] = true;
        }

        cancellationToken.ThrowIfCancellationRequested();
        return output;
    }
}
