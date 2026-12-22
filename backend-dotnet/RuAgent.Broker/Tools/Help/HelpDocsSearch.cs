using System.Text.RegularExpressions;
using System.Text;

namespace RuAgent.Broker.Tools.Help;

public sealed record HelpDocsSearchResult(
    string DocumentId,
    string Title,
    string Section,
    string Excerpt,
    bool WasExcerptTruncated,
    string? Content = null);

public sealed class HelpDocsSearch
{
    private const int MaxExcerptChars = 2_000;
    private static readonly Regex TokenPattern = new("[\\p{L}\\p{N}]+", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private readonly IReadOnlyList<BundledHelpSection> _sections;

    public HelpDocsSearch(BundledHelpDocsCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        _sections = catalog.Sections;
        DocumentIds = _sections.Select(section => section.DocumentId).Distinct(StringComparer.Ordinal).ToArray();
    }

    /// <summary>Bundled document ids in catalog order, for selector validation and guidance.</summary>
    public IReadOnlyList<string> DocumentIds { get; }

    public IReadOnlyList<HelpDocsSearchResult> Search(string query, int maxResults, out bool moreResults) =>
        Search(query, maxResults, documentId: null, section: null, out moreResults);

    /// <summary>
    /// Ranks matching sections, optionally narrowed to one document or heading. A call
    /// without query text returns the selected sections in document order with their full
    /// text; a section selector or an exact heading query also includes full content so
    /// the caller does not have to recover the rest of a 2,000-character excerpt.
    /// </summary>
    public IReadOnlyList<HelpDocsSearchResult> Search(
        string? query,
        int maxResults,
        string? documentId,
        string? section,
        out bool moreResults)
    {
        if (maxResults < 1)
        {
            moreResults = false;
            return [];
        }

        var normalizedQuery = Normalize(query ?? string.Empty);
        var queryTokens = Tokens(normalizedQuery).Distinct(StringComparer.Ordinal).ToArray();
        IEnumerable<BundledHelpSection> scoped = _sections;
        if (!string.IsNullOrWhiteSpace(documentId))
        {
            scoped = scoped.Where(item => string.Equals(item.DocumentId, documentId, StringComparison.Ordinal));
        }

        if (!string.IsNullOrWhiteSpace(section))
        {
            scoped = SelectSectionMatches(scoped, NormalizeHeading(section));
        }

        var candidates = scoped.ToArray();
        if (queryTokens.Length == 0)
        {
            moreResults = candidates.Length > maxResults;
            return candidates
                .OrderBy(item => item.DocumentOrdinal)
                .ThenBy(item => item.SectionOrdinal)
                .Take(maxResults)
                .Select(item => ToResult(item, normalizedQuery, queryTokens, headingPhrase: false, includeContent: true))
                .ToArray();
        }

        var ranked = candidates
            .Select(item => Rank(item, normalizedQuery, queryTokens))
            .Where(item => item is not null)
            .Select(item => item!)
            .OrderByDescending(item => item.HeadingPhrase)
            .ThenByDescending(item => item.HeadingTokenCount)
            .ThenByDescending(item => item.BodyPhrase)
            .ThenByDescending(item => item.BodyTokenCount)
            .ThenBy(item => item.Section.DocumentOrdinal)
            .ThenBy(item => item.Section.SectionOrdinal)
            .ToArray();

        moreResults = ranked.Length > maxResults;
        var normalizedSelector = NormalizeHeading(query ?? string.Empty);
        return ranked
            .Take(maxResults)
            .Select(item =>
            {
                var includeContent = !string.IsNullOrWhiteSpace(section)
                    || HeadingExact(item.Section, normalizedSelector);
                return ToResult(item.Section, normalizedQuery, queryTokens, item.HeadingPhrase, includeContent);
            })
            .ToArray();
    }

    private static HelpDocsSearchResult ToResult(
        BundledHelpSection section,
        string normalizedQuery,
        IReadOnlyList<string> queryTokens,
        bool headingPhrase,
        bool includeContent)
    {
        var excerpt = Excerpt(section.Text, normalizedQuery, queryTokens, headingPhrase, out var truncated);
        return new(
            section.DocumentId,
            section.Title,
            section.Section,
            excerpt,
            truncated,
            includeContent ? section.Text : null);
    }

    private static IReadOnlyList<BundledHelpSection> SelectSectionMatches(
        IEnumerable<BundledHelpSection> sections,
        string normalizedSelector)
    {
        var all = sections.ToArray();
        var exact = all.Where(item => HeadingExact(item, normalizedSelector)).ToArray();
        if (exact.Length > 0)
        {
            return exact;
        }

        var tokens = Tokens(normalizedSelector).Distinct(StringComparer.Ordinal).ToArray();
        return all.Where(item =>
        {
            var heading = NormalizeHeading(item.Section);
            return heading.Contains(normalizedSelector, StringComparison.Ordinal)
                || (tokens.Length > 0 && tokens.All(token => heading.Contains(token, StringComparison.Ordinal)));
        }).ToArray();
    }

    private static bool HeadingExact(BundledHelpSection section, string normalizedSelector)
    {
        var full = NormalizeHeading(section.Section);
        if (full.Length == 0 || normalizedSelector.Length == 0)
        {
            return false;
        }

        if (string.Equals(full, normalizedSelector, StringComparison.Ordinal))
        {
            return true;
        }

        var separator = full.LastIndexOf('>');
        return separator >= 0
            && string.Equals(full[(separator + 1)..].Trim(), normalizedSelector, StringComparison.Ordinal);
    }

    private static Ranked? Rank(BundledHelpSection section, string query, IReadOnlyList<string> tokens)
    {
        var heading = Normalize(section.Section);
        var body = Normalize(section.Text);
        var headingPhrase = heading.Contains(query, StringComparison.Ordinal);
        var bodyPhrase = body.Contains(query, StringComparison.Ordinal);
        var headingTokenCount = tokens.Count(token => heading.Contains(token, StringComparison.Ordinal));
        var bodyTokenCount = tokens.Count(token => body.Contains(token, StringComparison.Ordinal));
        return !headingPhrase && !bodyPhrase && headingTokenCount == 0 && bodyTokenCount == 0
            ? null
            : new Ranked(section, headingPhrase, headingTokenCount, bodyPhrase, bodyTokenCount);
    }

    private static string Excerpt(
        string text,
        string query,
        IReadOnlyList<string> tokens,
        bool headingPhrase,
        out bool truncated)
    {
        const int maxChars = MaxExcerptChars;
        truncated = false;
        if (text.Length <= maxChars)
        {
            return text;
        }

        var index = 0;
        if (!headingPhrase && query.Length > 0)
        {
            var normalized = Normalize(text);
            index = normalized.IndexOf(query, StringComparison.Ordinal);
            if (index < 0)
            {
                index = tokens.Select(token => normalized.IndexOf(token, StringComparison.Ordinal)).Where(value => value >= 0).DefaultIfEmpty(0).Min();
            }
        }

        var start = Math.Clamp(index - maxChars / 3, 0, text.Length);
        if (start > 0)
        {
            var line = text.LastIndexOf('\n', start - 1);
            if (line >= 0) start = line + 1;
        }
        if (start > 0 && start < text.Length && char.IsLowSurrogate(text[start])) start--;

        const int ellipsisLength = 1;
        var prefixLength = start > 0 ? ellipsisLength : 0;
        var suffixLength = text.Length > maxChars ? ellipsisLength : 0;
        var end = Math.Min(text.Length, start + maxChars - prefixLength - suffixLength);
        if (end > 0 && end < text.Length
            && char.IsHighSurrogate(text[end - 1])
            && char.IsLowSurrogate(text[end]))
        {
            end--;
        }

        if (end < text.Length)
        {
            var line = text.LastIndexOf('\n', end - 1);
            if (line >= start) end = line;
        }

        var excerpt = text[start..end].Trim();
        if (start > 0) excerpt = "…" + excerpt;
        if (end < text.Length) excerpt += "…";
        truncated = true;
        return excerpt;
    }

    private static string Normalize(string value) => value.Normalize(NormalizationForm.FormKC).ToUpperInvariant();

    private static string NormalizeHeading(string value) =>
        string.Join(' ', Normalize(value).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static IEnumerable<string> Tokens(string value) => TokenPattern.Matches(value).Select(match => match.Value);

    private sealed record Ranked(BundledHelpSection Section, bool HeadingPhrase, int HeadingTokenCount, bool BodyPhrase, int BodyTokenCount);
}
