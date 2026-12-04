using Lantern.Core.Administration;
using Lantern.Core.Crawling;
using Lantern.Core.Jobs;
using Lantern.Core.Search;
using Lantern.Crawling.Jobs;
using Lantern.Infrastructure.Persistence;
using Lantern.IntegrationTests.DocumentPreview;
using Lantern.Web.Administration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Lantern.IntegrationTests.SourceLocations;

/// <summary>
/// The administrator-controlled source location enrichment: crawler-scoped, only for passages written
/// before the current schema, idempotent, and run through the normal crawl job (UX-6.7).
/// </summary>
[Trait("Category", "Component")]
public sealed class SourceLocationRefreshTests : IAsyncLifetime
{
    // A long dispatcher interval keeps submitted jobs pending so the test observes the queued state.
    private readonly PreviewTestSite _site = new(new Dictionary<string, string?> { ["CrawlerJobs:DispatcherPollIntervalSeconds"] = "3600" });
    private CrawlerManagementService Management => _site.Services.GetRequiredService<CrawlerManagementService>();

    public async Task InitializeAsync()
    {
        await _site.SeedCrawlersAsync();
        await using LanternDbContext db = await _site.CreateDbAsync();
        (await db.CrawlerDefinitions.SingleAsync(c => c.Id == _site.AllowedCrawler)).Enabled = true;
        CrawledFileState State(Guid crawler, string name, string status, int version) => new()
        {
            CrawlerId = crawler,
            CanonicalPath = Path.Combine(_site.FilesRoot, name),
            DocumentId = name,
            FileSize = 1,
            LastWriteTimeUtc = DateTimeOffset.UtcNow,
            SyncStatus = status,
            SourceLocationVersion = version,
        };
        db.CrawledFileStates.AddRange(
            State(_site.AllowedCrawler, "legacy-1.pdf", "Indexed", 0),
            State(_site.AllowedCrawler, "legacy-2.pptx", "Indexed", 0),
            State(_site.AllowedCrawler, "current.xlsx", "Indexed", SourceLocationSchema.CurrentVersion),
            State(_site.AllowedCrawler, "failed.doc", "Failed", 0),
            State(_site.BlockedCrawler, "other-crawler.pdf", "Indexed", 0));
        await db.SaveChangesAsync();
    }

    public Task DisposeAsync() => _site.DisposeAsync().AsTask();

    private async Task<Dictionary<string, (string Status, int Version)>> StatesAsync()
    {
        await using LanternDbContext db = await _site.CreateDbAsync();
        return await db.CrawledFileStates.ToDictionaryAsync(s => s.DocumentId, s => (s.SyncStatus, s.SourceLocationVersion));
    }

    [Fact]
    public async Task ScopeIsReportedBeforeStartingAndRefreshTouchesOnlyOutdatedSourcesOfThatCrawler()
    {
        SourceLocationRefreshScope scope = await Management.GetSourceLocationScopeAsync(_site.AllowedCrawler);
        Assert.Equal(new SourceLocationRefreshScope(IndexedSources: 3, OutdatedSources: 2, MarkedForRefresh: 0), scope);

        SourceLocationRefreshResult result = await Management.RefreshSourceLocationsAsync(_site.AllowedCrawler);
        Assert.Equal(2, result.MarkedSources);
        Assert.Equal(JobSubmissionStatus.Submitted, result.Job.Status);

        Dictionary<string, (string Status, int Version)> states = await StatesAsync();
        Assert.Equal("PendingRetry", states["legacy-1.pdf"].Status);
        Assert.Equal("PendingRetry", states["legacy-2.pptx"].Status);
        Assert.Equal("Indexed", states["current.xlsx"].Status);         // already current: untouched
        Assert.Equal("Failed", states["failed.doc"].Status);            // failures keep their own retry path
        Assert.Equal("Indexed", states["other-crawler.pdf"].Status);    // other crawlers are never touched
        Assert.Equal(0, states["legacy-1.pdf"].Version);                // the version only changes after re-extraction

        Assert.Equal(new SourceLocationRefreshScope(1, 0, 2), await Management.GetSourceLocationScopeAsync(_site.AllowedCrawler));

        // While the refresh job is pending, a second request is rejected and changes nothing.
        SourceLocationRefreshResult again = await Management.RefreshSourceLocationsAsync(_site.AllowedCrawler);
        Assert.Equal(JobSubmissionStatus.AlreadyActive, again.Job.Status);
        Assert.Equal(0, again.MarkedSources);
    }

    [Fact]
    public async Task DisabledCrawlersAreNotRefreshed()
    {
        await using (LanternDbContext db = await _site.CreateDbAsync())
        {
            CrawlerDefinition crawler = await db.CrawlerDefinitions.SingleAsync(c => c.Id == _site.AllowedCrawler);
            crawler.Enabled = false;
            await db.SaveChangesAsync();
        }
        SourceLocationRefreshResult result = await Management.RefreshSourceLocationsAsync(_site.AllowedCrawler);
        Assert.Equal(JobSubmissionStatus.Disabled, result.Job.Status);
        Assert.Equal("Indexed", (await StatesAsync())["legacy-1.pdf"].Status);
    }
}
