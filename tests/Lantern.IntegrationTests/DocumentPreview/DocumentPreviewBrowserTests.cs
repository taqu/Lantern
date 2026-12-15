using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Lantern.Core.Administration;
using Lantern.Core.Crawling;
using Lantern.Core.DocumentAccess;
using Lantern.Core.DocumentPreview;
using Lantern.Core.Extraction;
using Lantern.Core.Jobs;
using Lantern.Core.Search;
using Lantern.Crawling.Jobs;
using Lantern.Infrastructure.DocumentPreview;
using Lantern.Infrastructure.Persistence;
using Lantern.Infrastructure.Search;
using Lantern.Infrastructure.Secrets;
using Lantern.IntegrationTests.SourceLocations;
using Lantern.Web.Administration;
using Meilisearch;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Playwright;
using SkiaSharp;
using Xunit.Abstractions;

namespace Lantern.IntegrationTests.DocumentPreview;

[Trait("Feature", "UX5")]
[Collection(nameof(RealEmbeddingTests))]
public sealed class DocumentPreviewBrowserTests(ITestOutputHelper output)
{
    [Theory]
    [Trait("Category", "Browser")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CrawlCompletionAndRegisteredSourceAgreeWithSearch(bool replaceCrawler)
    {
        await using MeilisearchTestSession indexes = new();
        string documents = indexes.NewIndexUid("crawl-visibility");
        var configuration = new Dictionary<string, string?>
        {
            ["Meilisearch:Url"] = indexes.Settings.Endpoint.AbsoluteUri,
            ["Meilisearch:IndexName"] = documents,
            ["HybridSearch:Enabled"] = "false"
        };
        await using PreviewTestSite site = new(configuration, liveClient: indexes.Client);
        await site.SeedCrawlersAsync(enabled: true);
        const string file = "crawlercontinuity.txt";
        string path = site.PathOf(file);
        await File.WriteAllTextAsync(path, "continuitytoken marks the original indexed file.");
        var crawler = site.Services.GetRequiredService<IFileCrawler>();
        var state = site.Services.GetRequiredService<ICrawlStateRepository>();
        await using var scope = site.Services.CreateAsyncScope();
        var management = scope.ServiceProvider.GetRequiredService<CrawlerManagementService>();
        Assert.Equal(JobSubmissionStatus.Submitted, (await management.TryStartAsync(site.AllowedCrawler)).Status);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await AssertCrawlerJobAsync(site, site.AllowedCrawler, 1, deadline.Token);
        if (!replaceCrawler)
        {
            FileState persisted = Assert.IsType<FileState>(await state.FindAsync(site.AllowedCrawler, path));
            Assert.Equal(CrawlSyncStatus.Indexed, persisted.SyncStatus);
        }
        else
        {
            // Wait for the original writes so deleting the crawler reproduces a populated old index.
            await indexes.WaitForSuccessAsync(await indexes.Client.Index(documents).UpdateSettingsAsync(new Settings()));
            await management.DeleteAsync(site.AllowedCrawler);
            var factory = scope.ServiceProvider.GetRequiredService<Microsoft.EntityFrameworkCore.IDbContextFactory<LanternDbContext>>();
            await using LanternDbContext db = await factory.CreateDbContextAsync();
            var profile = await db.FileCrawlerProfiles.FindAsync(site.BlockedCrawler);
            profile!.RootPath = site.FilesRoot;
            await db.SaveChangesAsync();
            FileCrawlResult replacement = await crawler.CrawlAsync(new() { CrawlerId = site.BlockedCrawler, RootPath = site.FilesRoot });
            Assert.Equal(1, replacement.IndexedFiles);
            await indexes.WaitForSuccessAsync(await indexes.Client.Index(documents).UpdateSettingsAsync(new Settings()));
            Assert.Equal(2, (await indexes.Client.Index(documents).GetStatsAsync()).NumberOfDocuments);
        }

        var search = site.Services.GetRequiredService<ISearchService>();
        SearchPageResponse response = await search.SearchPageAsync("continuitytoken", 1);
        SearchPageItem result = Assert.Single(response.Items);
        Assert.Equal(1, response.TotalHits);
        Assert.Equal((replaceCrawler ? site.BlockedCrawler : site.AllowedCrawler).ToString(), result.SourceId);
    }

    [Fact]
    [Trait("Category", "Browser")]
    public async Task CrawlReportsFailedMeilisearchTaskAndKeepsTheKeywordDocument()
    {
        await using MeilisearchTestSession indexes = new();
        string documents = indexes.NewIndexUid("confirmed-documents");
        string passages = indexes.NewIndexUid("failed-passages");
        await indexes.WaitForSuccessAsync(await indexes.Client.CreateIndexAsync(passages, "id"));
        await indexes.WaitForSuccessAsync(await indexes.Client.Index(passages).UpdateSettingsAsync(new Settings
        {
            Embedders = new Dictionary<string, Embedder> { ["required-vector"] = new() { Source = EmbedderSource.UserProvided, Dimensions = 3 } }
        }));
        await using PreviewTestSite site = new(new Dictionary<string, string?>
        {
            ["Meilisearch:Url"] = indexes.Settings.Endpoint.AbsoluteUri,
            ["Meilisearch:IndexName"] = documents,
            ["HybridSearch:Enabled"] = "true",
            ["HybridSearch:ChunkIndexName"] = passages,
            ["HybridSearch:EmbedderName"] = "required-vector"
        }, liveClient: indexes.Client);
        await site.SeedCrawlersAsync(enabled: true);
        string path = site.PathOf("confirmed-keyword.txt");
        await File.WriteAllTextAsync(path, "keywordstillvisible is saved before a chunk task fails.");
        await using var scope = site.Services.CreateAsyncScope();
        var management = scope.ServiceProvider.GetRequiredService<CrawlerManagementService>();
        JobSubmissionResult submission = await management.TryStartAsync(site.AllowedCrawler);
        Assert.Equal(JobSubmissionStatus.Submitted, submission.Status);
        var jobs = site.Services.GetRequiredService<ICrawlerJobRepository>();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        CrawlerJob? job;
        do
        {
            await Task.Delay(200, deadline.Token);
            job = await jobs.GetJobAsync(submission.JobId!.Value, deadline.Token);
        } while (job is null || job.Status is JobStatus.Pending or JobStatus.Running);
        Assert.Equal(0, job.Progress.IndexedFiles);
        Assert.Equal(1, job.Progress.FailedFiles);
        Assert.Contains("index document passages", job.ErrorMessage);
        var tasks = await indexes.Client.GetTasksAsync(new Meilisearch.QueryParameters.TasksQuery { IndexUids = [passages], Limit = 10 });
        TaskResource failedTask = Assert.Single(tasks.Results, task => task.Status == TaskInfoStatus.Failed);
        Assert.NotNull(failedTask.Error);
        output.WriteLine($"Chunk task {failedTask.Uid}: {failedTask.Status}, {failedTask.Error.GetValueOrDefault("code")}.");
        SearchPageResponse result = await site.Services.GetRequiredService<ISearchService>().SearchPageAsync("keywordstillvisible", 1);
        Assert.Single(result.Items);
    }

    [Fact]
    [Trait("Category", "Browser")]
    public async Task PublishedCrawlerKeepsSlowMeilisearchTaskUntilItSucceeds()
    {
        await using MeilisearchTestSession indexes = new();
        string documents = indexes.NewIndexUid("slow-parent");
        string passages = indexes.NewIndexUid("slow-passages");
        const string user = "slow-indexing-admin";
        string password = Guid.NewGuid().ToString("N");
        var config = new Dictionary<string, string?>
        {
            ["Meilisearch:Url"] = indexes.Settings.Endpoint.AbsoluteUri,
            ["Meilisearch:IndexName"] = documents,
            ["Meilisearch:TaskTimeoutSeconds"] = "1",
            ["HybridSearch:Enabled"] = "true",
            ["HybridSearch:ChunkIndexName"] = passages,
            ["HybridSearch:EmbedderName"] = "slow-embedder",
            ["HybridSearch:RankingScoreThreshold"] = "0"
        };
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var releaseEmbedding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var embeddingRequest = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var embedBuilder = WebApplication.CreateSlimBuilder();
        embedBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        await using WebApplication embedder = embedBuilder.Build();
        embedder.MapPost("/embed", async (HttpContext context) =>
        {
            using JsonDocument request = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted);
            if (request.RootElement.GetProperty("text").GetString()!.Contains("slowfixture", StringComparison.Ordinal))
            {
                embeddingRequest.TrySetResult();
                await releaseEmbedding.Task.WaitAsync(context.RequestAborted);
            }
            float[] vector = new float[384];
            vector[0] = 1;
            return Results.Ok(new { embedding = vector });
        });
        await embedder.StartAsync(deadline.Token);
        await using PreviewTestSite site = new(config, liveClient: indexes.Client);
        bool published = Environment.GetEnvironmentVariable("LANTERN_PREVIEW_TEST_PACKAGE") is not null;
        if (published)
        {
            await site.Services.GetRequiredService<JobDispatcherService>().StopAsync(deadline.Token);
            await site.Services.GetRequiredService<CrawlerSchedulerService>().StopAsync(deadline.Token);
        }
        await site.SeedCrawlersAsync(enabled: true);
        await File.WriteAllTextAsync(site.PathOf("slowfixture.txt"), "slowfixture delays a real indexing task.", deadline.Token);
        await indexes.WaitForSuccessAsync(await indexes.Client.CreateIndexAsync(documents, "id"), deadline.Token);
        await indexes.WaitForSuccessAsync(await indexes.Client.CreateIndexAsync(passages, "id"), deadline.Token);
        await site.Services.GetRequiredService<EmbedderConfigurationService>()
            .ConfigureEmbedderAsync($"{embedder.Urls.Single()}/embed", deadline.Token);
        // Complete schema setup before shortening the observation window is exercised.
        await site.Services.GetRequiredService<IDocumentIndexingService>().EnsureIndexAsync(deadline.Token);
        await site.Services.GetRequiredService<IChunkIndexingService>().EnsureIndexAsync(deadline.Token);
        await site.Services.GetRequiredService<AdministratorAuthentication>().ProvisionAsync(user, password, deadline.Token);

        using Process? package = await StartPackageAsync(site, indexes, config);
        try
        {
            using IPlaywright playwright = await Playwright.CreateAsync();
            await using IBrowser browser = await playwright.Chromium.LaunchAsync(new() { Channel = "chromium" });
            IPage page = await browser.NewPageAsync(new() { BaseURL = config.GetValueOrDefault("Urls") ?? site.Client.BaseAddress!.AbsoluteUri });
            await page.GotoAsync("/account/login");
            await page.Locator("#username").FillAsync(user);
            await page.Locator("#password").FillAsync(password);
            await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/admin/?$"));
            await page.GotoAsync($"/admin/crawlers/{site.AllowedCrawler}", new() { WaitUntil = WaitUntilState.NetworkIdle });
            await page.GetByRole(AriaRole.Button, new() { Name = "Run Now" }).ClickAsync();
            await embeddingRequest.Task.WaitAsync(deadline.Token);
            var jobs = site.Services.GetRequiredService<ICrawlerJobRepository>();
            CrawlerJob job = Assert.IsType<CrawlerJob>(await jobs.GetActiveJobForCrawlerAsync(site.AllowedCrawler, deadline.Token));
            await page.GotoAsync($"/admin/jobs/{job.Id}");
            await Assertions.Expect(page.GetByText("Outcome unknown.", new() { Exact = false })).ToBeVisibleAsync(new() { Timeout = 10000 });
            var stateRepository = site.Services.GetRequiredService<ICrawlStateRepository>();
            FileState pending = Assert.Single(await stateRepository.GetJobIndexingStatesAsync(job.Id, deadline.Token));
            int uid = Assert.IsType<int>(pending.PendingMeilisearchTaskUid);
            Assert.Equal(TaskInfoStatus.Processing, (await indexes.Client.GetTaskAsync(uid, deadline.Token)).Status);
            Assert.Equal(0, (await jobs.GetJobAsync(job.Id, deadline.Token))!.Progress.FailedFiles);
            await Assertions.Expect(page.GetByText("Oldest pending task age", new() { Exact = false })).ToBeVisibleAsync();
            await CaptureAsync(page, "indexing-pending");
            releaseEmbedding.TrySetResult();
            await AssertCrawlerJobAsync(site, site.AllowedCrawler, 1, deadline.Token);
            Assert.Equal(TaskInfoStatus.Succeeded, (await indexes.Client.GetTaskAsync(uid, deadline.Token)).Status);
            Assert.Equal(1, (await indexes.Client.Index(passages).GetStatsAsync()).NumberOfDocuments);
            var tasks = await indexes.Client.GetTasksAsync(new Meilisearch.QueryParameters.TasksQuery { IndexUids = [passages] });
            Assert.Single(tasks.Results, task => task.Type.ToString().Equals("DocumentAdditionOrUpdate", StringComparison.OrdinalIgnoreCase));
            await SearchForFileAsync(page, "keyword", "slowfixture", "slowfixture.txt");
            await SearchForFileAsync(page, "hybrid", "slowfixture", "slowfixture.txt");
            output.WriteLine($"Task {uid} stayed Processing after the observation window and succeeded after the gate opened. The passage index received one upsert.");
        }
        finally
        {
            releaseEmbedding.TrySetResult();
            if (package is { HasExited: false })
            {
                package.Kill(entireProcessTree: true);
                await package.WaitForExitAsync();
            }
            await embedder.StopAsync();
        }
    }

    [Fact]
    [Trait("Category", "Browser")]
    public async Task CrawlerIndexedPowerPointCanBePreviewedWithoutFileDelivery()
    {
        await using MeilisearchTestSession indexes = new();
        string documents = indexes.NewIndexUid("preview-crawled");
        Dictionary<string, string?> configuration = new()
        {
            ["Meilisearch:Url"] = indexes.Settings.Endpoint.AbsoluteUri,
            ["Meilisearch:IndexName"] = documents,
            ["HybridSearch:Enabled"] = "false",
            ["DocumentAccess:AllowInlinePreview"] = "false",
            ["DocumentAccess:AllowDownload"] = "false"
        };
        await using PreviewTestSite site = new(configuration, liveClient: indexes.Client);
        await site.SeedCrawlersAsync();
        const string name = "preview-crawler-deck.ppt";
        File.Copy(Path.Combine(AppContext.BaseDirectory, "data", "テスト.ppt"), site.PathOf(name));
        var crawler = site.Services.GetRequiredService<IFileCrawler>();
        FileCrawlResult crawl = await crawler.CrawlAsync(new FileCrawlerConfiguration
        {
            CrawlerId = site.AllowedCrawler,
            RootPath = site.FilesRoot,
            IncludedExtensions = [".ppt"]
        });
        Assert.Equal(CrawlStatus.Completed, crawl.Status);
        Assert.Equal(1, crawl.IndexedFiles);
        await indexes.WaitForSuccessAsync(await indexes.Client.Index(documents).UpdateSettingsAsync(new Settings()));

        using Process? package = await StartPackageAsync(site, indexes, configuration);
        try
        {
            using IPlaywright playwright = await Playwright.CreateAsync();
            await using IBrowser browser = await playwright.Chromium.LaunchAsync(new() { Channel = "chromium" });
            IPage page = await browser.NewPageAsync(new() { BaseURL = configuration.GetValueOrDefault("Urls") ?? site.Client.BaseAddress!.AbsoluteUri });
            ILocator result = await SearchForFileAsync(page, "keyword", "preview-crawler-deck", name);
            await Assertions.Expect(result.GetByRole(AriaRole.Link, new() { Name = "Download file" })).ToHaveCountAsync(0);
            ILocator preview = result.Locator("button.preview-btn");
            await Assertions.Expect(preview).ToBeVisibleAsync();
            await preview.ClickAsync();
            await Assertions.Expect(page.Locator("#document-preview .preview-section").First).ToContainTextAsync("4567 Main Street");
            await CaptureAsync(page, "crawler-keyword-ppt-without-file-delivery");
        }
        finally
        {
            if (package is { HasExited: false })
            {
                package.Kill(entireProcessTree: true);
                await package.WaitForExitAsync();
            }
        }
    }

    [Fact]
    [Trait("Category", "Browser")]
    public Task ProductionCrawlerFilesOpenPreviews() => VerifyProductionCrawlerFilesOpenPreviewsAsync(hybrid: false);

    [Fact]
    [Trait("Category", "ExternalEmbedding")]
    [Trait("Category", "Embedding")]
    [Trait("Category", "HybridIndexing")]
    public Task HybridProductionCrawlerFilesOpenPreviews() => VerifyProductionCrawlerFilesOpenPreviewsAsync(hybrid: true);

    private async Task VerifyProductionCrawlerFilesOpenPreviewsAsync(bool hybrid)
    {
        await using MeilisearchTestSession indexes = new();
        string documents = indexes.NewIndexUid("crawler-docs");
        string passages = indexes.NewIndexUid("crawler-passages");
        Dictionary<string, string?> configuration = new()
        {
            ["Meilisearch:Url"] = indexes.Settings.Endpoint.AbsoluteUri,
            ["Meilisearch:IndexName"] = documents,
            ["HybridSearch:Enabled"] = hybrid.ToString(),
            ["HybridSearch:ChunkIndexName"] = passages,
            ["HybridSearch:EmbedderName"] = "preview-test",
            ["HybridSearch:RankingScoreThreshold"] = "0",
            ["DocumentAccess:AllowDownload"] = "false"
        };
        await using PreviewTestSite site = new(configuration, liveClient: indexes.Client);
        if (Environment.GetEnvironmentVariable("LANTERN_PREVIEW_TEST_PACKAGE") is not null)
        {
            // The packaged app owns the jobs in the shared test database.
            await site.Services.GetRequiredService<JobDispatcherService>().StopAsync(CancellationToken.None);
            await site.Services.GetRequiredService<CrawlerSchedulerService>().StopAsync(CancellationToken.None);
        }
        await site.SeedCrawlersAsync(enabled: true);
        string fixtureSources = Path.Combine(Path.GetDirectoryName(site.FilesRoot)!, "fixture-sources");
        SourceLocationFixtures.WriteAll(fixtureSources);
        foreach (string name in new[] { SourceLocationFixtures.PdfName, SourceLocationFixtures.DocxName,
            SourceLocationFixtures.OdtName, SourceLocationFixtures.OdsName, SourceLocationFixtures.TxtName, SourceLocationFixtures.HlslLfName })
            File.Copy(Path.Combine(fixtureSources, name), site.PathOf(name));
        string textPath = site.PathOf(SourceLocationFixtures.TxtName);
        await File.AppendAllTextAsync(textPath, string.Concat(Enumerable.Repeat(
            "\n\ncontinuityobsolete marks earlier content before the indexed document was changed.", 80)));
        await File.WriteAllBytesAsync(site.PathOf(SourceLocationFixtures.PptxName),
            SourceLocationFixtures.BuildPptx(3, slide => $"Slide {slide}", slide => $"indirectoverview{slide}", original: false));
        File.Copy(Path.Combine(AppContext.BaseDirectory, "data", "テスト.ppt"), site.PathOf("crawlerlegacy.ppt"));
        File.Copy(Path.Combine(AppContext.BaseDirectory, "data", "テスト.xls"), site.PathOf("crawlerlegacy.xls"));
        WritePreviewImage(site.PathOf("crawlerdiagram.png"));
        for (int i = 0; i < 9; i++)
            await File.WriteAllTextAsync(site.PathOf($"crawl-regression-{i}.txt"),
                $"Regression fixture {i}. Each file has a distinct passage for indexing verification.");
        await File.WriteAllTextAsync(Path.Combine(site.BlockedRoot, "crawlerblocked.txt"), "crawlerblocked content");
        string? actualPpt = hybrid ? null : Environment.GetEnvironmentVariable("LANTERN_UX5_ACTUAL_PPT");
        if (actualPpt != null)
            File.Copy(actualPpt, site.PathOf(Path.GetFileName(actualPpt)));

        using IHost? embedder = hybrid ? EmbeddingTestHost.Create() : null;
        using CancellationTokenSource deadline = new(TimeSpan.FromMinutes(3));
        await indexes.WaitForSuccessAsync(await indexes.Client.CreateIndexAsync(documents, "id"), deadline.Token);
        if (embedder != null)
        {
            await EmbeddingTestHost.StartAsync(embedder, deadline.Token);
            await indexes.WaitForSuccessAsync(await indexes.Client.CreateIndexAsync(passages, "id"), deadline.Token);
            var configurator = site.Services.GetRequiredService<EmbedderConfigurationService>();
            await configurator.ConfigureEmbedderAsync(EmbeddingTestHost.Endpoint.AbsoluteUri, deadline.Token);
            await configurator.VerifyConnectionAsync(deadline.Token);
        }
        const string user = "crawler-preview-admin";
        string password = Guid.NewGuid().ToString("N");
        await site.Services.GetRequiredService<AdministratorAuthentication>().ProvisionAsync(user, password, deadline.Token);
        using Process? package = await StartPackageAsync(site, indexes, configuration);
        try
        {
            using IPlaywright playwright = await Playwright.CreateAsync();
            await using IBrowser browser = await playwright.Chromium.LaunchAsync(new() { Channel = "chromium" });
            IPage page = await browser.NewPageAsync(new()
            {
                BaseURL = configuration.GetValueOrDefault("Urls") ?? site.Client.BaseAddress!.AbsoluteUri,
                ViewportSize = new ViewportSize { Width = 1440, Height = 960 }
            });
            await page.GotoAsync("/account/login");
            await page.Locator("#username").FillAsync(user);
            await page.Locator("#password").FillAsync(password);
            await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/admin/?$"));
            string mode = hybrid ? "hybrid" : "keyword";
            var parentIndex = indexes.Client.Index(documents);
            var chunkIndex = indexes.Client.Index(passages);
            Assert.Equal(0, (await parentIndex.GetStatsAsync()).NumberOfDocuments);
            if (hybrid)
                Assert.Equal(0, (await chunkIndex.GetStatsAsync()).NumberOfDocuments);
            int initialFiles = actualPpt is null ? 19 : 20;
            CrawlerJob initial = await RunCrawlerAsync(page, site, site.AllowedCrawler, initialFiles, deadline.Token);
            Assert.Equal(initialFiles, initial.Progress.ProcessedFiles);
            Assert.Equal(initialFiles, initial.Progress.DiscoveredFiles);
            Assert.Equal(initialFiles, initial.Progress.CompletedFiles);
            Assert.Equal(0, initial.Progress.SkippedFiles);
            Assert.Equal(initialFiles, (await parentIndex.GetStatsAsync()).NumberOfDocuments);
            for (int i = 0; i < 9; i++)
            {
                string path = site.PathOf($"crawl-regression-{i}.txt");
                string distinctId = DocumentIdentity.Generate("file", site.AllowedCrawler.ToString(), path);
                SearchDocument stored = await parentIndex.GetDocumentAsync<SearchDocument>(distinctId, cancellationToken: deadline.Token);
                Assert.Contains($"Regression fixture {i}.", stored.Content);
                if (hybrid)
                    Assert.Contains($"Regression fixture {i}.",
                        Assert.Single(await GetDocumentChunksAsync(chunkIndex, distinctId, deadline.Token)).Content);
            }
            long initialChunkCount = hybrid ? (await chunkIndex.GetStatsAsync()).NumberOfDocuments : 0;
            string id = DocumentIdentity.Generate("file", site.AllowedCrawler.ToString(), textPath);
            var original = await parentIndex.GetDocumentAsync<SearchDocument>(id, cancellationToken: deadline.Token);
            Assert.Contains("continuityobsolete", original.Content, StringComparison.Ordinal);
            await SearchForFileAsync(page, mode, "continuityobsolete", SourceLocationFixtures.TxtName);
            var oldChunks = hybrid ? await GetDocumentChunksAsync(chunkIndex, id, deadline.Token) : [];
            if (hybrid)
            {
                Assert.True(oldChunks.Count > 1);
                string deckId = DocumentIdentity.Generate("file", site.AllowedCrawler.ToString(), site.PathOf(SourceLocationFixtures.PptxName));
                var matches = await chunkIndex.SearchAsync<SearchChunk>("indirectoverview", new SearchQuery
                {
                    Filter = $"documentId = '{deckId}'"
                }, deadline.Token);
                Assert.True(matches.Hits.Count > 1);
                output.WriteLine($"Raw uncollapsed deck hits: {matches.Hits.Count}; rendered deck cards: 1.");
            }
            output.WriteLine($"{mode}: 0 → {initialFiles} parent rows and 0 → {initialChunkCount} chunk rows in {documents} / {passages}. Document {id}; chunks {string.Join(", ", oldChunks.Select(chunk => chunk.Id))}.");

            CrawlerJob repeated = await RunCrawlerAsync(page, site, site.AllowedCrawler, 0, deadline.Token);
            Assert.Equal(initialFiles, repeated.Progress.UnchangedFiles);
            Assert.Equal(initialFiles, repeated.Progress.CompletedFiles);
            Assert.Equal(0, repeated.Progress.ProcessedFiles);
            Assert.Equal(initialFiles, (await parentIndex.GetStatsAsync()).NumberOfDocuments);
            if (hybrid)
                Assert.Equal(initialChunkCount, (await chunkIndex.GetStatsAsync()).NumberOfDocuments);

            await File.WriteAllTextAsync(textPath, "Target paragraph textlinetoken. continuityupdated.");
            CrawlerJob updated = await RunCrawlerAsync(page, site, site.AllowedCrawler, 0, deadline.Token);
            Assert.Equal(1, updated.Progress.ProcessedFiles);
            SearchDocument replacement = await parentIndex.GetDocumentAsync<SearchDocument>(id, cancellationToken: deadline.Token);
            Assert.Equal(original.Id, replacement.Id);
            Assert.Contains("continuityupdated", replacement.Content, StringComparison.Ordinal);
            Assert.DoesNotContain("continuityobsolete", replacement.Content, StringComparison.Ordinal);
            if (hybrid)
            {
                var currentChunks = await GetDocumentChunksAsync(chunkIndex, id, deadline.Token);
                SearchChunk surviving = Assert.Single(currentChunks);
                Assert.Contains("continuityupdated", surviving.Content, StringComparison.Ordinal);
                Assert.Equal(oldChunks[0].Id, surviving.Id);
                Assert.Equal(initialChunkCount - oldChunks.Count + 1, (await chunkIndex.GetStatsAsync()).NumberOfDocuments);
            }
            await SearchForFileAsync(page, mode, "continuityupdated", SourceLocationFixtures.TxtName);
            // Use keyword evidence for obsolete text even when the semantic engine finds loosely related documents.
            await page.GotoAsync("/search?q=continuityobsolete&mode=keyword", new() { WaitUntil = WaitUntilState.NetworkIdle });
            await Assertions.Expect(page.Locator(".result-item")).ToHaveCountAsync(0);

            await File.WriteAllTextAsync(site.PathOf("crawlerincremental.txt"), "continuitynewtoken is the newly added searchable text.");
            await RunCrawlerAsync(page, site, site.AllowedCrawler, 1, deadline.Token);
            Assert.Equal(initialFiles + 1, (await parentIndex.GetStatsAsync()).NumberOfDocuments);
            await SearchForFileAsync(page, mode, "continuitynewtoken", "crawlerincremental.txt");
            await SearchForFileAsync(page, mode, "continuityupdated", SourceLocationFixtures.TxtName);
            await RunCrawlerAsync(page, site, site.BlockedCrawler, 1, deadline.Token);
            var taskList = await indexes.Client.GetTasksAsync(new Meilisearch.QueryParameters.TasksQuery
            {
                IndexUids = hybrid ? [documents, passages] : [documents],
                Limit = 100
            }, deadline.Token);
            Assert.All(taskList.Results, task => Assert.Equal(TaskInfoStatus.Succeeded, task.Status));
            int outstanding = 0;
            int peakOutstanding = 0;
            foreach (var point in taskList.Results
                .SelectMany(task => new[] { (At: (DateTimeOffset?)task.EnqueuedAt, Delta: 1), (At: (DateTimeOffset?)task.FinishedAt, Delta: -1) })
                .Where(point => point.At.HasValue)
                .OrderBy(point => point.At).ThenBy(point => point.Delta))
            {
                outstanding += point.Delta;
                peakOutstanding = Math.Max(peakOutstanding, outstanding);
            }
            output.WriteLine($"{mode}: initial job {initial.Duration?.TotalMilliseconds:F0}ms, unchanged {repeated.Duration?.TotalMilliseconds:F0}ms, modified {updated.Duration?.TotalMilliseconds:F0}ms. " +
                $"{taskList.Results.Count()} tasks including {taskList.Results.Count(task => task.Type.ToString().Contains("settings", StringComparison.OrdinalIgnoreCase))} settings updates, peak outstanding {peakOutstanding}, " +
                $"maximum queue delay {taskList.Results.Max(task => ((DateTimeOffset?)task.StartedAt - (DateTimeOffset?)task.EnqueuedAt)?.TotalMilliseconds):F0}ms, maximum processing {taskList.Results.Max(task => ((DateTimeOffset?)task.FinishedAt - (DateTimeOffset?)task.StartedAt)?.TotalMilliseconds):F0}ms.");
            output.WriteLine($"{mode}: final counts {(await parentIndex.GetStatsAsync()).NumberOfDocuments} parents, {(hybrid ? (await chunkIndex.GetStatsAsync()).NumberOfDocuments : 0)} chunks. Tasks {string.Join(", ", taskList.Results.Select(task => $"{task.Uid}:{task.Status}"))}.");

            await page.Context.ClearCookiesAsync();
            foreach ((string query, string file, string? expected, string evidence) in new[]
            {
                ("4567 Main Street", "crawlerlegacy.ppt", "4567 Main Street", "ppt"),
                ("indirectoverview2", SourceLocationFixtures.PptxName, "indirectoverview2", "pptx"),
                ("Lightprobe sampling", SourceLocationFixtures.PdfName, SourceLocationFixtures.PdfPage9Token, "pdf"),
                ("tabletoken", SourceLocationFixtures.DocxName, "tabletoken", "docx"),
                ("odtprobetoken", SourceLocationFixtures.OdtName, "odtprobetoken", "odt"),
                ("odsrowtoken", SourceLocationFixtures.OdsName, "odsrowtoken", "ods"),
                ("textlinetoken", SourceLocationFixtures.TxtName, "textlinetoken", "txt"),
                ("EvaluateLighting", SourceLocationFixtures.HlslLfName, "EvaluateLighting", "source"),
                ("crawlerdiagram", "crawlerdiagram.png", null, "png")
            })
            {
                ILocator result = await SearchForFileAsync(page, mode, query, file);
                await result.Locator("button.preview-btn").ClickAsync();
                ILocator panel = page.Locator("#document-preview");
                if (file.EndsWith(".png", StringComparison.Ordinal))
                {
                    await page.WaitForFunctionAsync("() => document.querySelector('img.preview-image')?.naturalWidth === 480");
                }
                else
                {
                    if (file.EndsWith(".pdf", StringComparison.Ordinal))
                    {
                        await Assertions.Expect(panel.Locator("iframe.preview-frame")).ToBeVisibleAsync();
                        await panel.GetByRole(AriaRole.Tab, new() { Name = "Extracted text" }).ClickAsync();
                    }
                    await Assertions.Expect(panel.Locator(".preview-section").First).ToBeVisibleAsync();
                    if (expected != null)
                        await Assertions.Expect(panel.Locator(".preview-body")).ToContainTextAsync(expected);
                    if (hybrid && file.EndsWith(".pptx", StringComparison.Ordinal))
                    {
                        await Assertions.Expect(result.Locator(".result-location")).ToContainTextAsync("Slide 2");
                        await Assertions.Expect(panel.Locator(".preview-body")).ToContainTextAsync("Slide 2");
                    }
                }
                await CaptureAsync(page, $"crawler-{mode}-{evidence}");
            }
            ILocator denied = await SearchForFileAsync(page, mode, "crawlerblocked", "crawlerblocked.txt");
            await Assertions.Expect(denied.Locator("button.preview-btn")).ToHaveCountAsync(0);
            await Assertions.Expect(denied.GetByText("Preview requires crawler access")).ToBeVisibleAsync();
            if (actualPpt != null)
            {
                string file = Path.GetFileName(actualPpt);
                ILocator result = await SearchForFileAsync(page, mode, Path.GetFileNameWithoutExtension(file), file);
                await result.Locator("button.preview-btn").ClickAsync();
                await Assertions.Expect(page.Locator("#document-preview .preview-section").First).ToBeVisibleAsync();
                // Only capture the user's document when an explicit screenshot path is provided.
                if (Environment.GetEnvironmentVariable("LANTERN_UX5_CAPTURE_ACTUAL_PPT") == "1")
                    await CaptureAsync(page, $"crawler-{mode}-actual-ppt");
            }
        }
        finally
        {
            if (package is { HasExited: false })
            {
                package.Kill(entireProcessTree: true);
                await package.WaitForExitAsync();
            }
        }
    }

    private static async Task<IReadOnlyList<SearchChunk>> GetDocumentChunksAsync(Meilisearch.Index index, string id, CancellationToken ct)
    {
        var result = await index.GetDocumentsAsync<SearchChunk>(new Meilisearch.QueryParameters.DocumentsQuery
        {
            Filter = $"documentId = '{id}'",
            Limit = 100,
        }, ct);
        return result.Results.OrderBy(chunk => chunk.ChunkIndex).ToArray();
    }

    private static async Task<CrawlerJob> RunCrawlerAsync(IPage page, PreviewTestSite site, Guid crawlerId, int files, CancellationToken ct)
    {
        var jobs = site.Services.GetRequiredService<ICrawlerJobRepository>();
        var (previous, _) = await jobs.GetJobsPagedAsync(1, 1, crawlerId, ct: ct);
        await page.GotoAsync($"/admin/crawlers/{crawlerId}", new() { WaitUntil = WaitUntilState.NetworkIdle });
        await page.GetByRole(AriaRole.Button, new() { Name = "Run Now" }).ClickAsync();
        return await AssertCrawlerJobAsync(site, crawlerId, files, ct, previous.SingleOrDefault()?.Id);
    }

    private static async Task<CrawlerJob> AssertCrawlerJobAsync(PreviewTestSite site, Guid crawlerId, int files, CancellationToken ct, Guid? previousId = null)
    {
        var jobs = site.Services.GetRequiredService<ICrawlerJobRepository>();
        while (true)
        {
            var (items, _) = await jobs.GetJobsPagedAsync(1, 1, crawlerId, ct: ct);
            CrawlerJob? job = items.SingleOrDefault();
            if (job is not null && job.Id != previousId && job.Status is not (JobStatus.Pending or JobStatus.Running))
            {
                Assert.True(job.Status == JobStatus.Completed && job.Progress.FailedFiles == 0, job.ErrorMessage);
                Assert.Equal(files, job.Progress.IndexedFiles);
                return job;
            }
            await Task.Delay(200, ct);
        }
    }

    private static async Task<ILocator> SearchForFileAsync(IPage page, string mode, string query, string file)
    {
        await page.GotoAsync($"/search?q={Uri.EscapeDataString(query)}&mode={mode}",
            new() { WaitUntil = WaitUntilState.NetworkIdle, Timeout = 45000 });
        ILocator result = page.Locator(".result-item").Filter(new() { HasText = file });
        await Assertions.Expect(result).ToHaveCountAsync(1);
        return result;
    }

    [Fact]
    [Trait("Category", "Browser")]
    public async Task ExistingIndexSupportsPreviewWithLegacyMetadata()
    {
        await using MeilisearchTestSession indexes = new();
        string documents = indexes.NewIndexUid("legacy-preview-docs");
        await indexes.WaitForSuccessAsync(await indexes.Client.CreateIndexAsync(documents, "id"));
        Dictionary<string, string?> configuration = new()
        {
            ["Meilisearch:Url"] = indexes.Settings.Endpoint.AbsoluteUri,
            ["Meilisearch:IndexName"] = documents,
            ["HybridSearch:Enabled"] = "false",
            ["DocumentPreview:AllowExtractedTextPreview"] = "false"
        };
        await using PreviewTestSite site = new(configuration, liveClient: indexes.Client);
        await site.SeedCrawlersAsync();
        const string name = "existingpreview.pdf";
        string id = await site.AddFileAsync(name, SourceLocationFixtures.BuildPdf());
        // The historical row has a canonical ID and source grant, but no MIME type or extension.
        await indexes.WaitForSuccessAsync(await indexes.Client.Index(documents).AddDocumentsAsync(new[]
        {
            new
            {
                id,
                title = "existingpreview",
                sourceId = site.AllowedCrawler.ToString(),
                sourceType = "file",
                path = site.PathOf(name),
                content = "Text in the existing index"
            }
        }, "id"));

        using Process? package = await StartPackageAsync(site, indexes, configuration);
        try
        {
            using IPlaywright playwright = await Playwright.CreateAsync();
            await using IBrowser browser = await playwright.Chromium.LaunchAsync(new() { Channel = "chromium" });
            IPage page = await browser.NewPageAsync(new() { BaseURL = configuration.GetValueOrDefault("Urls") ?? site.Client.BaseAddress!.AbsoluteUri });
            ILocator result = await SearchForFileAsync(page, "keyword", "existingpreview", name);
            await result.Locator("button.preview-btn").ClickAsync();
            await Assertions.Expect(page.Locator("#document-preview iframe.preview-frame")).ToBeVisibleAsync();
        }
        finally
        {
            if (package is { HasExited: false })
            {
                package.Kill(entireProcessTree: true);
                await package.WaitForExitAsync();
            }
        }
    }

    [Fact]
    [Trait("Category", "Browser")]
    public Task SearchResultsOpenAuthorizedPreviews() => VerifySearchResultsOpenAuthorizedPreviewsAsync(hybrid: false);

    [Fact]
    [Trait("Category", "ExternalEmbedding")]
    [Trait("Category", "Embedding")]
    [Trait("Category", "HybridIndexing")]
    public Task HybridSearchResultsOpenAuthorizedPreviews() => VerifySearchResultsOpenAuthorizedPreviewsAsync(hybrid: true);

    private async Task VerifySearchResultsOpenAuthorizedPreviewsAsync(bool hybrid)
    {
        await using MeilisearchTestSession indexes = new();
        string documents = indexes.NewIndexUid("preview-docs");
        string passages = indexes.NewIndexUid("preview-passages");
        HybridSearchOptions hybridOptions = new()
        {
            Enabled = hybrid,
            ChunkIndexName = passages,
            EmbedderName = "preview-test",
            RankingScoreThreshold = 0,
        };
        Dictionary<string, string?> configuration = new()
        {
            ["Meilisearch:Url"] = indexes.Settings.Endpoint.AbsoluteUri,
            ["Meilisearch:IndexName"] = documents,
            ["HybridSearch:Enabled"] = hybrid.ToString(),
            ["HybridSearch:ChunkIndexName"] = passages,
            ["HybridSearch:EmbedderName"] = hybridOptions.EmbedderName,
            ["HybridSearch:RankingScoreThreshold"] = "0"
        };
        PreviewLoadPause? loadPause = Environment.GetEnvironmentVariable("LANTERN_PREVIEW_TEST_PACKAGE") is null ? new() : null;
        await using PreviewTestSite site = new(configuration, liveClient: indexes.Client, configureServices: services =>
        {
            if (loadPause is null) return;
            services.AddSingleton<DocumentPreviewService>();
            services.AddSingleton<IDocumentPreviewService>(provider =>
                new PausablePreviewService(provider.GetRequiredService<DocumentPreviewService>(), loadPause));
        });
        await site.SeedCrawlersAsync();
        string webDocument = await site.AddWebPageAsync("https://intranet.example/preview-fixture");
        await using (var scope = site.Services.CreateAsyncScope())
        {
            var categories = scope.ServiceProvider.GetRequiredService<ISearchCategoryRepository>();
            await categories.CreateAsync(new SearchCategory { Key = "fixtures", Name = "Preview fixtures" });
            await categories.CreateAsync(new SearchCategory { Key = "pagination", Name = "Pagination fixtures" });
        }
        await SeedAsync(site, indexes, documents, passages);
        using IHost? embedder = hybrid ? EmbeddingTestHost.Create() : null;
        if (embedder is not null)
        {
            using CancellationTokenSource timeout = new(TimeSpan.FromMinutes(3));
            await EmbeddingTestHost.StartAsync(embedder, timeout.Token);
            var configurator = new EmbedderConfigurationService(new TestMeilisearchClientFactory(indexes.Client),
                Options.Create(hybridOptions), Options.Create(new MeilisearchOptions { IndexName = documents }),
                NullLogger<EmbedderConfigurationService>.Instance);
            await configurator.ConfigureEmbedderAsync(EmbeddingTestHost.Endpoint.AbsoluteUri, timeout.Token);
            await configurator.VerifyConnectionAsync(timeout.Token);
        }

        using Process? package = await StartPackageAsync(site, indexes, configuration);
        string origin = configuration.GetValueOrDefault("Urls") ?? site.Client.BaseAddress!.AbsoluteUri;
        try
        {
            using IPlaywright playwright = await Playwright.CreateAsync();
            await using IBrowser browser = await playwright.Chromium.LaunchAsync(new() { Channel = "chromium" });
            await using IBrowserContext context = await browser.NewContextAsync(new()
            {
                BaseURL = origin,
                ViewportSize = new() { Width = 1600, Height = 1000 },
                ReducedMotion = ReducedMotion.Reduce,
                Permissions = ["clipboard-read", "clipboard-write"],
            });
            IAPIResponse webPreview = await context.APIRequest.GetAsync(PreviewTestSite.PreviewUrl(webDocument));
            Assert.Equal((int)HttpStatusCode.Forbidden, webPreview.Status);
            IPage page = await context.NewPageAsync();
            page.SetDefaultTimeout(10000);
            await page.GotoAsync("/search", new() { WaitUntil = WaitUntilState.NetworkIdle, Timeout = 45000 });
            if (hybrid) await page.Locator("input[name=search-mode][value=Hybrid]").CheckAsync();
            await page.Locator("#search-input").FillAsync("previewcase");
            await page.GetByRole(AriaRole.Button, new() { Name = "Search", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Tab, new() { Name = "Preview fixtures", Exact = true }).ClickAsync();
            await page.WaitForURLAsync(url => url.Contains("category=fixtures", StringComparison.Ordinal));
            ILocator result = page.Locator(".result-item").Filter(new() { HasText = "previewcase notes.txt" });
            await Assertions.Expect(result.GetByRole(AriaRole.Button, new() { Name = "Preview previewcase notes.txt" })).ToBeVisibleAsync();
            await Assertions.Expect(result.GetByText("Copy Path", new() { Exact = true })).ToBeVisibleAsync();
            await Assertions.Expect(result.GetByText("Copy Dir", new() { Exact = true })).ToBeVisibleAsync();
            await Assertions.Expect(result).Not.ToContainTextAsync("Longer context for the synthetic preview fixture");
            string searchUrl = page.Url;
            string mode = hybrid ? "hybrid" : "keyword";
            string[] titles = [.. await page.Locator(".result-title").AllTextContentsAsync()];
            await CaptureAsync(page, $"{mode}-results");

            ILocator panel = page.Locator("#document-preview");
            try
            {
                if (loadPause is not null) loadPause.Enabled = true;
                await OpenAsync(page, "notes.txt");
                if (loadPause is not null)
                    await Assertions.Expect(panel.GetByRole(AriaRole.Status)).ToContainTextAsync("Loading preview");
            }
            finally
            {
                loadPause?.Release.TrySetResult();
            }
            await Assertions.Expect(panel.Locator(".preview-body")).ToContainTextAsync("Longer context for the synthetic preview fixture");
            await OpenAsync(page, SourceLocationFixtures.DocxName);
            await Assertions.Expect(panel.Locator(".preview-section").First).ToBeVisibleAsync();
            await CaptureAsync(page, $"{mode}-office");
            await OpenAsync(page, SourceLocationFixtures.OdtName);
            await Assertions.Expect(panel.Locator(".preview-section").First).ToBeVisibleAsync();
            await CaptureAsync(page, $"{mode}-opendocument");
            await OpenAsync(page, SourceLocationFixtures.HlslLfName);
            await Assertions.Expect(panel.Locator(".preview-text--mono, .preview-lines--mono").First).ToBeVisibleAsync();
            await CaptureAsync(page, $"{mode}-source");

            Task<IResponse> pdfResponse = page.WaitForResponseAsync(response =>
                new Uri(response.Url).AbsolutePath.EndsWith("/open", StringComparison.Ordinal)
                && response.Headers.GetValueOrDefault("content-type") == "application/pdf");
            await OpenAsync(page, SourceLocationFixtures.PdfName);
            IResponse pdf = await pdfResponse;
            Assert.Contains(pdf.Status, new[] { 200, 206 });
            Assert.StartsWith("inline", pdf.Headers["content-disposition"], StringComparison.Ordinal);
            bool pdfPainted = await WaitForPdfPaintAsync(panel.Locator("iframe.preview-frame"));
            await CaptureAsync(page, pdfPainted ? $"{mode}-pdf" : $"{mode}-pdf-render-error");

            await AssertSwitchWhileImageLoadsAsync(page, panel);
            await OpenAsync(page, "diagram.png");
            ILocator image = panel.Locator("img.preview-image");
            await Assertions.Expect(image).ToBeVisibleAsync();
            await page.WaitForFunctionAsync("() => document.querySelector('img.preview-image')?.naturalWidth === 480");
            await CaptureAsync(page, $"{mode}-image");

            await OpenAsync(page, "bad.png");
            await Assertions.Expect(panel.GetByText("Image could not be displayed")).ToBeVisibleAsync();
            await OpenAsync(page, "unsupported.bin");
            await Assertions.Expect(panel.Locator(".preview-message-title")).ToHaveTextAsync("Extracted content unavailable");
            await OpenAsync(page, "missing.txt");
            await Assertions.Expect(panel.GetByText("Source document unavailable")).ToBeVisibleAsync();
            await panel.GetByRole(AriaRole.Button, new() { Name = "Close preview" }).ClickAsync();
            await Assertions.Expect(panel).ToHaveCountAsync(0);
            Assert.Equal(searchUrl, page.Url);
            Assert.Equal(titles, await page.Locator(".result-title").AllTextContentsAsync());
            await Assertions.Expect(page.Locator("#search-input")).ToHaveValueAsync("previewcase");

            // Exercise the same interactive page without a browser PDF viewer.
            await context.AddInitScriptAsync("Object.defineProperty(navigator, 'pdfViewerEnabled', { value: false });");
            IPage fallback = await context.NewPageAsync();
            await fallback.GotoAsync(searchUrl, new() { WaitUntil = WaitUntilState.NetworkIdle, Timeout = 45000 });
            await OpenAsync(fallback, SourceLocationFixtures.PdfName);
            ILocator fallbackPanel = fallback.Locator("#document-preview");
            await Assertions.Expect(fallbackPanel.GetByText("Your browser does not provide an inline PDF viewer.", new() { Exact = false }))
                .ToBeVisibleAsync();
            await Assertions.Expect(fallbackPanel.Locator("iframe")).ToHaveCountAsync(0);
            await fallbackPanel.GetByRole(AriaRole.Tab, new() { Name = "Extracted text" }).ClickAsync();
            await Assertions.Expect(fallbackPanel.Locator(".preview-section").First).ToBeVisibleAsync();
            await fallback.CloseAsync();

            await page.SetViewportSizeAsync(390, 844);
            await page.Locator(".navbar-toggler").CheckAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Dark theme" }).ClickAsync();
            await OpenAsync(page, "notes.txt");
            await Assertions.Expect(panel).ToHaveAttributeAsync("aria-modal", "true");
            await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("data-theme", "dark");
            Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= innerWidth + 1"));
            await CaptureAsync(page, $"{mode}-mobile-dark");
            await panel.GetByRole(AriaRole.Button, new() { Name = "Close preview" }).PressAsync("Escape");
            await Assertions.Expect(panel).ToHaveCountAsync(0);
            Assert.Equal(searchUrl, page.Url);
            await AssertPaginatedPreviewAsync(page, hybrid);
            Assert.True(pdfPainted, "The inline PDF viewer was visible but did not paint a document page.");
        }
        finally
        {
            if (package is { HasExited: false })
            {
                package.Kill(entireProcessTree: true);
                await package.WaitForExitAsync();
            }
            if (embedder is not null) await embedder.StopAsync();
        }
    }

    private static async Task AssertPaginatedPreviewAsync(IPage page, bool hybrid)
    {
        await page.SetViewportSizeAsync(1600, 620);
        await page.GetByRole(AriaRole.Tab, new() { Name = "Pagination fixtures", Exact = true }).ClickAsync();
        await page.WaitForURLAsync(url => url.Contains("category=pagination", StringComparison.Ordinal));
        await page.Locator("#search-input").FillAsync("paginationcase");
        await page.GetByRole(AriaRole.Button, new() { Name = "Search", Exact = true }).ClickAsync();
        ILocator pagination = page.GetByRole(AriaRole.Navigation, new() { Name = "Pagination" });
        ILocator next = pagination.GetByRole(AriaRole.Link, new() { Name = "Next" });
        await Assertions.Expect(next).ToHaveAttributeAsync("href", new System.Text.RegularExpressions.Regex("q=paginationcase&"));
        await next.ClickAsync();
        await Assertions.Expect(pagination.Locator(".page-current")).ToContainTextAsync("Page 2");
        string pageTwoUrl = page.Url;
        Assert.Contains("category=pagination", pageTwoUrl, StringComparison.Ordinal);
        ILocator titles = page.Locator(".result-title");
        await Assertions.Expect(titles.Last).ToContainTextAsync("paginationcase");
        string[] order = [.. await titles.AllTextContentsAsync()];

        ILocator opener = page.Locator(".result-item").Last.Locator("button.preview-btn");
        await opener.ScrollIntoViewIfNeededAsync();
        await opener.FocusAsync();
        double scroll = await page.EvaluateAsync<double>("window.scrollY");
        Assert.True(scroll > 0, "The test must open Preview from a scrolled results page.");
        await opener.PressAsync("Enter");
        ILocator panel = page.Locator("#document-preview");
        await Assertions.Expect(panel.Locator("#document-preview-title")).ToHaveTextAsync(order[^1]);
        await Assertions.Expect(panel.Locator(".preview-body")).ToContainTextAsync("Content for the paginated document fixture");
        await panel.GetByRole(AriaRole.Button, new() { Name = "Close preview" }).PressAsync("Escape");
        await Assertions.Expect(panel).ToHaveCountAsync(0);
        await Assertions.Expect(opener).ToBeFocusedAsync();
        await page.WaitForFunctionAsync("scroll => Math.abs(window.scrollY - scroll) <= 1", scroll);
        Assert.Equal(pageTwoUrl, page.Url);
        Assert.Equal(order, await titles.AllTextContentsAsync());
        await Assertions.Expect(pagination.Locator(".page-current")).ToContainTextAsync("Page 2");
        await Assertions.Expect(page.Locator("#search-input")).ToHaveValueAsync("paginationcase");
        if (hybrid)
            await Assertions.Expect(page.Locator("input[name=search-mode][value=Hybrid]")).ToBeCheckedAsync();
    }

    private static async Task OpenAsync(IPage page, string name)
    {
        await page.GetByRole(AriaRole.Button, new() { Name = $"Preview previewcase {name}", Exact = true }).ClickAsync();
        await Assertions.Expect(page.Locator("#document-preview")).ToBeVisibleAsync();
    }

    private static async Task AssertSwitchWhileImageLoadsAsync(IPage page, ILocator panel)
    {
        TaskCompletionSource requestStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource releaseRequest = new(TaskCreationOptions.RunContinuationsAsynchronously);
        const string openRoute = "**/documents/*/open";
        async Task DelayImageAsync(IRoute route)
        {
            if (route.Request.ResourceType == "image")
            {
                requestStarted.TrySetResult();
                await releaseRequest.Task;
            }
            await route.ContinueAsync();
        }

        await page.RouteAsync(openRoute, DelayImageAsync);
        try
        {
            await OpenAsync(page, "diagram.png");
            await requestStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            ILocator image = panel.Locator("img.preview-image");
            Assert.False(await image.EvaluateAsync<bool>("image => image.complete"));
            await OpenAsync(page, "notes.txt");
            await Assertions.Expect(panel.Locator(".preview-body")).ToContainTextAsync("Longer context for the synthetic preview fixture");
            await Assertions.Expect(image).ToHaveCountAsync(0);
        }
        finally
        {
            releaseRequest.TrySetResult();
            await page.UnrouteAsync(openRoute, DelayImageAsync);
        }
    }

    private static async Task<bool> WaitForPdfPaintAsync(ILocator frame)
    {
        await Assertions.Expect(frame).ToBeVisibleAsync();
        // Chromium's isolated PDF viewer can lay out its page and thumbnails differently
        // across platforms. A rendered fixture has white paper on a dark viewer surface.
        Stopwatch wait = Stopwatch.StartNew();
        while (wait.Elapsed < TimeSpan.FromSeconds(30))
        {
            byte[] screenshot = await frame.ScreenshotAsync();
            using var image = SKBitmap.Decode(screenshot);
            Assert.NotNull(image);
            int light = 0;
            int dark = 0;
            for (int y = image.Height / 4; y < image.Height - 8; y += 5)
                for (int x = 8; x < image.Width - 8; x += 5)
                {
                    SKColor pixel = image.GetPixel(x, y);
                    if (pixel.Red > 240 && pixel.Green > 240 && pixel.Blue > 240) light++;
                    if (pixel.Red < 115 && pixel.Green < 115 && pixel.Blue < 115) dark++;
                }
            if (light >= 150 && dark >= 150) return true;
            await Task.Delay(250);
        }
        return false;
    }

    private static void WritePreviewImage(string path)
    {
        using var png = new SKBitmap(480, 270);
        for (int y = 0; y < png.Height; y++)
            for (int x = 0; x < png.Width; x++)
                png.SetPixel(x, y, x / 120 % 2 == y / 90 % 2 ? new(33, 81, 114) : new(233, 182, 92));
        using FileStream file = File.Create(path);
        Assert.True(png.Encode(file, SKEncodedImageFormat.Png, 100));
    }

    private static async Task SeedAsync(PreviewTestSite site, MeilisearchTestSession indexes, string documents, string passages)
    {
        string fixtures = Path.Combine(site.FilesRoot, "fixtures");
        SourceLocationFixtures.WriteAll(fixtures);
        File.WriteAllText(Path.Combine(fixtures, "notes.txt"),
            string.Concat(Enumerable.Repeat("This paragraph describes a controlled document fixture. ", 18)) +
            "\n\nLonger context for the synthetic preview fixture.\n\nThe final paragraph contains Japanese 日本語.");
        WritePreviewImage(Path.Combine(fixtures, "diagram.png"));
        File.WriteAllText(Path.Combine(fixtures, "bad.png"), "Invalid raster");
        File.WriteAllBytes(Path.Combine(fixtures, "unsupported.bin"), new byte[64]);
        File.WriteAllText(Path.Combine(fixtures, "missing.txt"), "File later removed");

        var processor = site.Services.GetRequiredService<IDocumentProcessingService>();
        List<SearchDocument> documentRows = [];
        List<SearchChunk> chunkRows = [];
        string[] previewNames =
        [
            SourceLocationFixtures.PdfName, SourceLocationFixtures.DocxName, SourceLocationFixtures.OdtName,
            SourceLocationFixtures.HlslLfName, "notes.txt", "diagram.png", "bad.png", "unsupported.bin", "missing.txt"
        ];
        string[] paginationNames = [.. Enumerable.Range(1, 30).Select(i => $"page-{i:00}.txt")];
        foreach (string name in paginationNames)
            File.WriteAllText(Path.Combine(fixtures, name), $"Content for the paginated document fixture {name}.");
        foreach (string name in previewNames.Concat(paginationNames))
        {
            bool paginated = name.StartsWith("page-", StringComparison.Ordinal);
            string id = await site.AddFileAsync(name, File.ReadAllBytes(Path.Combine(fixtures, name)));
            string path = site.PathOf(name);
            string title = $"{(paginated ? "paginationcase" : "previewcase")} {name}";
            string uri = new Uri(path).AbsoluteUri;
            var extracted = await processor.ProcessAsync(DocumentInput.FromFile(path), id, title, uri, site.AllowedCrawler.ToString(), "file");
            var document = new SearchDocument()
            {
                Id = id,
                Title = title,
                FileName = name,
                Uri = uri,
                SourceId = site.AllowedCrawler.ToString(),
                SourceType = "file",
                Extension = Path.GetExtension(name),
                CategoryIds = [paginated ? "pagination" : "fixtures"],
                Content = extracted.Document?.GetSearchableText() ?? "",
                ModifiedAt = File.GetLastWriteTimeUtc(path),
                Size = new FileInfo(path).Length
            };
            documentRows.Add(document);
            if (extracted.Chunks is { Count: > 0 } chunks)
                chunkRows.AddRange(chunks.Take(4).Select(chunk => chunk.WithDocumentMetadata(document)));
            else
                chunkRows.Add(new SearchChunk
                {
                    Id = ChunkIdentity.Generate(id, 0),
                    DocumentId = id,
                    SourceId = document.SourceId,
                    SourceType = "file",
                    Title = title,
                    Content = ""
                }.WithDocumentMetadata(document));
        }
        File.Delete(site.PathOf("missing.txt"));
        foreach (string index in new[] { documents, passages })
        {
            await indexes.WaitForSuccessAsync(await indexes.Client.CreateIndexAsync(index, "id"));
            await indexes.WaitForSuccessAsync(await indexes.Client.Index(index).UpdateSettingsAsync(new Settings
            {
                FilterableAttributes = ["documentId", "sourceId", "sourceType", "categoryIds"],
                SearchableAttributes = ["title", "content"]
            }));
        }
        await indexes.WaitForSuccessAsync(await indexes.Client.Index(documents).AddDocumentsAsync(documentRows, "id"));
        await indexes.WaitForSuccessAsync(await indexes.Client.Index(passages).AddDocumentsAsync(chunkRows, "id"));
    }

    private static async Task<Process?> StartPackageAsync(
        PreviewTestSite site, MeilisearchTestSession indexes, Dictionary<string, string?> configuration)
    {
        string? executable = Environment.GetEnvironmentVariable("LANTERN_PREVIEW_TEST_PACKAGE");
        if (executable is null) return null;
        executable = Path.GetFullPath(executable);
        string app = Path.GetDirectoryName(executable)!;
        string configPath = Path.GetFullPath(Path.Combine(app, "..", "config", "appsettings.json"));
        Assert.True(File.Exists(configPath), "Use an isolated package initialized with setup --portable.");
        string data = Path.GetDirectoryName(site.DatabasePath)!;
        string secrets = Path.Combine(data, "package-secrets");
        Directory.CreateDirectory(secrets);
        string master = Path.Combine(secrets, "meili-master-key.txt");
        await SecretFile.WriteAsync(master, indexes.Settings.ApiKey, default);
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        string origin = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";
        listener.Stop();
        configuration["Urls"] = origin;
        configuration["DocumentAccess:Enabled"] = "true";
        configuration["Storage:DatabasePath"] = site.DatabasePath;
        configuration["Storage:DataProtectionKeysPath"] = Path.Combine(data, "package-keys");
        configuration["SecretStore:Directory"] = secrets;
        configuration["MeilisearchProcess:MasterKeyFile"] = master;
        configuration["MeilisearchProcess:Managed"] = "false";
        configuration["Embedding:Enabled"] = "false";
        configuration["Mcp:AccessMode"] = "Disabled";
        await File.WriteAllTextAsync(configPath, JsonSerializer.Serialize(configuration));
        ProcessStartInfo start = new(executable, "--portable")
        {
            WorkingDirectory = app,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        Process process = Process.Start(start)!;
        using HttpClient probe = new() { Timeout = TimeSpan.FromSeconds(2) };
        try
        {
            for (int i = 0; i < 45 && !process.HasExited; i++)
            {
                try
                {
                    using HttpResponseMessage response = await probe.GetAsync(origin + "/search");
                    if (response.IsSuccessStatusCode) return process;
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { }
                await Task.Delay(300);
            }
            throw new InvalidOperationException("The extracted Lantern package did not start.");
        }
        catch
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            process.Dispose();
            throw;
        }
    }

    private static Task CaptureAsync(IPage page, string name)
    {
        string? folder = Environment.GetEnvironmentVariable("LANTERN_UX5_SCREENSHOTS");
        return folder is null ? Task.CompletedTask : page.ScreenshotAsync(new()
        {
            Path = Path.Combine(folder, $"{name}.png"),
            Animations = ScreenshotAnimations.Disabled
        });
    }

    private sealed class PreviewLoadPause
    {
        public volatile bool Enabled;
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class PausablePreviewService(IDocumentPreviewService inner, PreviewLoadPause pause) : IDocumentPreviewService
    {
        public bool IsEnabled => inner.IsEnabled;

        public bool IsPreviewCandidate(SearchPageItem item) => inner.IsPreviewCandidate(item);
        public DocumentPreviewAvailability GetAvailability(SearchPageItem item) => inner.GetAvailability(item);

        public async Task<DocumentPreviewResult> GetPreviewAsync(DocumentPreviewRequest request, CancellationToken cancellationToken = default)
        {
            Task<DocumentPreviewResult> preview = inner.GetPreviewAsync(request, cancellationToken);
            if (pause.Enabled) await pause.Release.Task.WaitAsync(cancellationToken);
            return await preview;
        }
    }
}
