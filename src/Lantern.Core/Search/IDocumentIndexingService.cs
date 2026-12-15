namespace Lantern.Core.Search;

public interface IDocumentIndexingService
{
    Task EnsureIndexAsync(CancellationToken cancellationToken = default);
    Task UpsertAsync(SearchDocument document, CancellationToken cancellationToken = default);
    Task<bool> VerifyCrawlParentAsync(SearchDocument document, CancellationToken cancellationToken) => Task.FromResult(true);
    // Submits a document upsert and returns the Meilisearch task UID without waiting for completion.
    Task<int> SubmitUpsertAsync(SearchDocument document, CancellationToken cancellationToken = default);
    Task WaitAsync(int taskUid, string operation, CancellationToken cancellationToken = default);
    Task WaitForCrawlTaskAsync(int taskUid, string operation, bool? passageTask,
        Func<string, Task> observeStatus, CancellationToken cancellationToken) =>
        WaitAsync(taskUid, operation, cancellationToken);
    Task UpsertBatchAsync(IEnumerable<SearchDocument> documents, CancellationToken cancellationToken = default);
    Task DeleteAsync(string documentId, CancellationToken cancellationToken = default);
    Task DeleteAsync(string documentId, Func<int, Task> observe, CancellationToken cancellationToken) =>
        DeleteAsync(documentId, cancellationToken);
    Task DeleteBatchAsync(IEnumerable<string> documentIds, CancellationToken cancellationToken = default);
    Task RebuildAsync(IEnumerable<SearchDocument> documents, CancellationToken cancellationToken = default);
}
