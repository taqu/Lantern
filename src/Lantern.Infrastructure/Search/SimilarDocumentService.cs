using System.Text.Json.Serialization;
using Lantern.Core.DocumentAccess;
using Lantern.Core.Search;
using Meilisearch;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Lantern.Infrastructure.Search;

/// <summary>
/// Retrieves semantically similar documents from the chunk index using Meilisearch native
/// similar-document search (UX-10). Supports passage-level and document-level similarity.
/// </summary>
public sealed class SimilarDocumentService : ISimilarDocumentService
{
    private readonly IMeilisearchClientFactory _clientFactory;
    private readonly IDocumentAccessService _access;
    private readonly DocumentAccessOptions _documentAccess;
    private readonly HybridSearchOptions _hybrid;
    private readonly SimilarDocumentOptions _options;
    private readonly ILogger<SimilarDocumentService> _logger;

    public SimilarDocumentService(
        IMeilisearchClientFactory clientFactory,
        IDocumentAccessService access,
        IOptions<DocumentAccessOptions> documentAccess,
        IOptions<HybridSearchOptions> hybrid,
        IOptions<SimilarDocumentOptions> options,
        ILogger<SimilarDocumentService> logger)
    {
        _clientFactory = clientFactory;
        _access = access;
        _documentAccess = documentAccess.Value;
        _hybrid = hybrid.Value;
        _options = options.Value;
        _logger = logger;
    }

    public bool IsEnabled => _options.Enabled && _hybrid.Enabled;

    public bool IsAvailable(SearchPageItem item, SearchContext? context) =>
        IsEnabled
        && context?.Mode == SearchMode.Hybrid
        && !string.IsNullOrEmpty(item.RepresentativeChunkId)
        && item.DocumentAccess != null;

    public async Task<SimilarDocumentResponse> GetSimilarAsync(
        string documentId,
        string chunkId,
        SimilarityScope scope,
        string? categoryId,
        CancellationToken cancellationToken = default)
    {
        if (!IsEnabled)
            return SimilarDocumentResponse.Fail(SimilarDocumentStatus.Disabled, documentId, chunkId);
        if (string.IsNullOrEmpty(documentId) || string.IsNullOrEmpty(chunkId))
            return SimilarDocumentResponse.Fail(SimilarDocumentStatus.InvalidRequest, documentId, chunkId);

        // Authorize source document
        DocumentSourceAccess source;
        try
        {
            source = await _access.AuthorizeSourceAsync(documentId, cancellationToken);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Authorization failed for source document {DocumentId}", documentId);
            return SimilarDocumentResponse.Fail(SimilarDocumentStatus.Unavailable, documentId, chunkId);
        }
        if (!source.IsAuthorized)
            return SimilarDocumentResponse.Fail(SimilarDocumentStatus.Forbidden, documentId, chunkId);

        // Determine source chunk IDs to query
        List<string> sourceChunkIds;
        SimilarityScope effectiveScope;

        if (scope == SimilarityScope.Document && _options.DocumentSimilarityEnabled)
        {
            sourceChunkIds = await SelectRepresentativeChunksAsync(documentId, chunkId, cancellationToken);
            effectiveScope = sourceChunkIds.Count > 1 ? SimilarityScope.Document : SimilarityScope.Passage;
        }
        else
        {
            sourceChunkIds = [chunkId];
            effectiveScope = SimilarityScope.Passage;
        }

        if (!_options.PassageSimilarityEnabled && effectiveScope == SimilarityScope.Passage)
            return SimilarDocumentResponse.Fail(SimilarDocumentStatus.Disabled, documentId, chunkId);

        // Build category filter
        string? categoryFilter = string.IsNullOrEmpty(categoryId)
            ? null
            : $"categoryIds = \"{EscapeFilter(categoryId)}\"";

        // Issue similarity queries with bounded concurrency
        List<List<SimilarCandidate>> allResults = [];
        using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(_options.RequestTimeoutMilliseconds);

        try
        {
            using SemaphoreSlim semaphore = new(_options.MaxConcurrentSourceQueries, _options.MaxConcurrentSourceQueries);
            Task<List<SimilarCandidate>>[] tasks = sourceChunkIds
                .Take(_options.MaxSourceChunks)
                .Select(chId => QuerySimilarAsync(chId, documentId, categoryFilter, semaphore, timeoutCts.Token))
                .ToArray();
            List<SimilarCandidate>[] results = await Task.WhenAll(tasks);
            allResults.AddRange(results);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("Similar documents request timed out for document {DocumentId}", documentId);
            return SimilarDocumentResponse.Fail(SimilarDocumentStatus.Unavailable, documentId, chunkId);
        }

        // Aggregate candidates
        List<SimilarCandidate> aggregated = effectiveScope == SimilarityScope.Document && allResults.Count > 1
            ? AggregateWithRrf(allResults)
            : allResults.SelectMany(x => x).OrderByDescending(x => x.Score ?? 0).ToList();

        // Deduplicate by documentId, keep best-ranked per document
        Dictionary<string, SimilarCandidate> deduped = new(StringComparer.Ordinal);
        foreach (SimilarCandidate candidate in aggregated)
        {
            if (!deduped.ContainsKey(candidate.DocumentId))
                deduped[candidate.DocumentId] = candidate;
        }

        // Authorize target documents and build results
        List<SimilarDocumentResult> results2 = [];
        int rank = 1;
        foreach (SimilarCandidate candidate in deduped.Values)
        {
            if (results2.Count >= _options.MaxResults) break;

            DocumentSourceAccess targetAccess;
            try
            {
                targetAccess = await _access.AuthorizeSourceAsync(candidate.DocumentId, cancellationToken);
            }
            catch (OperationCanceledException) { throw; }
            catch { continue; }
            if (!targetAccess.IsAuthorized) continue;

            IReadOnlyList<SnippetSegment> snippet = BuildSnippet(candidate.Content);
            DocumentAccessInfo? docAccess = BuildDocumentAccessInfo(candidate.DocumentId, candidate.Uri, targetAccess);

            results2.Add(new SimilarDocumentResult(
                DocumentId: candidate.DocumentId,
                RepresentativeChunkId: candidate.ChunkId,
                Title: candidate.Title,
                Category: candidate.CategoryIds?.FirstOrDefault(),
                Snippet: snippet,
                SourceLocation: candidate.SourceLocation,
                Rank: rank++,
                NativeSimilarityScore: candidate.Score,
                MatchedSourceCount: candidate.MatchedSourceCount,
                DocumentAccess: docAccess
            ));
        }

        bool isTruncated = deduped.Count > _options.MaxResults;
        return new SimilarDocumentResponse(
            SimilarDocumentStatus.Success,
            documentId,
            chunkId,
            effectiveScope,
            results2,
            isTruncated);
    }

    private async Task<List<SimilarCandidate>> QuerySimilarAsync(
        string sourceChunkId,
        string sourceDocumentId,
        string? categoryFilter,
        SemaphoreSlim semaphore,
        CancellationToken cancellationToken)
    {
        await semaphore.WaitAsync(cancellationToken);
        try
        {
            MeilisearchClient client = _clientFactory.GetSearchClient();
            Meilisearch.Index index = client.Index(_hybrid.ChunkIndexName);

            string docExclude = $"documentId != \"{EscapeFilter(sourceDocumentId)}\"";
            string filter = categoryFilter != null
                ? $"({docExclude}) AND ({categoryFilter})"
                : docExclude;

            SimilarDocumentsQuery query = new(sourceChunkId)
            {
                Embedder = _hybrid.EmbedderName,
                Limit = _options.CandidateLimitPerSource,
                Filter = filter,
                RankingScoreThreshold = (decimal)_options.RankingScoreThreshold,
                ShowRankingScore = true,
                RetrieveVectors = false,
                AttributesToRetrieve = ["id", "documentId", "title", "content", "uri", "categoryIds", "sourceLocation"],
            };

            SimilarDocumentsResult<SimilarChunkDoc> result =
                await index.SearchSimilarDocumentsAsync<SimilarChunkDoc>(query, cancellationToken);

            return result.Hits?.Select(hit => new SimilarCandidate(
                ChunkId: hit.Id ?? "",
                DocumentId: hit.DocumentId ?? "",
                Title: hit.Title ?? "",
                Content: hit.Content ?? "",
                Uri: hit.Uri,
                CategoryIds: hit.CategoryIds,
                SourceLocation: hit.SourceLocation,
                Score: hit.RankingScore,
                MatchedSourceCount: 1
            )).Where(c => !string.IsNullOrEmpty(c.DocumentId)).ToList() ?? [];
        }
        catch (MeilisearchApiError ex) when (ex.Code == "invalid_similar_id")
        {
            _logger.LogDebug("Chunk {ChunkId} not found in index for similar documents", sourceChunkId);
            return [];
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Similar documents query failed for chunk {ChunkId}", sourceChunkId);
            return [];
        }
        finally
        {
            semaphore.Release();
        }
    }

    private async Task<List<string>> SelectRepresentativeChunksAsync(
        string documentId,
        string initialChunkId,
        CancellationToken cancellationToken)
    {
        try
        {
            MeilisearchClient client = _clientFactory.GetSearchClient();
            Meilisearch.Index index = client.Index(_hybrid.ChunkIndexName);

            SearchQuery searchQuery = new SearchQuery
            {
                Filter = $"documentId = \"{EscapeFilter(documentId)}\"",
                Limit = 50,
                AttributesToRetrieve = ["id", "chunkIndex"],
                Sort = ["chunkIndex:asc"],
            };

            ISearchable<RepChunkDoc> results = await index.SearchAsync<RepChunkDoc>("", searchQuery, cancellationToken);
            List<RepChunkDoc> chunks = results.Hits?.ToList() ?? [];
            if (chunks.Count == 0) return [initialChunkId];

            int max = Math.Min(_options.MaxSourceChunks, chunks.Count);
            if (max <= 1) return [initialChunkId];

            List<string> selected = [initialChunkId];
            double step = (double)(chunks.Count - 1) / (max - 1);
            for (int i = 1; i < max; i++)
            {
                int idx = (int)Math.Round(i * step);
                string candidate = chunks[idx].Id ?? "";
                if (!string.IsNullOrEmpty(candidate) && !selected.Contains(candidate))
                    selected.Add(candidate);
            }
            return selected;
        }
        catch (OperationCanceledException) { throw; }
        catch { return [initialChunkId]; }
    }

    private List<SimilarCandidate> AggregateWithRrf(List<List<SimilarCandidate>> resultLists)
    {
        int k = _options.Aggregation.RrfK;
        Dictionary<string, (SimilarCandidate Best, double RrfScore, int MatchCount)> scores = new(StringComparer.Ordinal);

        foreach (List<SimilarCandidate> list in resultLists)
        {
            // Deduplicate by documentId within this list first
            Dictionary<string, SimilarCandidate> deduped = new(StringComparer.Ordinal);
            foreach (SimilarCandidate c in list)
                if (!deduped.ContainsKey(c.DocumentId)) deduped[c.DocumentId] = c;

            int rankPos = 1;
            foreach (SimilarCandidate candidate in deduped.Values)
            {
                double rrfContribution = 1.0 / (k + rankPos);
                if (scores.TryGetValue(candidate.DocumentId, out var existing))
                {
                    SimilarCandidate best = (existing.Best.Score ?? 0) >= (candidate.Score ?? 0)
                        ? existing.Best
                        : candidate;
                    scores[candidate.DocumentId] = (best, existing.RrfScore + rrfContribution, existing.MatchCount + 1);
                }
                else
                {
                    scores[candidate.DocumentId] = (candidate, rrfContribution, 1);
                }
                rankPos++;
            }
        }

        return scores.OrderByDescending(kvp => kvp.Value.RrfScore)
            .Select(kvp => kvp.Value.Best with { MatchedSourceCount = kvp.Value.MatchCount })
            .ToList();
    }

    private IReadOnlyList<SnippetSegment> BuildSnippet(string content)
    {
        if (string.IsNullOrEmpty(content)) return [];
        string trimmed = content.Length > _options.MaxSnippetCharacters
            ? content[.._options.MaxSnippetCharacters] + "…"
            : content;
        return [new SnippetSegment(trimmed, false)];
    }

    private DocumentAccessInfo? BuildDocumentAccessInfo(string documentId, string? uri, DocumentSourceAccess access)
    {
        if (!_documentAccess.Enabled) return null;

        // Web sources: link to the original URL
        if (access.IsWeb)
        {
            string? sourceUrl = access.SourceUrl ?? uri;
            if (string.IsNullOrEmpty(sourceUrl) || !UrlValidator.IsSafeDisplayUrl(sourceUrl)) return null;
            return new DocumentAccessInfo(CanOpen: true, CanDownload: false, OpenUrl: sourceUrl, DownloadUrl: null);
        }

        // File sources
        if (!access.IsFile) return null;
        string encoded = DocumentAccessId.Encode(documentId);
        string openUrl = $"/documents/{encoded}/open";
        string downloadUrl = $"/documents/{encoded}/download";

        string? extension = Path.GetExtension(access.FilePath);
        bool isInline = !string.IsNullOrEmpty(extension) && InlineContentTypes.IsInline(extension);
        bool canOpen = (isInline && _documentAccess.AllowInlinePreview) || _documentAccess.AllowDownload;
        bool canDownload = isInline && _documentAccess.AllowDownload;

        return new DocumentAccessInfo(canOpen, canDownload, canOpen ? openUrl : null, canDownload ? downloadUrl : null);
    }

    private static string EscapeFilter(string value) =>
        value.Replace("\\", "\\\\").Replace("\"", "\\\"");
}

internal sealed record SimilarCandidate(
    string ChunkId,
    string DocumentId,
    string Title,
    string Content,
    string? Uri,
    string[]? CategoryIds,
    DocumentSourceLocation? SourceLocation,
    double? Score,
    int MatchedSourceCount);

internal sealed class SimilarChunkDoc
{
    public string? Id { get; set; }
    public string? DocumentId { get; set; }
    public string? Title { get; set; }
    public string? Content { get; set; }
    public string? Uri { get; set; }
    public string[]? CategoryIds { get; set; }
    [JsonPropertyName("sourceLocation")] public DocumentSourceLocation? SourceLocation { get; set; }
    [JsonPropertyName("_rankingScore")] public double? RankingScore { get; set; }
}

internal sealed class RepChunkDoc
{
    public string? Id { get; set; }
    public int ChunkIndex { get; set; }
}
