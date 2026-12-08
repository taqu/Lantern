using Lantern.Core.DocumentAccess;

namespace Lantern.Core.Search;

public sealed record SimilarDocumentResult(
    string DocumentId,
    string RepresentativeChunkId,
    string Title,
    string? Category,
    IReadOnlyList<SnippetSegment> Snippet,
    DocumentSourceLocation? SourceLocation,
    int Rank,
    double? NativeSimilarityScore,
    int? MatchedSourceCount,
    DocumentAccessInfo? DocumentAccess = null
);

public enum SimilarDocumentStatus
{
    Success,
    Disabled,
    NotAvailable,
    Forbidden,
    NotFound,
    InvalidRequest,
    Unavailable,
}

public sealed record SimilarDocumentResponse(
    SimilarDocumentStatus Status,
    string SourceDocumentId,
    string SourceChunkId,
    SimilarityScope EffectiveScope,
    IReadOnlyList<SimilarDocumentResult> Results,
    bool IsTruncated
)
{
    public static SimilarDocumentResponse Fail(SimilarDocumentStatus status, string documentId, string chunkId) =>
        new(status, documentId, chunkId, SimilarityScope.Passage, [], false);

    public bool IsSuccess => Status == SimilarDocumentStatus.Success;
}

public interface ISimilarDocumentService
{
    bool IsEnabled { get; }
    bool IsAvailable(SearchPageItem item, SearchContext? context);
    Task<SimilarDocumentResponse> GetSimilarAsync(
        string documentId,
        string chunkId,
        SimilarityScope scope,
        string? categoryId,
        CancellationToken cancellationToken = default);
}
