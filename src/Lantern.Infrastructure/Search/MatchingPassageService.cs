using System.Diagnostics;
using Lantern.Core.DocumentAccess;
using Lantern.Core.DocumentPreview;
using Lantern.Core.Search;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Lantern.Infrastructure.Search;

/// <summary>Computes the embedding of a search query with the same model the search engine uses.</summary>
public interface IQueryEmbeddingProvider
{
    Task<float[]?> EmbedQueryAsync(string text, CancellationToken cancellationToken);
}

/// <summary>
/// Lazy, document-scoped matching passages (UX-7). Every request is authorized again with the
/// Document Preview extracted-text policy: matching passages are indexed text beyond the result
/// snippet, so they are only returned where the preview could show that text. Nothing is cached
/// across requests except the query embedding inside the caller's own search context.
/// </summary>
public sealed class MatchingPassageService : IMatchingPassageService
{
    private readonly IDocumentPassageSearch _search;
    private readonly IDocumentAccessService _access;
    private readonly MatchingPassageOptions _options;
    private readonly DocumentPreviewOptions _preview;
    private readonly DocumentAccessOptions _documentAccess;
    private readonly HybridSearchOptions _hybrid;
    private readonly IQueryEmbeddingProvider? _embedding;
    private readonly ILogger<MatchingPassageService> _logger;

    public MatchingPassageService(
        IDocumentPassageSearch search,
        IDocumentAccessService access,
        IOptions<MatchingPassageOptions> options,
        IOptions<DocumentPreviewOptions> preview,
        IOptions<DocumentAccessOptions> documentAccess,
        IOptions<HybridSearchOptions> hybrid,
        ILogger<MatchingPassageService> logger,
        IQueryEmbeddingProvider? embedding = null)
    {
        _search = search;
        _access = access;
        _options = options.Value;
        _preview = preview.Value;
        _documentAccess = documentAccess.Value;
        _hybrid = hybrid.Value;
        _logger = logger;
        _embedding = embedding;
    }

    public bool IsEnabled => _options.Enabled && _hybrid.Enabled && _preview.Enabled && _preview.AllowExtractedTextPreview && _documentAccess.Enabled;

    public bool IsExpansionCandidate(SearchPageItem item, SearchContext? context)
    {
        if (!IsEnabled || context == null || string.IsNullOrEmpty(item.RepresentativeChunkId)) return false;
        // DocumentAccess is attached only for approved crawlers (files) or safe URLs (web).
        if (item.DocumentAccess == null) return false;
        return !SourcePathHelper.IsWebResult(item) || _preview.AllowWebContentPreview;
    }

    /// <summary>Effective hybrid threshold: the configured passage threshold can only be stricter than ordinary search.</summary>
    public double EffectiveThreshold(SearchContext context) =>
        context.Mode == SearchMode.Hybrid ? Math.Max(_options.RankingScoreThreshold ?? 0.0, context.RankingScoreThreshold) : 0.0;

    public async Task<MatchingPassageResult> GetPassagesAsync(SearchContext context, SearchPageItem item, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        string documentId = item.Id ?? "";
        if (!IsEnabled) return MatchingPassageResult.Fail(MatchingPassageStatus.Disabled, documentId);
        if (context == null || string.IsNullOrEmpty(documentId) || string.IsNullOrEmpty(item.RepresentativeChunkId))
            return MatchingPassageResult.Fail(MatchingPassageStatus.InvalidRequest, documentId);

        // Authorization against current authoritative metadata (no cached decisions).
        DocumentSourceAccess source;
        try
        {
            source = await _access.AuthorizeSourceAsync(documentId, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Passage authorization failed for a document");
            return MatchingPassageResult.Fail(MatchingPassageStatus.Unavailable, documentId);
        }
        if (!source.IsAuthorized)
        {
            MatchingPassageStatus status = source.Error switch
            {
                DocumentAccessError.NotFound => MatchingPassageStatus.NotFound,
                DocumentAccessError.Disabled => MatchingPassageStatus.Disabled,
                DocumentAccessError.Unavailable => MatchingPassageStatus.Unavailable,
                _ => MatchingPassageStatus.Forbidden,
            };
            return MatchingPassageResult.Fail(status, documentId);
        }
        bool textPermitted = source.IsFile || (source.IsWeb && _preview.AllowWebContentPreview);
        if (!textPermitted) return MatchingPassageResult.Fail(MatchingPassageStatus.Forbidden, documentId);

        long started = Stopwatch.GetTimestamp();
        if (context.Mode == SearchMode.Hybrid && context.QueryVector == null && _embedding != null)
        {
            // One query embedding per search context; later expansions reuse it.
            try { context.CaptureQueryVector(await _embedding.EmbedQueryAsync(context.Query, cancellationToken)); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogInformation(ex, "Query embedding unavailable; the search engine embeds the query instead");
            }
        }

        PassageCandidateBatch batch;
        try
        {
            batch = await _search.SearchDocumentPassagesAsync(context, documentId, _options.CandidateLimit, EffectiveThreshold(context), cancellationToken);
        }
        catch (SearchException ex)
        {
            _logger.LogWarning(ex, "Passage search failed");
            return MatchingPassageResult.Fail(MatchingPassageStatus.Unavailable, documentId);
        }
        double searchMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

        // Never mix revisions: chunks carry the indexed document's modification time.
        if (item.ModifiedAt is DateTimeOffset seen && batch.Candidates.Any(c => c.ModifiedAt is DateTimeOffset m && Math.Abs((m - seen).TotalSeconds) > 1))
            return MatchingPassageResult.Fail(MatchingPassageStatus.Stale, documentId);

        // Passage relevance policy (hybrid): a keyword match in the body text, or a semantic score high
        // enough on its own. Candidates are never added to fill the list.
        List<PassageCandidate> relevant = context.Mode == SearchMode.Hybrid
            ? batch.Candidates.Where(c => PassesHybridPolicy(c, context.Query, _options.SemanticOnlyThreshold)).ToList()
            : [.. batch.Candidates];
        int belowRelevance = batch.Candidates.Count - relevant.Count;

        long dedupStarted = Stopwatch.GetTimestamp();
        // The representative is considered first so an overlapping candidate never displaces it.
        List<PassageCandidate> ordered = [.. relevant];
        int repIndex = ordered.FindIndex(c => c.ChunkId == item.RepresentativeChunkId);
        Dictionary<string, int> rank = batch.Candidates.Select((c, i) => (c.ChunkId, i)).GroupBy(x => x.ChunkId).ToDictionary(g => g.Key, g => g.First().i + 1);
        if (repIndex > 0) { PassageCandidate rep = ordered[repIndex]; ordered.RemoveAt(repIndex); ordered.Insert(0, rep); }
        (List<PassageCandidate> kept, int removed) = PassageDeduplicator.Select(ordered, _options.OverlapThreshold);
        kept.Sort((a, b) => rank[a.ChunkId].CompareTo(rank[b.ChunkId]));
        double dedupMs = Stopwatch.GetElapsedTime(dedupStarted).TotalMilliseconds;

        List<MatchingPassage> passages = [];
        int characters = 0;
        bool truncated = false;
        foreach (PassageCandidate candidate in kept)
        {
            if (passages.Count >= _options.MaxPassagesPerDocument) { truncated = true; break; }
            IReadOnlyList<SnippetSegment> snippet = Bound(candidate.Snippet, _options.MaxSnippetCharacters);
            int length = snippet.Sum(s => s.Text.Length);
            if (characters + length > _options.MaxResponseCharacters) { truncated = true; break; }
            characters += length;
            passages.Add(new MatchingPassage(candidate.ChunkId, documentId, snippet, candidate.Location,
                rank[candidate.ChunkId], candidate.ChunkIndex, candidate.ChunkId == item.RepresentativeChunkId));
        }

        _logger.LogDebug("Passages for a document: candidates {Candidates}, duplicates {Duplicates}, returned {Returned}, search {SearchMs:F1} ms, dedup {DedupMs:F2} ms, vectorReused {Reused}",
            batch.Candidates.Count, removed, passages.Count, searchMs, dedupMs, context.QueryVector != null);
        return new MatchingPassageResult(MatchingPassageStatus.Success, documentId, passages, batch.Candidates.Count, removed,
            batch.HasMoreCandidates, truncated, repIndex >= 0, belowRelevance);
    }

    /// <summary>
    /// Hybrid passage policy (UX-7.3): the passage is shown when the engine highlighted a literal
    /// keyword match in its body — a highlighted fragment that occurs in the query itself, ignoring case
    /// and width (typo-tolerant matches such as "proce" for "probe" are not evidence on their own) — or
    /// when its ranking score reaches <paramref name="semanticOnlyThreshold"/> (null: no extra bar).
    /// </summary>
    public static bool PassesHybridPolicy(PassageCandidate candidate, string query, double? semanticOnlyThreshold) =>
        HasLiteralMatch(candidate.Snippet, query)
        || semanticOnlyThreshold is not double bar
        || (candidate.RankingScore ?? 0.0) >= bar;

    public static bool HasLiteralMatch(IReadOnlyList<SnippetSegment> snippet, string query)
    {
        string normalizedQuery = Normalize(query);
        return snippet.Any(s => s.IsHighlighted && Normalize(s.Text) is { Length: > 0 } text && normalizedQuery.Contains(text, StringComparison.Ordinal));
    }

    private static string Normalize(string text) => text.Normalize(System.Text.NormalizationForm.FormKC).ToLowerInvariant().Trim();

    /// <summary>Keeps at most <paramref name="max"/> characters of segment text, cutting at a segment boundary or inside the last one.</summary>
    internal static IReadOnlyList<SnippetSegment> Bound(IReadOnlyList<SnippetSegment> segments, int max)
    {
        List<SnippetSegment> result = [];
        int used = 0;
        foreach (SnippetSegment segment in segments)
        {
            if (used + segment.Text.Length <= max) { result.Add(segment); used += segment.Text.Length; continue; }
            int remaining = max - used;
            if (remaining > 0) result.Add(segment with { Text = segment.Text[..remaining] });
            result.Add(new SnippetSegment("…", false));
            break;
        }
        return result;
    }
}

/// <summary>Used when the configured search service cannot search inside documents.</summary>
internal sealed class UnavailablePassageSearch : IDocumentPassageSearch
{
    public Task<PassageCandidateBatch> SearchDocumentPassagesAsync(SearchContext context, string documentId, int limit, double? rankingScoreThreshold, CancellationToken cancellationToken) =>
        throw new SearchException("Passage search is not available for the configured search service.");
}
