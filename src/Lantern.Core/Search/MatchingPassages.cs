namespace Lantern.Core.Search;

/// <summary>Configuration section "MatchingPassages" (UX-7).</summary>
public sealed class MatchingPassageOptions
{
    public const string SectionName = "MatchingPassages";

    /// <summary>Master switch for expanding a result into further matching passages.</summary>
    public bool Enabled { get; set; } = true;
    /// <summary>Passages shown when a result is expanded; the rest are revealed with Show more.</summary>
    public int InitialPassageCount { get; set; } = 3;
    /// <summary>Upper bound of distinct passages returned for one document.</summary>
    public int MaxPassagesPerDocument { get; set; } = 10;
    /// <summary>Raw chunk candidates retrieved from the search engine for one document (one request).</summary>
    public int CandidateLimit { get; set; } = 30;
    /// <summary>
    /// Hybrid passage threshold. Null inherits HybridSearch:RankingScoreThreshold; a configured value
    /// can only make filtering stricter (the effective value is the larger of the two).
    /// </summary>
    public double? RankingScoreThreshold { get; set; }
    /// <summary>
    /// Hybrid passages without a keyword match in their body text must reach this ranking score to be
    /// shown. Null disables the extra bar. Default 0.86, chosen with the UX-7 passage evaluation: within
    /// one document the semantic scores of relevant and irrelevant short passages overlap heavily, and
    /// the inherited document-level threshold (0.6) alone showed 104 irrelevant passages out of 119.
    /// </summary>
    public double? SemanticOnlyThreshold { get; set; } = 0.86;
    /// <summary>Share of the smaller passage's source lines/rows that must overlap for it to count as a duplicate.</summary>
    public double OverlapThreshold { get; set; } = 0.7;
    public int MaxSnippetCharacters { get; set; } = 600;
    public int MaxResponseCharacters { get; set; } = 10_000;

    public string? GetValidationError()
    {
        if (MaxPassagesPerDocument is < 1 or > 50) return "MatchingPassages:MaxPassagesPerDocument must be between 1 and 50.";
        if (InitialPassageCount < 1 || InitialPassageCount > MaxPassagesPerDocument) return "MatchingPassages:InitialPassageCount must be between 1 and MaxPassagesPerDocument.";
        if (CandidateLimit < MaxPassagesPerDocument || CandidateLimit > 200) return "MatchingPassages:CandidateLimit must be between MaxPassagesPerDocument and 200.";
        if (RankingScoreThreshold is double t && (!double.IsFinite(t) || t < 0.0 || t > 1.0)) return "MatchingPassages:RankingScoreThreshold must be empty or between 0.0 and 1.0.";
        if (SemanticOnlyThreshold is double so && (!double.IsFinite(so) || so < 0.0 || so > 1.0)) return "MatchingPassages:SemanticOnlyThreshold must be empty or between 0.0 and 1.0.";
        if (!double.IsFinite(OverlapThreshold) || OverlapThreshold <= 0.0 || OverlapThreshold > 1.0) return "MatchingPassages:OverlapThreshold must be greater than 0.0 and at most 1.0.";
        if (MaxSnippetCharacters is < 100 or > 5_000) return "MatchingPassages:MaxSnippetCharacters must be between 100 and 5000.";
        if (MaxResponseCharacters < MaxSnippetCharacters || MaxResponseCharacters > 200_000) return "MatchingPassages:MaxResponseCharacters must be between MaxSnippetCharacters and 200000.";
        return null;
    }
}

/// <summary>
/// Server-held context of one executed search, kept in the user's interactive session (never sent to
/// or accepted from the browser). Passage retrieval reuses exactly these values. The query embedding
/// is captured once, on the first expansion that needs it, and reused for later expansions.
/// </summary>
public sealed class SearchContext
{
    private float[]? _queryVector;

    public SearchContext(string query, SearchMode mode, SearchFilters? filters, string? embedder, double semanticRatio, double rankingScoreThreshold)
    {
        Query = query;
        Mode = mode;
        Filters = filters;
        Embedder = embedder;
        SemanticRatio = semanticRatio;
        RankingScoreThreshold = rankingScoreThreshold;
    }

    public Guid Id { get; } = Guid.NewGuid();
    public DateTimeOffset CreatedAt { get; } = DateTimeOffset.UtcNow;
    public string Query { get; }
    public SearchMode Mode { get; }
    public SearchFilters? Filters { get; }
    public string? Embedder { get; }
    public double SemanticRatio { get; }
    public double RankingScoreThreshold { get; }

    /// <summary>The query embedding returned by the search engine for this context, once captured.</summary>
    public float[]? QueryVector => Volatile.Read(ref _queryVector);

    /// <summary>Stores the engine's query embedding the first time it is seen; later calls keep the first value.</summary>
    public void CaptureQueryVector(float[]? vector)
    {
        if (vector is { Length: > 0 } && vector.All(float.IsFinite))
            Interlocked.CompareExchange(ref _queryVector, vector, null);
    }
}

/// <summary>A raw chunk returned by document-scoped retrieval, in engine ranking order.</summary>
public sealed record PassageCandidate(
    string ChunkId,
    string DocumentId,
    int ChunkIndex,
    string Content,
    IReadOnlyList<SnippetSegment> Snippet,
    DocumentSourceLocation? Location,
    int[]? SourceSpans,
    double? RankingScore,
    DateTimeOffset? ModifiedAt);

public sealed record PassageCandidateBatch(IReadOnlyList<PassageCandidate> Candidates, bool HasMoreCandidates);

/// <summary>One distinct matching passage of a document.</summary>
/// <param name="RelevanceRank">1-based position in the document-scoped engine ranking.</param>
/// <param name="SourceOrder">Original extraction order (chunk ordinal) used for source ordering.</param>
public sealed record MatchingPassage(
    string ChunkId,
    string DocumentId,
    IReadOnlyList<SnippetSegment> Snippet,
    DocumentSourceLocation? Location,
    int RelevanceRank,
    int SourceOrder,
    bool IsRepresentative);

public enum MatchingPassageStatus
{
    Success,
    Disabled,
    NotAvailable,
    Forbidden,
    NotFound,
    /// <summary>The document was re-indexed after the search; passages would mix revisions.</summary>
    Stale,
    InvalidRequest,
    Unavailable,
}

/// <param name="CandidateCount">Raw chunk candidates evaluated (not a passage count).</param>
/// <param name="DuplicateCount">Candidates removed as duplicates of a better-ranked passage.</param>
/// <param name="BelowRelevanceCount">Hybrid candidates removed by the passage relevance policy.</param>
/// <param name="HasMoreCandidates">The candidate limit was reached; this does not prove more relevant passages exist.</param>
/// <param name="IsTruncated">The passage or response-size limit stopped the list early.</param>
public sealed record MatchingPassageResult(
    MatchingPassageStatus Status,
    string DocumentId,
    IReadOnlyList<MatchingPassage> Passages,
    int CandidateCount,
    int DuplicateCount,
    bool HasMoreCandidates,
    bool IsTruncated,
    bool RepresentativeFound,
    int BelowRelevanceCount = 0)
{
    public static MatchingPassageResult Fail(MatchingPassageStatus status, string documentId) =>
        new(status, documentId, [], 0, 0, false, false, false);

    public bool IsSuccess => Status == MatchingPassageStatus.Success;
    /// <summary>Distinct passages other than the result's representative passage.</summary>
    public IReadOnlyList<MatchingPassage> Additional => Passages.Where(p => !p.IsRepresentative).ToList();
}

/// <summary>Document-scoped chunk retrieval (implemented by the search engine integration).</summary>
public interface IDocumentPassageSearch
{
    /// <summary>
    /// Searches only chunks of <paramref name="documentId"/> with the context's query, mode, filters,
    /// embedder and semantic ratio. The keyword part searches passage body text only.
    /// </summary>
    Task<PassageCandidateBatch> SearchDocumentPassagesAsync(SearchContext context, string documentId, int limit, double? rankingScoreThreshold, CancellationToken cancellationToken);
}

public interface IMatchingPassageService
{
    bool IsEnabled { get; }
    /// <summary>Presentation hint (no I/O): whether a result may offer expansion. Authorization is still enforced per request.</summary>
    bool IsExpansionCandidate(SearchPageItem item, SearchContext? context);
    Task<MatchingPassageResult> GetPassagesAsync(SearchContext context, SearchPageItem item, CancellationToken cancellationToken = default);
}

/// <summary>
/// Removes duplicate passages conservatively, in relevance order (UX-7.4). Overlap is measured in
/// original source coordinates only, from verified line/row spans (rows only within the same worksheet).
/// Page or slide equality alone is never treated as duplication, and identical text at different
/// source locations is kept.
/// </summary>
public static class PassageDeduplicator
{
    public enum Reason { None, SameChunk, SourceOverlap, IdenticalContentAndLocation }

    /// <summary>
    /// Verified source coordinates of a candidate (each original line, or worksheet row of one sheet,
    /// that its text reproduces), or null. Only line spans recorded at indexing time count: a bare
    /// line or row range is a bounding range, and two pieces of one long split line share that range
    /// while holding different text, so ranges alone are never used as proof of duplication.
    /// </summary>
    public static HashSet<(string Space, int Position)>? Coordinates(PassageCandidate candidate)
    {
        DocumentSourceLocation? loc = candidate.Location?.Validate();
        if (loc == null) return null;
        string? space = loc.Kind switch
        {
            SourceLocationKind.TextLineRange => "lines",
            SourceLocationKind.SpreadsheetRange when loc.StartRow != null => "sheet:" + loc.SheetName,
            _ => null,
        };
        if (space == null) return null;

        int contentLines = candidate.Content.AsSpan().Count('\n') + 1;
        if (SourceLineSpan.Unpack(candidate.SourceSpans, contentLines) is not { } spans) return null;
        HashSet<(string, int)> set = [];
        foreach (SourceLineSpan span in spans)
            for (int i = 0; i < span.LineCount; i++) set.Add((space, span.SourceStart + i));
        return set;
    }

    /// <summary>|A ∩ B| / min(|A|, |B|).</summary>
    public static double OverlapRatio(HashSet<(string, int)> a, HashSet<(string, int)> b)
    {
        if (a.Count == 0 || b.Count == 0) return 0.0;
        (HashSet<(string, int)> small, HashSet<(string, int)> large) = a.Count <= b.Count ? (a, b) : (b, a);
        int shared = small.Count(large.Contains);
        return (double)shared / small.Count;
    }

    public static Reason DuplicateOf(PassageCandidate candidate, PassageCandidate kept, double overlapThreshold,
        HashSet<(string, int)>? candidateCoordinates, HashSet<(string, int)>? keptCoordinates)
    {
        if (candidate.ChunkId == kept.ChunkId) return Reason.SameChunk;
        if (candidateCoordinates != null && keptCoordinates != null && OverlapRatio(candidateCoordinates, keptCoordinates) >= overlapThreshold)
            return Reason.SourceOverlap;
        // Fallback for records without comparable coordinates: the same text at the same recorded location.
        if (candidate.Content == kept.Content && Equals(candidate.Location?.Validate(), kept.Location?.Validate()))
            return Reason.IdenticalContentAndLocation;
        return Reason.None;
    }

    /// <summary>Greedy selection in relevance order; returns kept candidates and the number removed.</summary>
    public static (List<PassageCandidate> Kept, int Removed) Select(IReadOnlyList<PassageCandidate> ranked, double overlapThreshold)
    {
        List<(PassageCandidate Candidate, HashSet<(string, int)>? Coordinates)> kept = [];
        int removed = 0;
        foreach (PassageCandidate candidate in ranked)
        {
            HashSet<(string, int)>? coordinates = Coordinates(candidate);
            if (kept.Any(k => DuplicateOf(candidate, k.Candidate, overlapThreshold, coordinates, k.Coordinates) != Reason.None))
            {
                removed++;
                continue;
            }
            kept.Add((candidate, coordinates));
        }
        return (kept.Select(k => k.Candidate).ToList(), removed);
    }
}

/// <summary>Display orders for matching passages; neither runs another search.</summary>
public static class MatchingPassageOrder
{
    /// <summary>Document-scoped engine ranking; ties fall back to source order.</summary>
    public static IReadOnlyList<MatchingPassage> ByRelevance(IEnumerable<MatchingPassage> passages) =>
        passages.OrderBy(p => p.RelevanceRank).ThenBy(p => p.SourceOrder).ThenBy(p => p.ChunkId, StringComparer.Ordinal).ToList();

    /// <summary>
    /// Original source order: the extraction order of the passages (physical pages, presentation
    /// slides, workbook sheets and rows, and source lines are extracted in order), compared
    /// numerically — never by localized display strings. Ties fall back to relevance.
    /// </summary>
    public static IReadOnlyList<MatchingPassage> BySource(IEnumerable<MatchingPassage> passages) =>
        passages.OrderBy(p => p.SourceOrder).ThenBy(p => p.RelevanceRank).ThenBy(p => p.ChunkId, StringComparer.Ordinal).ToList();
}
