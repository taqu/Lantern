using Lantern.Core.Administration;
using Lantern.Core.Crawling;
using Lantern.Core.Search;
using Lantern.Crawling.Jobs;
using Lantern.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Lantern.Web.Administration;

/// <summary>Indexed sources of a crawler, how many predate the current source location schema, and how many are already marked for refresh.</summary>
public sealed record SourceLocationRefreshScope(int IndexedSources, int OutdatedSources, int MarkedForRefresh);

public sealed record SourceLocationRefreshResult(int MarkedSources, JobSubmissionResult Job);

public sealed record CrawlerWithProfile(CrawlerDefinition Definition, FileCrawlerProfile? Profile, WebCrawlerProfile? WebProfile);

public sealed class CrawlerManagementService(
    IDbContextFactory<LanternDbContext> factory,
    CrawlerJobService jobService)
{
    public async Task<List<CrawlerWithProfile>> GetAllAsync(CancellationToken ct = default)
    {
        await using LanternDbContext db = await factory.CreateDbContextAsync(ct);
        List<CrawlerDefinition> definitions = await db.CrawlerDefinitions.AsNoTracking().OrderBy(c => c.Name).ToListAsync(ct);
        List<FileCrawlerProfileRecord> fileRecords = await db.FileCrawlerProfiles.AsNoTracking().ToListAsync(ct);
        List<WebCrawlerProfileRecord> webRecords = await db.WebCrawlerProfiles.AsNoTracking().ToListAsync(ct);
        Dictionary<Guid, FileCrawlerProfileRecord> fileProfileMap = fileRecords.ToDictionary(p => p.CrawlerId);
        Dictionary<Guid, WebCrawlerProfileRecord> webProfileMap = webRecords.ToDictionary(p => p.CrawlerId);
        return definitions.Select(d => new CrawlerWithProfile(
            d,
            fileProfileMap.TryGetValue(d.Id, out FileCrawlerProfileRecord? fp) ? fp.ToDomain() : null,
            webProfileMap.TryGetValue(d.Id, out WebCrawlerProfileRecord? wp) ? wp.ToDomain() : null))
            .ToList();
    }

    public async Task<CrawlerWithProfile?> GetAsync(Guid id, CancellationToken ct = default)
    {
        await using LanternDbContext db = await factory.CreateDbContextAsync(ct);
        CrawlerDefinition? definition = await db.CrawlerDefinitions.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct);
        if (definition == null) return null;
        FileCrawlerProfileRecord? fileRecord = await db.FileCrawlerProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.CrawlerId == id, ct);
        WebCrawlerProfileRecord? webRecord = await db.WebCrawlerProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.CrawlerId == id, ct);
        return new CrawlerWithProfile(definition, fileRecord?.ToDomain(), webRecord?.ToDomain());
    }

    public async Task<WebCrawlerProfile?> GetWebProfileAsync(Guid id, CancellationToken ct = default)
    {
        await using LanternDbContext db = await factory.CreateDbContextAsync(ct);
        WebCrawlerProfileRecord? record = await db.WebCrawlerProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.CrawlerId == id, ct);
        return record?.ToDomain();
    }

    public async Task<Guid> CreateAsync(string name, bool enabled, FileCrawlerProfile profile, CancellationToken ct = default)
    {
        await using LanternDbContext db = await factory.CreateDbContextAsync(ct);
        CrawlerDefinition definition = new CrawlerDefinition { Name = name, CrawlerType = "file", Enabled = enabled };
        profile.CrawlerId = definition.Id;
        db.CrawlerDefinitions.Add(definition);
        db.FileCrawlerProfiles.Add(FileCrawlerProfileRecord.FromDomain(profile));
        await db.SaveChangesAsync(ct);
        return definition.Id;
    }

    public async Task<Guid> CreateWebAsync(string name, bool enabled, WebCrawlerProfile profile, CancellationToken ct = default)
    {
        await using LanternDbContext db = await factory.CreateDbContextAsync(ct);
        CrawlerDefinition definition = new CrawlerDefinition { Name = name, CrawlerType = "web", Enabled = enabled };
        profile.CrawlerId = definition.Id;
        db.CrawlerDefinitions.Add(definition);
        db.WebCrawlerProfiles.Add(WebCrawlerProfileRecord.FromDomain(profile));
        await db.SaveChangesAsync(ct);
        return definition.Id;
    }

    public async Task UpdateAsync(Guid id, string name, bool enabled, FileCrawlerProfile profile, CancellationToken ct = default)
    {
        await using LanternDbContext db = await factory.CreateDbContextAsync(ct);
        CrawlerDefinition definition = await db.CrawlerDefinitions.FirstAsync(c => c.Id == id, ct);
        definition.Name = name;
        definition.Enabled = enabled;
        definition.UpdatedAt = DateTimeOffset.UtcNow;
        FileCrawlerProfileRecord? existing = await db.FileCrawlerProfiles.FirstOrDefaultAsync(p => p.CrawlerId == id, ct);
        if (existing != null)
        {
            existing.RootPath = profile.RootPath;
            existing.Recursive = profile.Recursive;
            existing.UseAllSupportedFormats = profile.UseAllSupportedFormats;
            existing.IncludedExtensions = profile.IncludedExtensions.Count > 0 ? string.Join(",", profile.IncludedExtensions) : null;
            existing.ExcludedDirectories = profile.ExcludedDirectories.Count > 0 ? string.Join(",", profile.ExcludedDirectories) : null;
            existing.MaxFileSizeMB = profile.MaxFileSizeMB;
            existing.MaxConcurrentFiles = profile.MaxConcurrentFiles;
            existing.AllowDocumentAccess = profile.AllowDocumentAccess;
            existing.AllowDesktopAccess = profile.AllowDesktopAccess;
        }
        else
        {
            profile.CrawlerId = id;
            db.FileCrawlerProfiles.Add(FileCrawlerProfileRecord.FromDomain(profile));
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task UpdateWebAsync(Guid id, string name, bool enabled, WebCrawlerProfile profile, CancellationToken ct = default)
    {
        await using LanternDbContext db = await factory.CreateDbContextAsync(ct);
        CrawlerDefinition definition = await db.CrawlerDefinitions.FirstAsync(c => c.Id == id, ct);
        definition.Name = name;
        definition.Enabled = enabled;
        definition.UpdatedAt = DateTimeOffset.UtcNow;
        WebCrawlerProfileRecord? existing = await db.WebCrawlerProfiles.FirstOrDefaultAsync(p => p.CrawlerId == id, ct);
        if (existing != null)
        {
            existing.StartUrls = WebCrawlerProfileRecord.FromDomain(profile).StartUrls;
            existing.AllowedHosts = WebCrawlerProfileRecord.FromDomain(profile).AllowedHosts;
            existing.AllowedPathPrefixes = WebCrawlerProfileRecord.FromDomain(profile).AllowedPathPrefixes;
            existing.ExcludeUrlPatterns = WebCrawlerProfileRecord.FromDomain(profile).ExcludeUrlPatterns;
            existing.MaximumDepth = profile.MaximumDepth;
            existing.MaximumPages = profile.MaximumPages;
            existing.RequestDelayMilliseconds = profile.RequestDelayMilliseconds;
            existing.MaximumConcurrentRequests = profile.MaximumConcurrentRequests;
            existing.MaximumResponseSizeMB = profile.MaximumResponseSizeMB;
            existing.FollowRedirects = profile.FollowRedirects;
            existing.RespectRobotsTxt = profile.RespectRobotsTxt;
            existing.IndexLinkedDocuments = profile.IndexLinkedDocuments;
        }
        else
        {
            profile.CrawlerId = id;
            db.WebCrawlerProfiles.Add(WebCrawlerProfileRecord.FromDomain(profile));
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task SetEnabledAsync(Guid id, bool enabled, CancellationToken ct = default)
    {
        await using LanternDbContext db = await factory.CreateDbContextAsync(ct);
        CrawlerDefinition definition = await db.CrawlerDefinitions.FirstAsync(c => c.Id == id, ct);
        definition.Enabled = enabled;
        definition.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    // Deletes the crawler definition and its profile and crawl state. Job history is preserved.
    // Existing Meilisearch rows are retained. Document search excludes unregistered crawler sources.
    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await using LanternDbContext db = await factory.CreateDbContextAsync(ct);
        await db.FileCrawlerProfiles.Where(p => p.CrawlerId == id).ExecuteDeleteAsync(ct);
        await db.WebCrawlerProfiles.Where(p => p.CrawlerId == id).ExecuteDeleteAsync(ct);
        await db.CrawledFileStates.Where(s => s.CrawlerId == id).ExecuteDeleteAsync(ct);
        await db.CrawledUrlStates.Where(s => s.CrawlerId == id).ExecuteDeleteAsync(ct);
        await db.CrawlerDefinitions.Where(c => c.Id == id).ExecuteDeleteAsync(ct);
        await jobService.DeleteScheduleAsync(id, ct);
    }

    // Submits a persistent manual job. Returns the submission result including the job ID.
    /// <summary>
    /// Estimates the scope of a source location refresh for one crawler: indexed sources whose
    /// passages were written before the current source location schema, versus all indexed sources.
    /// </summary>
    public async Task<SourceLocationRefreshScope> GetSourceLocationScopeAsync(Guid id, CancellationToken ct = default)
    {
        await using LanternDbContext db = await factory.CreateDbContextAsync(ct);
        int current = SourceLocationSchema.CurrentVersion;
        string indexed = nameof(CrawlSyncStatus.Indexed);
        int fileTotal = await db.CrawledFileStates.CountAsync(s => s.CrawlerId == id && s.SyncStatus == indexed, ct);
        int fileOutdated = await db.CrawledFileStates.CountAsync(s => s.CrawlerId == id && s.SyncStatus == indexed && s.SourceLocationVersion < current, ct);
        int urlTotal = await db.CrawledUrlStates.CountAsync(s => s.CrawlerId == id && s.SyncStatus == indexed, ct);
        int urlOutdated = await db.CrawledUrlStates.CountAsync(s => s.CrawlerId == id && s.SyncStatus == indexed && s.SourceLocationVersion < current, ct);
        int pending = await db.CrawledFileStates.CountAsync(s => s.CrawlerId == id && s.SyncStatus == nameof(CrawlSyncStatus.PendingRetry) && s.SourceLocationVersion < current, ct)
            + await db.CrawledUrlStates.CountAsync(s => s.CrawlerId == id && s.SyncStatus == nameof(CrawlSyncStatus.PendingRetry) && s.SourceLocationVersion < current, ct);
        return new SourceLocationRefreshScope(fileTotal + urlTotal, fileOutdated + urlOutdated, pending);
    }

    /// <summary>
    /// Controlled, crawler-scoped source location enrichment (UX-6). Marks only this crawler's indexed
    /// sources that predate the current source location schema for reprocessing and starts a normal
    /// crawl job, which re-extracts them from the original files (web pages are fetched again).
    /// Progress, cancellation, retry and failure reporting are those of the crawl job. The operation
    /// is idempotent: sources already at the current version are untouched, and sources not reached
    /// by an interrupted job stay marked and are processed by the next run. Index entries are
    /// upserted in place, so unchanged passages keep their embeddings. Original files are never modified.
    /// </summary>
    public async Task<SourceLocationRefreshResult> RefreshSourceLocationsAsync(Guid id, CancellationToken ct = default)
    {
        CrawlerWithProfile? item = await GetAsync(id, ct);
        if (item == null) return new SourceLocationRefreshResult(0, new JobSubmissionResult(JobSubmissionStatus.NotFound, null));
        if (!item.Definition.Enabled) return new SourceLocationRefreshResult(0, new JobSubmissionResult(JobSubmissionStatus.Disabled, null));
        // Do not mark sources while a job is running: the running job could not pick them up consistently.
        if (await jobService.HasActiveJobAsync(id, ct))
            return new SourceLocationRefreshResult(0, new JobSubmissionResult(JobSubmissionStatus.AlreadyActive, null));

        int current = SourceLocationSchema.CurrentVersion;
        string indexed = nameof(CrawlSyncStatus.Indexed);
        string retry = nameof(CrawlSyncStatus.PendingRetry);
        await using LanternDbContext db = await factory.CreateDbContextAsync(ct);
        int marked = item.Definition.CrawlerType == "web"
            ? await db.CrawledUrlStates
                .Where(s => s.CrawlerId == id && s.SyncStatus == indexed && s.SourceLocationVersion < current)
                // Clearing the validators makes the next fetch return a body even if the page is unchanged.
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.SyncStatus, retry).SetProperty(s => s.ETag, (string?)null).SetProperty(s => s.LastModified, (string?)null), ct)
            : await db.CrawledFileStates
                .Where(s => s.CrawlerId == id && s.SyncStatus == indexed && s.SourceLocationVersion < current)
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.SyncStatus, retry).SetProperty(s => s.PendingMeilisearchTaskUid, (int?)null), ct);

        JobSubmissionResult job = await TryStartAsync(id, ct);
        return new SourceLocationRefreshResult(marked, job);
    }

    public async Task<JobSubmissionResult> TryStartAsync(Guid id, CancellationToken ct = default)
    {
        CrawlerWithProfile? item = await GetAsync(id, ct);
        if (item == null) return new JobSubmissionResult(JobSubmissionStatus.NotFound, null);
        if (!item.Definition.Enabled) return new JobSubmissionResult(JobSubmissionStatus.Disabled, null);

        if (item.Definition.CrawlerType == "web")
        {
            if (item.WebProfile == null) return new JobSubmissionResult(JobSubmissionStatus.InvalidConfiguration, null);
            WebCrawlerConfiguration webConfig = item.WebProfile.ToConfiguration(item.Definition.Name);
            return await jobService.SubmitManualJobAsync(id, item.Definition.Name, webConfig, ct);
        }
        else
        {
            if (item.Profile == null) return new JobSubmissionResult(JobSubmissionStatus.InvalidConfiguration, null);
            FileCrawlerConfiguration config = item.Profile.ToConfiguration(item.Definition.Name);
            return await jobService.SubmitManualJobAsync(id, item.Definition.Name, config, ct);
        }
    }
}
