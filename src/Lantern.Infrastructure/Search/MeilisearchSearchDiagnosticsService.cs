using System.Diagnostics;
using Lantern.Core.Search;
using Meilisearch;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Lantern.Infrastructure.Search;

/// <summary>
/// Developer-facing search diagnostics service. Uses the same Meilisearch client and
/// configuration as the production search service, but returns raw per-chunk results
/// including ranking scores and app-side inclusion decisions.
/// </summary>
public sealed class MeilisearchSearchDiagnosticsService : ISearchDiagnosticsService
{
    private readonly IMeilisearchClientFactory _clientFactory;
    private readonly HybridSearchOptions _hybridOptions;
    private readonly ILogger<MeilisearchSearchDiagnosticsService> _logger;

    public MeilisearchSearchDiagnosticsService(
        IMeilisearchClientFactory clientFactory,
        IOptions<HybridSearchOptions> hybridOptions,
        ILogger<MeilisearchSearchDiagnosticsService> logger)
    {
        _clientFactory = clientFactory;
        _hybridOptions = hybridOptions.Value;
        _logger = logger;
    }

    public async Task<SearchDiagnosticsResult> DiagnoseAsync(
        string query,
        SearchMode mode,
        double? semanticRatioOverride,
        double? rankingScoreThresholdOverride,
        int limit,
        CancellationToken cancellationToken = default)
    {
        if (limit is < 1 or > 100) limit = 20;
        bool hybrid = mode == SearchMode.Hybrid;

        double semanticRatio = semanticRatioOverride ?? _hybridOptions.SemanticRatio;
        double threshold = rankingScoreThresholdOverride ?? _hybridOptions.RankingScoreThreshold;

        string indexName = _hybridOptions.ChunkIndexName;
        string embedderName = _hybridOptions.EmbedderName;

        MeilisearchClient client = _clientFactory.GetSearchClient();
        Meilisearch.Index index = client.Index(indexName);

        SearchQuery searchQuery = new()
        {
            Limit = limit + 1,
            Distinct = "documentId",
            Filter = "documentId EXISTS AND documentId IS NOT NULL AND documentId IS NOT EMPTY",
            AttributesToRetrieve = MeilisearchSearchService.ChunkResultAttributes,
            AttributesToCrop = ["content"],
            CropLength = 80,
            CropMarker = "\u2026",
            ShowRankingScore = true,
            ShowRankingScoreDetails = true,
        };

        if (hybrid)
        {
            searchQuery.Hybrid = new HybridSearch
            {
                Embedder = embedderName,
                SemanticRatio = semanticRatio,
            };
            if (threshold > 0.0)
                searchQuery.RankingScoreThreshold = (decimal)threshold;
        }

        long started = Stopwatch.GetTimestamp();
        ISearchable<MeiliChunkDocument> searchable;
        try
        {
            searchable = await index.SearchAsync<MeiliChunkDocument>(query, searchQuery, cancellationToken);
        }
        catch (MeilisearchApiError ex) when (ex.Code is "missing_authorization_header" or "invalid_api_key")
        {
            throw new SearchException("Meilisearch authentication error during diagnostics.", ex);
        }
        catch (MeilisearchApiError ex)
        {
            _logger.LogWarning(ex, "Meilisearch API error during diagnostic search for query '{Query}'", query);
            throw new SearchException($"Meilisearch returned an error: {ex.Message}", ex);
        }
        long elapsedMs = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;

        List<MeiliChunkDocument> allHits = searchable.Hits?.ToList() ?? [];
        bool hasMore = allHits.Count > limit;
        List<MeiliChunkDocument> pageHits = allHits.Take(limit).ToList();

        List<SearchDiagnosticsHit> hits = [];
        int rank = 0;
        foreach (MeiliChunkDocument h in pageHits)
        {
            rank++;
            bool included = true;
            string? exclusionReason = null;

            if (hybrid && threshold > 0.0 && h.RankingScore.HasValue && h.RankingScore.Value < threshold)
            {
                included = false;
                exclusionReason = $"RankingScore {h.RankingScore.Value:F4} < threshold {threshold:F4} (app-side filter)";
            }

            string? snippet = h.Formatted?.Content;
            if (!string.IsNullOrEmpty(snippet))
                snippet = snippet.Replace("\u0001", "").Replace("\u0002", "");

            string? path = h.SourceType == "file" ? DecodeFileUri(h.Uri) : null;

            hits.Add(new SearchDiagnosticsHit
            {
                Rank = rank,
                ChunkId = h.Id,
                DocumentId = h.DocumentId ?? "",
                DocumentTitle = string.IsNullOrEmpty(h.Title) ? "(Untitled)" : h.Title,
                SourcePath = path ?? h.Uri,
                ChunkContent = h.Content,
                DisplayedSnippet = snippet,
                RankingScore = h.RankingScore,
                SectionTitle = h.SectionTitle,
                PageNumber = h.PageNumber,
                SlideNumber = h.SlideNumber,
                SheetName = h.SheetName,
                StartLine = h.StartLine,
                EndLine = h.EndLine,
                Included = included,
                ExclusionReason = exclusionReason,
            });
        }

        return new SearchDiagnosticsResult
        {
            Query = query,
            Mode = mode.ToString(),
            SemanticRatio = semanticRatio,
            RankingScoreThreshold = threshold,
            IndexName = indexName,
            EmbedderName = embedderName,
            RequestedLimit = limit,
            ProcessingTimeMs = elapsedMs,
            Hits = hits,
        };
    }

    private static string? DecodeFileUri(string? uri)
    {
        if (string.IsNullOrEmpty(uri)) return null;
        if (uri.StartsWith("file:///", StringComparison.OrdinalIgnoreCase))
        {
            string decoded = Uri.UnescapeDataString(uri["file:///".Length..]);
            if (decoded.Length >= 2 && char.IsAsciiLetter(decoded[0]) && decoded[1] == ':')
                return decoded.Replace('/', '\\');
            return "/" + decoded.TrimStart('/');
        }
        if (uri.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            string decoded = Uri.UnescapeDataString(uri["file://".Length..]);
            return "\\\\" + decoded.Replace('/', '\\').TrimEnd('\\');
        }
        return null;
    }
}
