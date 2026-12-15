namespace Lantern.Core.Search;

public interface IChunkIndexingService
{
    bool CanVerifyCrawlChunks => false;
    Task<bool> VerifyCrawlChunksAsync(string documentId, IReadOnlyList<SearchChunk> chunks, CancellationToken cancellationToken) =>
        Task.FromResult(true);
    Task EnsureIndexAsync(CancellationToken cancellationToken = default);
    Task UpsertChunksAsync(IEnumerable<SearchChunk> chunks, CancellationToken cancellationToken = default);
    Task DeleteChunksByDocumentAsync(string documentId, CancellationToken cancellationToken = default);
    Task DeleteChunksByDocumentAsync(string documentId, Func<int, Task> observe, CancellationToken cancellationToken) =>
        DeleteChunksByDocumentAsync(documentId, cancellationToken);
    // Returns the Meilisearch task UID of the submitted chunk upsert, or null when hybrid
    // search is disabled or the document has no chunks. The UID should be tracked for
    // reconciliation because the chunk task calls the REST embedder and can fail independently.
    Task<int?> ReplaceDocumentChunksAsync(string documentId, IEnumerable<SearchChunk> newChunks, CancellationToken cancellationToken = default);
    Task<int?> ReplaceDocumentChunksAsync(string documentId, IEnumerable<SearchChunk> newChunks,
        Func<int, Task> observeRemoval, CancellationToken cancellationToken) =>
        ReplaceDocumentChunksAsync(documentId, newChunks, cancellationToken);
    Task<int?> ReplaceDocumentChunksAsync(string documentId, IEnumerable<SearchChunk> newChunks,
        Func<int, Task> observeRemoval, Func<int, Task> observePartialUpsert, CancellationToken cancellationToken) =>
        ReplaceDocumentChunksAsync(documentId, newChunks, observeRemoval, cancellationToken);
    Task<int?> ReplaceCrawlChunksAsync(string documentId, IReadOnlyList<SearchChunk> chunks,
        Func<int, Task> observeRemoval, Func<int, Task> observePartialUpsert, CancellationToken cancellationToken) =>
        ReplaceDocumentChunksAsync(documentId, chunks, observeRemoval, observePartialUpsert, cancellationToken);
    Task DeleteChunkAsync(string chunkId, CancellationToken cancellationToken = default);
}
