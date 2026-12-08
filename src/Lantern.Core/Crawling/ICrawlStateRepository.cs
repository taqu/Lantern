namespace Lantern.Core.Crawling;

public interface ICrawlStateRepository
{
    Task<FileState?> FindAsync(Guid crawlerId, string canonicalPath, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<FileState>> GetNotSeenInScanAsync(Guid crawlerId, Guid scanId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<FileState>> FindPendingIndexingAsync(int maxCount = 100, CancellationToken cancellationToken = default, long afterId = 0);
    Task RecordPendingIndexingObservationAsync(long id, int taskUid, string observation, CancellationToken cancellationToken = default);
    Task<bool> TryResolvePendingIndexingAsync(long id, int taskUid, string? error, CancellationToken cancellationToken = default, CrawlSyncStatus? resolvedStatus = null);
    Task<IReadOnlyList<FileState>> GetJobIndexingStatesAsync(Guid jobId, CancellationToken cancellationToken = default);
    Task SaveAsync(FileState state, CancellationToken cancellationToken = default);
    Task DeleteAsync(long id, CancellationToken cancellationToken = default);
}
