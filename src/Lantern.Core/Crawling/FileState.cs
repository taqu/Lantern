namespace Lantern.Core.Crawling;

public sealed class FileState
{
    public long Id { get; set; }
    public Guid CrawlerId { get; set; }
    public string DocumentId { get; set; } = "";
    public string CanonicalPath { get; set; } = "";
    public long FileSize { get; set; }
    public DateTimeOffset LastWriteTimeUtc { get; set; }
    public Guid LastSeenScanId { get; set; }
    public DateTimeOffset? LastIndexedAt { get; set; }
    public CrawlSyncStatus SyncStatus { get; set; }
    public string? LastError { get; set; }
    // Meilisearch task UID for the pending document upsert. Set while SyncStatus == IndexingPending.
    public int? PendingMeilisearchTaskUid { get; set; }
    public Guid? IndexingJobId { get; set; }
    public string? IndexingStage { get; set; }
    public DateTimeOffset? IndexingTaskSubmittedAt { get; set; }
    // Source location schema version of the indexed passages (0 = written before UX-6).
    public int SourceLocationVersion { get; set; }
}
