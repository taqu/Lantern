using Lantern.Core.Search;
using Meilisearch;
using Microsoft.Extensions.Logging;

namespace Lantern.Infrastructure.Search;

/// <summary>
/// Retrieves search autocomplete suggestions from the Meilisearch chunk index using
/// lightweight keyword prefix matching. Never uses semantic/hybrid search or embeddings.
/// </summary>
public sealed class SearchSuggestionService : ISearchSuggestionService
{
    // Only the fields needed to generate suggestions — no document body content.
    private static readonly string[] RetrieveAttributes = ["documentId", "title", "fileName", "sectionTitle"];

    // Restrict matching to these fields; content is intentionally excluded.
    private static readonly string[] SearchOnAttributes = ["title", "fileName", "sectionTitle"];

    private readonly IMeilisearchClientFactory _clientFactory;
    private readonly string _chunkIndexName;
    private readonly ILogger<SearchSuggestionService> _logger;
    private MeilisearchClient? _client;

    public SearchSuggestionService(
        IMeilisearchClientFactory clientFactory,
        HybridSearchOptions hybridOptions,
        ILogger<SearchSuggestionService> logger)
    {
        _clientFactory = clientFactory;
        _chunkIndexName = hybridOptions.ChunkIndexName;
        _logger = logger;
    }

    private MeilisearchClient GetClient() =>
        _client ??= _clientFactory.GetSearchClient();

    public async Task<IReadOnlyList<SearchSuggestion>> GetSuggestionsAsync(
        string prefix,
        string? categoryKey,
        int limit,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        if (limit < 1) throw new ArgumentOutOfRangeException(nameof(limit));

        prefix = prefix.Trim();
        if (prefix.Length == 0) return [];

        try
        {
            Meilisearch.Index index = GetClient().Index(_chunkIndexName);

            string? filter = BuildFilter(categoryKey);
            SearchQuery searchQuery = new SearchQuery
            {
                // Retrieve more candidates than the caller needs so deduplication
                // has enough material to fill the final suggestion list.
                Limit = Math.Min(limit * 3, 50),
                // One representative chunk per document avoids title inflation from
                // large documents with hundreds of chunks.
                Distinct = "documentId",
                AttributesToSearchOn = SearchOnAttributes,
                AttributesToRetrieve = RetrieveAttributes,
                Filter = filter,
            };

            ISearchable<MeiliSuggestionDocument> searchable = await index
                .SearchAsync<MeiliSuggestionDocument>(prefix, searchQuery, cancellationToken);
            SearchResult<MeiliSuggestionDocument> results = (SearchResult<MeiliSuggestionDocument>)searchable;

            return BuildSuggestions(prefix, results.Hits, limit);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            string safePrefix = prefix.Length <= 20 ? prefix : prefix[..20];
            _logger.LogWarning(ex, "Suggestion retrieval failed for prefix '{Prefix}'", safePrefix);
            return [];
        }
    }

    private static IReadOnlyList<SearchSuggestion> BuildSuggestions(
        string prefix,
        IEnumerable<MeiliSuggestionDocument> hits,
        int limit)
    {
        // Deduplication key: lowercase, collapsed whitespace.
        // Intentionally does NOT strip punctuation — preserves SV_Position, std::vector, etc.
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var suggestions = new List<SearchSuggestion>(limit);

        foreach (MeiliSuggestionDocument hit in hits)
        {
            if (suggestions.Count >= limit) break;
            AddIfNew(hit.Title, SearchSuggestionKind.DocumentTitle, seen, suggestions, limit);
            AddIfNew(hit.FileName, SearchSuggestionKind.FileName, seen, suggestions, limit);
            AddIfNew(hit.SectionTitle, SearchSuggestionKind.SectionHeading, seen, suggestions, limit);
        }

        // Sort: exact case-insensitive prefix matches first, then everything else.
        string prefixLower = prefix.ToLowerInvariant();
        suggestions.Sort((a, b) =>
        {
            bool aPrefix = a.Text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                        || a.Text.ToLowerInvariant().StartsWith(prefixLower, StringComparison.Ordinal);
            bool bPrefix = b.Text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                        || b.Text.ToLowerInvariant().StartsWith(prefixLower, StringComparison.Ordinal);
            if (aPrefix != bPrefix) return aPrefix ? -1 : 1;
            // Titles before headings before filenames for equally ranked candidates.
            return (int)a.Kind - (int)b.Kind;
        });

        return suggestions;
    }

    private static void AddIfNew(
        string? text,
        SearchSuggestionKind kind,
        HashSet<string> seen,
        List<SearchSuggestion> suggestions,
        int limit)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        string trimmed = text.Trim();
        if (trimmed.Length == 0 || trimmed.Length > 300) return;

        string key = NormalizeDedupKey(trimmed);
        if (!seen.Add(key)) return;

        suggestions.Add(new SearchSuggestion(trimmed, kind));
        if (suggestions.Count >= limit) return;
    }

    private static string NormalizeDedupKey(string text)
    {
        // Collapse whitespace, lowercase — do NOT remove punctuation.
        ReadOnlySpan<char> span = text.AsSpan();
        int len = text.Length;
        char[] buf = new char[len];
        int pos = 0;
        bool lastWasSpace = true;

        for (int i = 0; i < span.Length; i++)
        {
            char c = span[i];
            if (c is ' ' or '\t' or '\r' or '\n')
            {
                if (!lastWasSpace && pos > 0)
                {
                    buf[pos++] = ' ';
                    lastWasSpace = true;
                }
            }
            else
            {
                buf[pos++] = char.ToLowerInvariant(c);
                lastWasSpace = false;
            }
        }

        // Trim trailing space
        if (pos > 0 && buf[pos - 1] == ' ') pos--;

        return new string(buf, 0, pos);
    }

    private static string? BuildFilter(string? categoryKey)
    {
        if (string.IsNullOrEmpty(categoryKey)) return null;
        return $"categoryIds = '{categoryKey.Replace("'", "\\'")}'";
    }
}

/// <summary>
/// Minimal document projection for suggestion retrieval — no content body included.
/// </summary>
internal sealed class MeiliSuggestionDocument
{
    public string? DocumentId { get; set; }
    public string? Title { get; set; }
    public string? FileName { get; set; }
    public string? SectionTitle { get; set; }
}
