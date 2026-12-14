using Lantern.Core.Crawling;
using Microsoft.EntityFrameworkCore;

namespace Lantern.Infrastructure.Persistence;

public sealed class CrawlStateRepository(IDbContextFactory<LanternDbContext> factory) : ICrawlStateRepository
{
    public async Task<FileState?> FindAsync(Guid crawlerId, string canonicalPath, CancellationToken cancellationToken = default)
    {
        await using LanternDbContext db = await factory.CreateDbContextAsync(cancellationToken);
        CrawledFileState? entity = await db.CrawledFileStates
            .Where(e => e.CrawlerId == crawlerId && e.CanonicalPath == canonicalPath)
            .FirstOrDefaultAsync(cancellationToken);
        return entity == null ? null : ToDto(entity);
    }

    public async Task<IReadOnlyList<FileState>> GetNotSeenInScanAsync(Guid crawlerId, Guid scanId, CancellationToken cancellationToken = default)
    {
        await using LanternDbContext db = await factory.CreateDbContextAsync(cancellationToken);
        List<CrawledFileState> entities = await db.CrawledFileStates
            .Where(e => e.CrawlerId == crawlerId && e.LastSeenScanId != scanId &&
                (e.SyncStatus == nameof(CrawlSyncStatus.Indexed) || e.LastIndexedAt != null || e.PendingMeilisearchTaskUid != null ||
                 e.SyncStatus == nameof(CrawlSyncStatus.ParentIndexed) || e.SyncStatus == nameof(CrawlSyncStatus.Deleting) ||
                 e.IndexingStage == FileIndexingStage.DeletePassages || e.IndexingStage == FileIndexingStage.DeleteParent))
            .ToListAsync(cancellationToken);
        return entities.ConvertAll(ToDto);
    }

    public async Task<IReadOnlyList<FileState>> FindPendingIndexingAsync(int maxCount = 100, CancellationToken cancellationToken = default, long afterId = 0)
    {
        await using LanternDbContext db = await factory.CreateDbContextAsync(cancellationToken);
        List<CrawledFileState> entities = await db.CrawledFileStates
            .Where(e => e.Id > afterId && e.SyncStatus == nameof(CrawlSyncStatus.IndexingPending) && e.PendingMeilisearchTaskUid != null)
            .Where(e => e.IndexingJobId == null || !db.CrawlerJobs.Any(job => job.Id == e.IndexingJobId &&
                (job.Status == "Running" || job.Status == "Pending")))
            .OrderBy(e => e.Id)
            .Take(maxCount)
            .ToListAsync(cancellationToken);
        return entities.ConvertAll(ToDto);
    }

    public async Task RecordPendingIndexingObservationAsync(long id, int taskUid, string observation, CancellationToken cancellationToken = default)
    {
        await using LanternDbContext db = await factory.CreateDbContextAsync(cancellationToken);
        await db.CrawledFileStates.Where(e => e.Id == id && e.PendingMeilisearchTaskUid == taskUid &&
            e.SyncStatus == nameof(CrawlSyncStatus.IndexingPending) && e.LastError != observation)
            .ExecuteUpdateAsync(setters => setters.SetProperty(e => e.LastError, observation), cancellationToken);
    }

    public async Task<IReadOnlyList<FileState>> GetJobIndexingStatesAsync(Guid jobId, CancellationToken cancellationToken = default)
    {
        await using LanternDbContext db = await factory.CreateDbContextAsync(cancellationToken);
        var rows = await db.CrawledFileStates.AsNoTracking().Where(e => e.IndexingJobId == jobId &&
            (e.SyncStatus == nameof(CrawlSyncStatus.IndexingPending) || e.SyncStatus == nameof(CrawlSyncStatus.ParentIndexed) ||
                e.SyncStatus == nameof(CrawlSyncStatus.Failed) || e.SyncStatus == nameof(CrawlSyncStatus.IndexingCanceled)))
            .OrderBy(e => e.Id)
            .ToListAsync(cancellationToken);
        return rows.ConvertAll(ToDto);
    }

    public async Task<bool> TryResolvePendingIndexingAsync(long id, int taskUid, string? error, CancellationToken cancellationToken = default, CrawlSyncStatus? resolvedStatus = null)
    {
        await using LanternDbContext db = await factory.CreateDbContextAsync(cancellationToken);
        string terminalStatus = (resolvedStatus ?? (error is null ? CrawlSyncStatus.Indexed : CrawlSyncStatus.Failed)).ToString();
        DateTimeOffset? confirmedAt = terminalStatus == nameof(CrawlSyncStatus.Indexed) ? DateTimeOffset.UtcNow : null;
        int updated = await db.CrawledFileStates
            .Where(e => e.Id == id && e.SyncStatus == nameof(CrawlSyncStatus.IndexingPending) && e.PendingMeilisearchTaskUid == taskUid)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(e => e.SyncStatus, terminalStatus)
                .SetProperty(e => e.PendingMeilisearchTaskUid, (int?)null)
                .SetProperty(e => e.LastIndexedAt, e => confirmedAt ?? e.LastIndexedAt)
                .SetProperty(e => e.LastError, error), cancellationToken);
        return updated == 1;
    }

    public async Task SaveAsync(FileState state, CancellationToken cancellationToken = default)
    {
        await using LanternDbContext db = await factory.CreateDbContextAsync(cancellationToken);
        if (state.Id == 0)
        {
            CrawledFileState? existing = await db.CrawledFileStates
                .Where(e => e.CrawlerId == state.CrawlerId && e.CanonicalPath == state.CanonicalPath)
                .FirstOrDefaultAsync(cancellationToken);
            if (existing != null)
            {
                ApplyToEntity(state, existing);
                await db.SaveChangesAsync(cancellationToken);
                state.Id = existing.Id;
                return;
            }
            CrawledFileState entity = ToEntity(state);
            db.CrawledFileStates.Add(entity);
            await db.SaveChangesAsync(cancellationToken);
            state.Id = entity.Id;
            return;
        }
        CrawledFileState? tracked = await db.CrawledFileStates.FindAsync([state.Id], cancellationToken);
        if (tracked == null) throw new InvalidOperationException($"CrawledFileState {state.Id} not found.");
        ApplyToEntity(state, tracked);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(long id, CancellationToken cancellationToken = default)
    {
        await using LanternDbContext db = await factory.CreateDbContextAsync(cancellationToken);
        await db.CrawledFileStates.Where(e => e.Id == id).ExecuteDeleteAsync(cancellationToken);
    }

    private static FileState ToDto(CrawledFileState e) => new()
    {
        Id = e.Id,
        CrawlerId = e.CrawlerId,
        DocumentId = e.DocumentId,
        CanonicalPath = e.CanonicalPath,
        FileSize = e.FileSize,
        LastWriteTimeUtc = e.LastWriteTimeUtc,
        LastSeenScanId = e.LastSeenScanId,
        LastIndexedAt = e.LastIndexedAt,
        SyncStatus = Enum.Parse<CrawlSyncStatus>(e.SyncStatus),
        LastError = e.LastError,
        SourceLocationVersion = e.SourceLocationVersion,
        PendingMeilisearchTaskUid = e.PendingMeilisearchTaskUid,
        IndexingJobId = e.IndexingJobId,
        IndexingStage = e.IndexingStage,
        IndexingTaskSubmittedAt = e.IndexingTaskSubmittedAt
    };

    private static CrawledFileState ToEntity(FileState s) => new()
    {
        CrawlerId = s.CrawlerId,
        DocumentId = s.DocumentId,
        CanonicalPath = s.CanonicalPath,
        FileSize = s.FileSize,
        LastWriteTimeUtc = s.LastWriteTimeUtc,
        LastSeenScanId = s.LastSeenScanId,
        LastIndexedAt = s.LastIndexedAt,
        SyncStatus = s.SyncStatus.ToString(),
        LastError = s.LastError,
        SourceLocationVersion = s.SourceLocationVersion,
        PendingMeilisearchTaskUid = s.PendingMeilisearchTaskUid,
        IndexingJobId = s.IndexingJobId,
        IndexingStage = s.IndexingStage,
        IndexingTaskSubmittedAt = s.IndexingTaskSubmittedAt
    };

    private static void ApplyToEntity(FileState s, CrawledFileState e)
    {
        e.DocumentId = s.DocumentId;
        e.FileSize = s.FileSize;
        e.LastWriteTimeUtc = s.LastWriteTimeUtc;
        e.LastSeenScanId = s.LastSeenScanId;
        e.LastIndexedAt = s.LastIndexedAt;
        e.SyncStatus = s.SyncStatus.ToString();
        e.LastError = s.LastError;
        e.SourceLocationVersion = s.SourceLocationVersion;
        e.PendingMeilisearchTaskUid = s.PendingMeilisearchTaskUid;
        e.IndexingJobId = s.IndexingJobId;
        e.IndexingStage = s.IndexingStage;
        e.IndexingTaskSubmittedAt = s.IndexingTaskSubmittedAt;
    }
}
