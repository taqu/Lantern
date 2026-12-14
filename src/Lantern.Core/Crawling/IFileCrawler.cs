using Lantern.Core.Jobs;

namespace Lantern.Core.Crawling;

public interface IFileCrawler
{
    Task<FileCrawlResult> CrawlAsync(FileCrawlerConfiguration configuration, CancellationToken cancellationToken = default);
    Task<FileCrawlResult> CrawlAsync(FileCrawlerConfiguration configuration, CancellationToken cancellationToken,
        Func<JobProgress, CancellationToken, Task> reportProgress) => CrawlAsync(configuration, cancellationToken);
}
