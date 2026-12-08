using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Lantern.Core.DocumentAccess;
using Lantern.Core.Search;
using Lantern.Infrastructure.Persistence;
using Meilisearch;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Lantern.Infrastructure.Search;

/// <summary>
/// ISearchService implementation backed by a Meilisearch instance.
/// </summary>
public sealed class MeilisearchSearchService : ISearchService, IDocumentPassageSearch
{
    private const int PageSize = 10;
    private const int HybridPageSize = 20;
    private const double TaskTimeoutMs = 30_000;
    private const string MatchStart = "\u0001";
    private const string MatchEnd = "\u0002";
    private const int SnippetCropLength = 40;

    internal static readonly string[] ChunkResultAttributes =
    [
        "id", "documentId", "sourceId", "sourceType", "title", "content", "chunkIndex", "sectionTitle",
        "pageNumber", "slideNumber", "sheetName", "startLine", "endLine", "uri", "extension", "mimeType",
        "size", "modifiedAt", "indexedAt", "categoryIds", "sourceLocation", "sourceLocationVersion",
    ];
    private static readonly string[] DocumentPageAttributes =
    [
        "id", "title", "uri", "url", "path", "sourcePath", "documentType", "sourceId", "sourceType",
        "extension", "mimeType", "size", "modifiedAt", "indexedAt", "categoryIds"
    ];

    private readonly IMeilisearchClientFactory _clientFactory;
    private MeilisearchClient _client = null!;
    private readonly string _indexName;
    private readonly ILogger<MeilisearchSearchService> _logger;
    private readonly IDocumentIndexingService _indexing;
    private readonly HybridSearchOptions _hybridOptions;
    private readonly DocumentAccessOptions _documentAccessOptions;
    private readonly IDocumentAccessService? _documentAccessService;
    private readonly IDbContextFactory<LanternDbContext>? _crawlerRegistry;

    public MeilisearchSearchService(
        IMeilisearchClientFactory clientFactory,
        MeilisearchOptions options,
        ILogger<MeilisearchSearchService> logger,
        IDocumentIndexingService? indexing = null,
        HybridSearchOptions? hybridOptions = null,
        DocumentAccessOptions? documentAccessOptions = null,
        IDocumentAccessService? documentAccessService = null,
        IDbContextFactory<LanternDbContext>? crawlerRegistry = null)
    {
        _clientFactory = clientFactory;
        _indexName = options.IndexName;
        _logger = logger;
        _indexing = indexing ?? new MeilisearchIndexingService(_clientFactory, options,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<MeilisearchIndexingService>.Instance);
        _hybridOptions = hybridOptions ?? new HybridSearchOptions();
        _documentAccessOptions = documentAccessOptions ?? new DocumentAccessOptions();
        _documentAccessService = documentAccessService;
        _crawlerRegistry = crawlerRegistry;
    }

    private void EnsureClient()
    {
        if (null == _client)
        {
            _client = _clientFactory.GetSearchClient();
        }
    }

    // -----------------------------------------------------------------------
    // Phase 1: paginated UI search
    // -----------------------------------------------------------------------

    public Task<SearchPageResponse> SearchPageAsync(
        string query,
        int page,
        CancellationToken cancellationToken = default)
        => SearchPageAsync(query, page, null, cancellationToken);

    public async Task<SearchPageResponse> SearchPageAsync(
        string query,
        int page,
        SearchFilters? filters,
        CancellationToken cancellationToken)
    {
        if (!SearchQueryValidator.IsValid(query))
            return EmptyResponse(query, page);

        EnsureClient();

        page = SearchQueryValidator.NormalizePage(page);
        int offset = SearchQueryValidator.CalculateOffset(page, PageSize);

        try
        {
            await _indexing.EnsureIndexAsync(cancellationToken);
            Meilisearch.Index index = _client.Index(_indexName);
            SearchQuery searchQuery = new SearchQuery
            {
                Limit = PageSize,
                Offset = offset,
                Filter = await BuildDocumentListFilterAsync(filters, requireDocumentId: false, cancellationToken),
                AttributesToRetrieve = DocumentPageAttributes,
                AttributesToCrop = ["content"],
                AttributesToHighlight = ["title", "content"],
                CropLength = SnippetCropLength,
                CropMarker = "\u2026",
                HighlightPreTag = MatchStart,
                HighlightPostTag = MatchEnd,
            };

            long started = Stopwatch.GetTimestamp();
            ISearchable<MeiliDocument> searchable = await index.SearchAsync<MeiliDocument>(query, searchQuery, cancellationToken);
            SearchResult<MeiliDocument> results = (Meilisearch.SearchResult<MeiliDocument>)searchable;

            IReadOnlySet<Guid> allowedCrawlerIds = _documentAccessService != null && _documentAccessOptions.Enabled
                ? await _documentAccessService.GetAllowedCrawlerIdsAsync(cancellationToken)
                : new HashSet<Guid>();

            List<SearchPageItem> items = results.Hits.Select(h =>
            {
                var (snippet, segments, titleSegments) = BuildDocumentSnippetWithSegments(h);
                SearchPageItem item = new SearchPageItem(
                    Id: h.Id,
                    Title: string.IsNullOrEmpty(h.Title) ? "(Untitled)" : h.Title,
                    Url: h.Uri ?? h.Url,
                    Path: h.Path ?? h.SourcePath,
                    Snippet: snippet,
                    DocumentType: h.Extension?.TrimStart('.').ToUpperInvariant() ?? h.DocumentType ?? h.SourceType?.ToUpperInvariant(),
                    SourceId: h.SourceId, SourceType: h.SourceType, Extension: h.Extension,
                    MimeType: h.MimeType, Size: h.Size, ModifiedAt: h.ModifiedAt, IndexedAt: h.IndexedAt,
                    CategoryIds: h.CategoryIds,
                    TitleSegments: titleSegments,
                    SnippetSegments: segments);
                return item with { DocumentAccess = BuildDocumentAccessInfo(item, allowedCrawlerIds) };
            }).ToList();

            long totalHits = results.EstimatedTotalHits;
            LogSearch(SearchMode.Keyword, _indexName, 0, MeilisearchIndexingService.SearchableAttributes,
                searchQuery, results.Hits.Count, results.Hits.Count, items.Count, started);

            return new SearchPageResponse(
                Items: items,
                TotalHits: totalHits,
                Page: page,
                PageSize: PageSize,
                Query: query);
        }
        catch (MeilisearchApiError ex)
        {
            _logger.LogError(ex, "Meilisearch API error during SearchPageAsync for query '{Query}'", query);
            throw new SearchException("Meilisearch returned an error during search.", ex);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "HTTP error contacting Meilisearch during SearchPageAsync for query '{Query}'", query);
            throw new SearchException("Could not reach the Meilisearch server.", ex);
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException)
        {
            _logger.LogError(ex, "Meilisearch index initialization did not complete");
            throw new SearchException("The search index could not be initialized. Please try again later.", ex);
        }
    }

    // -----------------------------------------------------------------------
    // Phase 3.5: hybrid search over chunk index
    // -----------------------------------------------------------------------

    public Task<SearchPageResponse> SearchChunksPageAsync(
        string query,
        int page,
        SearchMode mode,
        CancellationToken cancellationToken = default)
        => SearchChunksPageAsync(query, page, mode, null, cancellationToken);

    public async Task<SearchPageResponse> SearchChunksPageAsync(
        string query,
        int page,
        SearchMode mode,
        SearchFilters? filters,
        CancellationToken cancellationToken = default)
    {
        if (mode == SearchMode.Hybrid && !_hybridOptions.Enabled)
            throw new SearchException("Hybrid search is disabled.");

        bool hybrid = mode == SearchMode.Hybrid;
        int pageSize = hybrid ? HybridPageSize : PageSize;
        page = SearchQueryValidator.NormalizePage(page);
        long offset = (page - 1L) * pageSize;
        if (!SearchQueryValidator.IsValid(query) || offset > int.MaxValue)
            return new SearchPageResponse([], hybrid ? null : 0, page, pageSize, query ?? "", HasNextPage: false);

        EnsureClient();

        try
        {
            Meilisearch.Index index = _client.Index(_hybridOptions.ChunkIndexName);
            SearchQuery searchQuery = new SearchQuery
            {
                // The extra distinct hit determines whether the engine can serve another page.
                Limit = pageSize + 1,
                Offset = (int)offset,
                Distinct = "documentId",
                Filter = await BuildDocumentListFilterAsync(filters, requireDocumentId: true, cancellationToken),
                // Retrieve only what the result list needs; sourceSpans (line maps used by the
                // preview) are not sent with search results.
                AttributesToRetrieve = ChunkResultAttributes,
                AttributesToCrop = ["content"],
                AttributesToHighlight = ["title", "content"],
                CropLength = SnippetCropLength,
                CropMarker = "\u2026",
                HighlightPreTag = MatchStart,
                HighlightPostTag = MatchEnd,
            };

            if (hybrid)
            {
                searchQuery.Hybrid = new HybridSearch
                {
                    Embedder = _hybridOptions.EmbedderName,
                    SemanticRatio = _hybridOptions.SemanticRatio
                };
                if (_hybridOptions.RankingScoreThreshold > 0.0)
                    searchQuery.RankingScoreThreshold = (decimal)_hybridOptions.RankingScoreThreshold;
                // Always request ranking scores for hybrid search so app-side filtering
                // can reject any chunks that slip past Meilisearch's threshold (e.g., due
                // to distinct deduplication ordering edge cases).
                searchQuery.ShowRankingScore = true;
            }

            if (_hybridOptions.LogRankingScores)
                searchQuery.ShowRankingScore = true;

            long started = Stopwatch.GetTimestamp();
            ISearchable<MeiliChunkDocument> searchable = await index.SearchAsync<MeiliChunkDocument>(query, searchQuery, cancellationToken);
            SearchResult<MeiliChunkDocument> results = (Meilisearch.SearchResult<MeiliChunkDocument>)searchable;

            if (results.Hits == null)
            {
                _logger.LogError(
                    "{SearchMode} search on index '{IndexName}' returned a response without hits.",
                    mode, _hybridOptions.ChunkIndexName);
                throw new SearchException("The chunk index returned an invalid search response.");
            }

            if (results.Hits.Any(hit => string.IsNullOrWhiteSpace(hit.DocumentId)))
                throw new SearchException("The chunk index returned a hit without a valid document ID. Recrawl the affected source.");

            IReadOnlySet<Guid> allowedCrawlerIds = _documentAccessService != null && _documentAccessOptions.Enabled
                ? await _documentAccessService.GetAllowedCrawlerIdsAsync(cancellationToken)
                : new HashSet<Guid>();

            double appThreshold = hybrid ? _hybridOptions.RankingScoreThreshold : 0.0;
            List<SearchPageItem> items = results.Hits
                .Take(pageSize)
                .Where(h => appThreshold <= 0.0 || h.RankingScore == null || h.RankingScore >= appThreshold)
                .Select(h =>
                {
                    var (snippet, segments, titleSegments, location) = BuildChunkSnippetWithSegments(h);
                    SearchPageItem item = new SearchPageItem(
                        Id: h.DocumentId!,
                        Title: string.IsNullOrEmpty(h.Title) ? "(Untitled)" : h.Title,
                        Url: h.SourceType == "file" ? null : (h.Uri ?? ""),
                        Path: h.SourceType == "file" ? DecodeFileUri(h.Uri) : null,
                        Snippet: snippet,
                        DocumentType: h.Extension?.TrimStart('.').ToUpperInvariant(),
                        SourceId: h.SourceId, SourceType: h.SourceType, Extension: h.Extension,
                        MimeType: h.MimeType, Size: h.Size, ModifiedAt: h.ModifiedAt, IndexedAt: h.IndexedAt,
                        CategoryIds: h.CategoryIds,
                        TitleSegments: titleSegments,
                        SnippetSegments: segments,
                        LocationLabel: location?.ToLabel(),
                        // The best-ranked chunk of this document (distinct on documentId): the actual hit.
                        RepresentativeChunkId: string.IsNullOrEmpty(h.Id) ? null : h.Id,
                        SourceLocation: location);
                    return item with { DocumentAccess = BuildDocumentAccessInfo(item, allowedCrawlerIds) };
                }).ToList();

            LogSearch(mode, _hybridOptions.ChunkIndexName, searchQuery.Hybrid?.SemanticRatio ?? 0,
                MeilisearchChunkIndexingService.SearchableAttributes, searchQuery, results.Hits.Count,
                results.Hits.Count, items.Count, started, results.Hits);

            return new SearchPageResponse(
                Items: items,
                // Meilisearch 1.57 can count unvisited chunks in Hybrid totals and facets.
                TotalHits: hybrid ? null : results.EstimatedTotalHits,
                Page: page,
                PageSize: pageSize,
                Query: query,
                HasNextPage: results.Hits.Count > pageSize,
                // Server-held context for lazy passage retrieval (UX-7); ordinary search sends nothing extra.
                Context: new SearchContext(query, mode, filters,
                    hybrid ? _hybridOptions.EmbedderName : null,
                    hybrid ? _hybridOptions.SemanticRatio : 0.0,
                    hybrid ? _hybridOptions.RankingScoreThreshold : 0.0));
        }
        catch (MeilisearchApiError ex)
        {
            _logger.LogError(ex, "Meilisearch API error during SearchChunksPageAsync for query '{Query}'", query);
            throw new SearchException("Meilisearch returned an error during chunk search.", ex);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "HTTP error contacting Meilisearch during SearchChunksPageAsync for query '{Query}'", query);
            throw new SearchException("Could not reach the Meilisearch server.", ex);
        }
    }

    // -----------------------------------------------------------------------
    // UX-7: document-scoped passage retrieval
    // -----------------------------------------------------------------------

    /// <summary>
    /// Searches the chunks of one document with the original query and effective configuration of
    /// <paramref name="context"/>. Differences from ordinary search, by design: no <c>distinct</c>
    /// (several chunks of the document are wanted), a mandatory server-built <c>documentId</c> filter
    /// combined with the original category filter, keyword matching on passage body text only
    /// (<c>content</c>; titles repeated in every chunk must not make every chunk a match), ranking
    /// scores returned, and the context's captured query vector supplied when available so the
    /// engine does not embed the query again.
    /// </summary>
    public async Task<PassageCandidateBatch> SearchDocumentPassagesAsync(SearchContext context, string documentId, int limit, double? rankingScoreThreshold, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (string.IsNullOrEmpty(documentId) || documentId.Length > 2048 || documentId.Any(char.IsControl))
            throw new ArgumentException("Invalid document identifier.", nameof(documentId));
        if (limit is < 1 or > 200) throw new ArgumentOutOfRangeException(nameof(limit));
        bool hybrid = context.Mode == SearchMode.Hybrid;
        if (hybrid && !_hybridOptions.Enabled) throw new SearchException("Hybrid search is disabled.");
        if (!SearchQueryValidator.IsValid(context.Query)) return new PassageCandidateBatch([], false);

        EnsureClient();
        string documentClause = $"documentId = \"{documentId.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"";
        string? baseFilter = BuildFilter(context.Filters);
        SearchQuery searchQuery = new()
        {
            Limit = limit + 1,
            Filter = baseFilter == null ? documentClause : $"{documentClause} AND {baseFilter}",
            AttributesToRetrieve = PassageAttributes,
            AttributesToSearchOn = ["content"],
            AttributesToCrop = ["content"],
            AttributesToHighlight = ["content"],
            CropLength = SnippetCropLength,
            CropMarker = "\u2026",
            HighlightPreTag = MatchStart,
            HighlightPostTag = MatchEnd,
            ShowRankingScore = true,
        };
        if (hybrid)
        {
            searchQuery.Hybrid = new HybridSearch { Embedder = context.Embedder ?? _hybridOptions.EmbedderName, SemanticRatio = context.SemanticRatio };
            if (context.QueryVector is { } vector) searchQuery.Vector = Array.ConvertAll(vector, v => (double)v);
            if (rankingScoreThreshold is double threshold && threshold > 0.0) searchQuery.RankingScoreThreshold = (decimal)threshold;
        }

        try
        {
            ISearchable<MeiliChunkDocument> searchable = await _client.Index(_hybridOptions.ChunkIndexName)
                .SearchAsync<MeiliChunkDocument>(context.Query, searchQuery, cancellationToken);
            List<MeiliChunkDocument> hits = searchable.Hits?.ToList() ?? [];
            List<PassageCandidate> candidates = [];
            foreach (MeiliChunkDocument hit in hits.Take(limit))
            {
                // The filter guarantees this; the check keeps a misconfigured index from leaking other documents.
                if (!string.Equals(hit.DocumentId, documentId, StringComparison.Ordinal) || string.IsNullOrEmpty(hit.Id)) continue;
                string? marked = hit.Formatted?.Content;
                IReadOnlyList<SnippetSegment> snippet = !string.IsNullOrEmpty(marked)
                    ? ParseSnippetSegments(marked) ?? [new SnippetSegment(RemoveMatchMarkers(marked), false)]
                    : [new SnippetSegment(BuildSnippet(hit.Content) ?? "", false)];
                candidates.Add(new PassageCandidate(
                    hit.Id, documentId, hit.ChunkIndex, hit.Content ?? "", snippet,
                    DocumentSourceLocation.Resolve(hit.SourceLocation, hit.SourceLocationVersion, hit.PageNumber, hit.SlideNumber, hit.SheetName, hit.StartLine, hit.EndLine),
                    hit.SourceSpans, hit.RankingScore, hit.ModifiedAt));
            }
            return new PassageCandidateBatch(candidates, hits.Count > limit);
        }
        catch (MeilisearchApiError ex)
        {
            _logger.LogError(ex, "Meilisearch API error during document passage search");
            throw new SearchException("Meilisearch returned an error during passage search.", ex);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "HTTP error contacting Meilisearch during document passage search");
            throw new SearchException("Could not reach the Meilisearch server.", ex);
        }
    }

    internal static readonly string[] PassageAttributes =
    [
        "id", "documentId", "content", "chunkIndex", "sectionTitle", "pageNumber", "slideNumber", "sheetName",
        "startLine", "endLine", "modifiedAt", "sourceLocation", "sourceLocationVersion", "sourceSpans",
    ];

    private void LogSearch(SearchMode mode, string indexName, double semanticRatio, string[] searchableAttributes,
        SearchQuery request, int rawHitCount, int uniqueDocumentCount, int returnedPageCount, long started,
        IReadOnlyCollection<MeiliChunkDocument>? hits = null)
    {
        if (!_logger.IsEnabled(LogLevel.Debug)) return;

        _logger.LogDebug(
            "Search {SearchMode} on {IndexUid} ratio {SemanticRatio} threshold {Threshold} searched {SearchableAttributes} " +
            "with filter {Filter} and distinct {Distinct}. Meilisearch returned {RawHitCount} hits and " +
            "{UniqueDocumentCount} unique documents. Page contains {ReturnedPageCount} documents. Duration {ElapsedMs} ms.",
            mode, indexName, semanticRatio, _hybridOptions.RankingScoreThreshold,
            string.Join(", ", searchableAttributes), (string?)request.Filter, request.Distinct,
            rawHitCount, uniqueDocumentCount, returnedPageCount, Stopwatch.GetElapsedTime(started).TotalMilliseconds);

        if (_hybridOptions.LogRankingScores && hits != null)
        {
            int rank = 0;
            foreach (MeiliChunkDocument hit in hits)
            {
                _logger.LogDebug(
                    "  Rank {Rank} DocumentId {DocumentId} Score {Score:F4}",
                    ++rank, hit.DocumentId, hit.RankingScore);
            }
        }
    }

    private async Task<string?> BuildDocumentListFilterAsync(SearchFilters? filters, bool requireDocumentId, CancellationToken ct)
    {
        string? filter = BuildFilter(filters, requireDocumentId);
        if (_crawlerRegistry is null) return filter;

        await using LanternDbContext db = await _crawlerRegistry.CreateDbContextAsync(ct);
        List<Guid> registered = await db.CrawlerDefinitions.Select(crawler => crawler.Id).ToListAsync(ct);
        // Legacy imports may lack crawler ownership. Rows with a recorded crawler source must
        // belong to this database, including paused crawlers. Apply before ranking and pagination.
        const string imported = "sourceType NOT EXISTS OR sourceType NOT IN ['file', 'web'] OR sourceId NOT EXISTS OR sourceId IS NULL OR sourceId IS EMPTY";
        string sourceFilter = registered.Count == 0
            ? $"({imported})"
            : $"({imported} OR sourceId IN [{string.Join(", ", registered.Select(id => $"'{id:D}'"))}])";
        return filter is null ? sourceFilter : $"{filter} AND {sourceFilter}";
    }

    private static string? BuildFilter(SearchFilters? filters, bool requireDocumentId = false)
    {
        List<string> clauses = [];
        if (requireDocumentId)
            clauses.Add("documentId EXISTS AND documentId IS NOT NULL AND documentId IS NOT EMPTY");
        if (!string.IsNullOrEmpty(filters?.CategoryKey))
            clauses.Add($"categoryIds = '{EscapeFilterValue(filters.CategoryKey)}'");
        if (!string.IsNullOrEmpty(filters?.SourceType))
            clauses.Add($"sourceType = '{EscapeFilterValue(filters.SourceType)}'");
        if (!string.IsNullOrEmpty(filters?.Extension))
            clauses.Add($"extension = '{EscapeFilterValue(filters.Extension)}'");
        return clauses.Count == 0 ? null : string.Join(" AND ", clauses);
    }

    private static string EscapeFilterValue(string value) =>
        value.Replace("'", "\\'");

    // -----------------------------------------------------------------------
    // Phase 0: legacy methods
    // -----------------------------------------------------------------------

    public async Task<SearchResult> SearchAsync(
        string indexUid,
        string query,
        CancellationToken cancellationToken = default)
    {
        if (indexUid == _indexName) await _indexing.EnsureIndexAsync(cancellationToken);
        EnsureClient();
        Meilisearch.Index index = _client.Index(indexUid);
        ISearchable<MeiliDocument> searchable = await index.SearchAsync<MeiliDocument>(query, cancellationToken: cancellationToken);
        SearchResult<MeiliDocument> results = (Meilisearch.SearchResult<MeiliDocument>)searchable;

        return new SearchResult
        {
            IndexUid = indexUid,
            Query = query,
            TotalHits = results.EstimatedTotalHits,
            ProcessingTimeMs = results.ProcessingTimeMs,
            Hits = results.Hits.Select(h => new SearchDocument
            {
                Id = h.Id,
                Title = h.Title,
                Content = h.Content,
                SourcePath = h.SourcePath,
                Url = h.Url,
                DocumentType = h.DocumentType,
                Uri = h.Uri ?? h.Url ?? "",
                Path = h.Path ?? h.SourcePath,
                SourceId = h.SourceId ?? "",
                SourceType = h.SourceType ?? "",
                Extension = h.Extension,
                MimeType = h.MimeType,
                Size = h.Size,
                ModifiedAt = h.ModifiedAt,
                IndexedAt = h.IndexedAt,
            }).ToList()
        };
    }

    public async Task IndexDocumentAsync(
        string indexUid,
        SearchDocument doc,
        CancellationToken cancellationToken = default)
    {
        if (indexUid != _indexName) throw new ArgumentException("Use the configured indexing service for document writes.", nameof(indexUid));
        await _indexing.UpsertAsync(doc, cancellationToken);
    }

    public async Task DeleteIndexAsync(string indexUid, CancellationToken cancellationToken = default)
    {
        EnsureClient();
        TaskInfo task = await _client.DeleteIndexAsync(indexUid, cancellationToken);
        TaskResource result = await _client.WaitForTaskAsync(task.TaskUid, timeoutMs: TaskTimeoutMs, cancellationToken: cancellationToken);
        if (result.Status != TaskInfoStatus.Succeeded) throw new InvalidOperationException($"Delete index task {task.TaskUid} failed: {result.Error}");
    }

    // -----------------------------------------------------------------------
    // Helpers
    // -----------------------------------------------------------------------

    private DocumentAccessInfo? BuildDocumentAccessInfo(SearchPageItem item, IReadOnlySet<Guid> allowedCrawlerIds)
    {
        if (_documentAccessService == null || !_documentAccessOptions.Enabled) return null;

        // Web results: link directly to the original URL
        if (SourcePathHelper.IsWebResult(item))
        {
            if (!UrlValidator.IsSafeDisplayUrl(item.Url)) return null;
            return new DocumentAccessInfo(CanOpen: true, CanDownload: false, OpenUrl: item.Url, DownloadUrl: null);
        }

        // File results: check crawler-level permission
        if (!Guid.TryParse(item.SourceId, out Guid crawlerId)) return null;
        if (!allowedCrawlerIds.Contains(crawlerId)) return null;

        string encoded = DocumentAccessId.Encode(item.Id);
        string openUrl = $"/documents/{encoded}/open";
        string downloadUrl = $"/documents/{encoded}/download";

        string? extension = item.Extension ?? Path.GetExtension(SourcePathHelper.GetCopyPath(item));
        bool isInline = InlineContentTypes.IsInline(extension);
        bool canOpen = (isInline && _documentAccessOptions.AllowInlinePreview) || _documentAccessOptions.AllowDownload;
        // Show a separate Download button only for inline formats (title opens inline, download is additional)
        bool canDownload = isInline && _documentAccessOptions.AllowDownload;

        // The crawler grant also permits extracted-text preview when file delivery is disabled.
        return new DocumentAccessInfo(canOpen, canDownload, canOpen ? openUrl : null, canDownload ? downloadUrl : null);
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

    private static SearchPageResponse EmptyResponse(string query, int page) =>
        new(Items: Array.Empty<SearchPageItem>(),
            TotalHits: 0,
            Page: SearchQueryValidator.NormalizePage(page),
            PageSize: PageSize,
            Query: query ?? "");

    private static string? BuildSnippet(string? content)
    {
        if (string.IsNullOrEmpty(content)) return null;
        return content.Length <= 200 ? content : content[..200];
    }

    private static (string? snippet, IReadOnlyList<SnippetSegment>? segments, IReadOnlyList<SnippetSegment>? titleSegments) BuildDocumentSnippetWithSegments(MeiliDocument hit)
    {
        JsonElement formatted = hit.Formatted?.Content ?? default;
        string? markedText = null;

        if (formatted.ValueKind == JsonValueKind.String)
        {
            markedText = formatted.GetString();
        }
        else if (formatted.ValueKind == JsonValueKind.Object)
        {
            string? firstPart = null;
            foreach (JsonProperty part in formatted.EnumerateObject())
            {
                string crop = part.Value.GetString()!;
                firstPart ??= crop;
                if (crop.Contains(MatchStart, StringComparison.Ordinal))
                {
                    markedText = crop;
                    break;
                }
            }
            markedText ??= firstPart;
        }

        var titleSegments = ParseSnippetSegments(hit.Formatted?.Title);

        if (!string.IsNullOrEmpty(markedText))
        {
            var segments = ParseSnippetSegments(markedText);
            string plain = RemoveMatchMarkers(markedText);
            return (plain, segments?.Count > 0 ? segments : null, titleSegments?.Count > 0 ? titleSegments : null);
        }

        return (BuildSnippet(hit.Content), null, titleSegments?.Count > 0 ? titleSegments : null);
    }

    private static (string? snippet, IReadOnlyList<SnippetSegment>? segments, IReadOnlyList<SnippetSegment>? titleSegments, DocumentSourceLocation? location) BuildChunkSnippetWithSegments(MeiliChunkDocument hit)
    {
        string? markedText = hit.Formatted?.Content;
        string? markedTitle = hit.Formatted?.Title;
        var titleSegments = ParseSnippetSegments(markedTitle);
        // The location of the same chunk that produced the snippet (the representative hit), never another chunk.
        DocumentSourceLocation? locationLabel = DocumentSourceLocation.Resolve(hit.SourceLocation, hit.SourceLocationVersion,
            hit.PageNumber, hit.SlideNumber, hit.SheetName, hit.StartLine, hit.EndLine);
        if (!string.IsNullOrEmpty(markedText))
        {
            var segments = ParseSnippetSegments(markedText);
            string plain = RemoveMatchMarkers(markedText);
            return (plain, segments?.Count > 0 ? segments : null,
                titleSegments?.Count > 0 ? titleSegments : null, locationLabel);
        }
        return (BuildSnippet(hit.Content), null, titleSegments?.Count > 0 ? titleSegments : null, locationLabel);
    }

    private static IReadOnlyList<SnippetSegment>? ParseSnippetSegments(string? text) =>
        SnippetParser.Parse(text, MatchStart, MatchEnd);

    private static string RemoveMatchMarkers(string text) =>
        text.Replace(MatchStart, "", StringComparison.Ordinal).Replace(MatchEnd, "", StringComparison.Ordinal);
}

/// <summary>
/// Internal document type used for Meilisearch serialization/deserialization.
/// </summary>
internal sealed class MeiliDocument
{
    public string? Uri { get; set; }
    public string? Path { get; set; }
    public string? SourceId { get; set; }
    public string? SourceType { get; set; }
    public string? Extension { get; set; }
    public string? MimeType { get; set; }
    public long? Size { get; set; }
    public DateTimeOffset? ModifiedAt { get; set; }
    public DateTimeOffset IndexedAt { get; set; }
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    [JsonConverter(typeof(SearchContentJsonConverter))] public string Content { get; set; } = "";
    [JsonPropertyName("_formatted")] public FormattedDocument? Formatted { get; set; }
    public string? SourcePath { get; set; }
    public string? Url { get; set; }
    public string? DocumentType { get; set; }
    public string[]? CategoryIds { get; set; }
}

internal sealed class FormattedDocument
{
    public JsonElement Content { get; set; }
    public string? Title { get; set; }
}

/// <summary>
/// Internal document type for chunk index deserialization.
/// </summary>
internal sealed class MeiliChunkDocument
{
    public string Id { get; set; } = "";
    public string? DocumentId { get; set; }
    public string? SourceId { get; set; }
    public string? SourceType { get; set; }
    public string Title { get; set; } = "";
    public string Content { get; set; } = "";
    public int ChunkIndex { get; set; }
    public string? SectionTitle { get; set; }
    public int? PageNumber { get; set; }
    public int? SlideNumber { get; set; }
    public string? SheetName { get; set; }
    public int? StartLine { get; set; }
    public int? EndLine { get; set; }
    public string? Uri { get; set; }
    public string? Extension { get; set; }
    public string? MimeType { get; set; }
    public long? Size { get; set; }
    public DateTimeOffset? ModifiedAt { get; set; }
    public DateTimeOffset? IndexedAt { get; set; }
    public string[]? CategoryIds { get; set; }
    [JsonPropertyName("sourceLocation")] public DocumentSourceLocation? SourceLocation { get; set; }
    [JsonPropertyName("sourceLocationVersion")] public int? SourceLocationVersion { get; set; }
    [JsonPropertyName("sourceSpans")] public int[]? SourceSpans { get; set; }
    [JsonPropertyName("_formatted")] public FormattedChunkDocument? Formatted { get; set; }
    [JsonPropertyName("_rankingScore")] public double? RankingScore { get; set; }
}

internal sealed class FormattedChunkDocument
{
    public string? Content { get; set; }
    public string? Title { get; set; }
}
