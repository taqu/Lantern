using Lantern.Core.Crawling;
using Lantern.Core.Search;
using Microsoft.Extensions.Logging;

namespace Lantern.Crawling.Files;

public sealed class DeletionReconciler(
    ICrawlStateRepository stateRepository,
    IDocumentIndexingService documentIndexing,
    IChunkIndexingService chunkIndexing,
    FileSynchronizationService syncService,
    ILogger<DeletionReconciler> logger)
{
    public async Task<(int Deleted, List<string> Errors, bool Unresolved)> ReconcileAsync(
        Guid crawlerId,
        Guid scanId,
        Guid? jobId,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<FileState> candidates = await stateRepository.GetNotSeenInScanAsync(crawlerId, scanId, cancellationToken);
        int deleted = 0;
        List<string> errors = new List<string>();
        bool unresolved = false;

        foreach (FileState candidate in candidates)
        {
            if (cancellationToken.IsCancellationRequested) break;
            try
            {
                candidate.IndexingJobId = jobId;
                if (candidate.PendingMeilisearchTaskUid is not null)
                {
                    if (candidate.SyncStatus == CrawlSyncStatus.WaitingForEmbeddingReadiness)
                        candidate.IndexingStage = FileIndexingStage.Parent;
                    candidate.SyncStatus = CrawlSyncStatus.IndexingPending;
                    await stateRepository.SaveAsync(candidate, cancellationToken);
                    await syncService.ObserveAsync(candidate, cancellationToken);
                }
                if (candidate.SyncStatus != CrawlSyncStatus.Deleting)
                    await chunkIndexing.DeleteChunksByDocumentAsync(candidate.DocumentId,
                        uid => syncService.TrackAndObserveAsync(candidate, uid, FileIndexingStage.DeletePassages, cancellationToken),
                        cancellationToken);
                if (candidate.SyncStatus != CrawlSyncStatus.Deleting || candidate.IndexingStage != FileIndexingStage.DeleteParent)
                    await documentIndexing.DeleteAsync(candidate.DocumentId,
                        uid => syncService.TrackAndObserveAsync(candidate, uid, FileIndexingStage.DeleteParent, cancellationToken),
                        cancellationToken);
                await stateRepository.DeleteAsync(candidate.Id, cancellationToken);
                deleted++;
                logger.LogInformation("Reconciled deleted document {DocumentId} ({Path})", candidate.DocumentId, candidate.CanonicalPath);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                unresolved |= ex is TimeoutException or HttpRequestException or OperationCanceledException;
                string reason = ex is IndexingTaskOutcomeUnknownException or IndexingTaskTerminalException ? ex.Message : ex.GetType().Name;
                string msg = $"deletion_failed: {candidate.DocumentId}. {reason}";
                errors.Add(msg);
                logger.LogWarning("Deletion failed for {DocumentId}: {Reason}", candidate.DocumentId, reason);
            }
        }

        return (deleted, errors, unresolved);
    }
}
