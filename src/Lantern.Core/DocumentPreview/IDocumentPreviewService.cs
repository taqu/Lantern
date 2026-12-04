using Lantern.Core.Search;

namespace Lantern.Core.DocumentPreview;

public interface IDocumentPreviewService
{
    bool IsEnabled { get; }

    /// <summary>
    /// Cheap, I/O-free presentation hint: whether a search result may offer a Preview action.
    /// Uses only data already present on the search item. Backend authorization stays authoritative.
    /// </summary>
    bool IsPreviewCandidate(SearchPageItem item);

    Task<DocumentPreviewResult> GetPreviewAsync(DocumentPreviewRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// Read-only access to indexed passages by exact chunk identifier. Implementations must not
/// enumerate or search; callers derive identifiers only from an already-authorized document.
/// </summary>
public interface IDocumentContentStore
{
    /// <summary>False when no passage index exists (e.g. Hybrid Search is disabled).</summary>
    bool IsAvailable { get; }

    Task<SearchChunk?> GetChunkAsync(string chunkId, CancellationToken cancellationToken = default);
}
