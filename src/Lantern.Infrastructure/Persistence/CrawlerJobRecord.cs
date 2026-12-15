using Lantern.Core.Jobs;

namespace Lantern.Infrastructure.Persistence;

public sealed class CrawlerJobRecord
{
    public Guid Id { get; set; }
    public Guid CrawlerId { get; set; }
    public string CrawlerName { get; set; } = "";
    public string Trigger { get; set; } = "Manual";
    public string Status { get; set; } = "Pending";
    public DateTime CreatedAt { get; set; }
    public DateTime? ScheduledAt { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public int AttemptNumber { get; set; } = 1;
    public string? ConfigurationSnapshot { get; set; }
    public string? ErrorMessage { get; set; }
    public bool CancellationRequested { get; set; }
    public Guid? RetryOfJobId { get; set; }
    public long DiscoveredFiles { get; set; }
    public long ProcessedFiles { get; set; }
    public long IndexedFiles { get; set; }
    public long UnchangedFiles { get; set; }
    public long SkippedFiles { get; set; }
    public long FailedFiles { get; set; }
    public long CanceledFiles { get; set; }
    public long QueuedFiles { get; set; }
    public long ActiveFiles { get; set; }
    public long DeletedFiles { get; set; }

    public CrawlerJob ToDomain() => new()
    {
        Id = Id,
        CrawlerId = CrawlerId,
        CrawlerName = CrawlerName,
        Trigger = Enum.Parse<JobTrigger>(Trigger),
        Status = Enum.Parse<JobStatus>(Status),
        CreatedAt = new DateTimeOffset(CreatedAt, TimeSpan.Zero),
        ScheduledAt = ScheduledAt.HasValue ? new DateTimeOffset(ScheduledAt.Value, TimeSpan.Zero) : null,
        StartedAt = StartedAt.HasValue ? new DateTimeOffset(StartedAt.Value, TimeSpan.Zero) : null,
        FinishedAt = FinishedAt.HasValue ? new DateTimeOffset(FinishedAt.Value, TimeSpan.Zero) : null,
        AttemptNumber = AttemptNumber,
        ConfigurationSnapshot = ConfigurationSnapshot,
        ErrorMessage = ErrorMessage,
        CancellationRequested = CancellationRequested,
        RetryOfJobId = RetryOfJobId,
        Progress = new JobProgress
        {
            DiscoveredFiles = DiscoveredFiles,
            ProcessedFiles = ProcessedFiles,
            IndexedFiles = IndexedFiles,
            UnchangedFiles = UnchangedFiles,
            SkippedFiles = SkippedFiles,
            FailedFiles = FailedFiles,
            CanceledFiles = CanceledFiles,
            QueuedFiles = QueuedFiles,
            ActiveFiles = ActiveFiles,
            DeletedFiles = DeletedFiles
        }
    };

    public static CrawlerJobRecord FromDomain(CrawlerJob job) => new()
    {
        Id = job.Id,
        CrawlerId = job.CrawlerId,
        CrawlerName = job.CrawlerName,
        Trigger = job.Trigger.ToString(),
        Status = job.Status.ToString(),
        CreatedAt = job.CreatedAt.UtcDateTime,
        ScheduledAt = job.ScheduledAt?.UtcDateTime,
        StartedAt = job.StartedAt?.UtcDateTime,
        FinishedAt = job.FinishedAt?.UtcDateTime,
        AttemptNumber = job.AttemptNumber,
        ConfigurationSnapshot = job.ConfigurationSnapshot,
        ErrorMessage = job.ErrorMessage,
        CancellationRequested = job.CancellationRequested,
        RetryOfJobId = job.RetryOfJobId,
        DiscoveredFiles = job.Progress.DiscoveredFiles,
        ProcessedFiles = job.Progress.ProcessedFiles,
        IndexedFiles = job.Progress.IndexedFiles,
        UnchangedFiles = job.Progress.UnchangedFiles,
        SkippedFiles = job.Progress.SkippedFiles,
        FailedFiles = job.Progress.FailedFiles,
        CanceledFiles = job.Progress.CanceledFiles,
        QueuedFiles = job.Progress.QueuedFiles,
        ActiveFiles = job.Progress.ActiveFiles,
        DeletedFiles = job.Progress.DeletedFiles
    };
}
