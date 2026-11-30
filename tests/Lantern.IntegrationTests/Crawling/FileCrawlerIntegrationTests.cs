using System.Net;
using System.Net.Http.Json;
using Lantern.Core.Crawling;
using Lantern.Core.Search;
using Lantern.Crawling;
using Lantern.Infrastructure;
using Lantern.Infrastructure.Persistence;
using Lantern.Infrastructure.Search;
using Meilisearch;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Lantern.IntegrationTests.Crawling;

[Trait("Category", "Component")]
public sealed class FileCrawlerIntegrationTests : IAsyncLifetime
{
    private readonly string _dbDir = Path.Combine(Path.GetTempPath(), "lantern-crawler-test-" + Guid.NewGuid().ToString("N"));
    private readonly string _filesDir = Path.Combine(Path.GetTempPath(), "lantern-crawl-files-" + Guid.NewGuid().ToString("N"));
    private ServiceProvider _services = null!;

    private IFileCrawler Crawler => _services.GetRequiredService<IFileCrawler>();

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_dbDir);
        Directory.CreateDirectory(_filesDir);

        IConfigurationRoot config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["FileCrawling:QueueCapacity"] = "8"
            })
            .Build();

        _services = new ServiceCollection()
            .AddLogging(b => b.AddConsole().SetMinimumLevel(LogLevel.Warning))
            .AddDbContextFactory<LanternDbContext>(o =>
                o.UseSqlite(new SqliteConnectionStringBuilder
                {
                    DataSource = Path.Combine(_dbDir, "test.db"),
                    Pooling = false
                }.ToString()))
            .AddLanternInfrastructure(config)
            .AddLanternCrawling(config)
            .AddSingleton<TestIndex>()
            .AddSingleton<IDocumentIndexingService>(sp => sp.GetRequiredService<TestIndex>())
            .AddSingleton<IChunkIndexingService>(sp => sp.GetRequiredService<TestIndex>())
            .BuildServiceProvider();

        await using LanternDbContext db = await _services.GetRequiredService<IDbContextFactory<LanternDbContext>>().CreateDbContextAsync();
        await db.Database.MigrateAsync();

    }

    public async Task DisposeAsync()
    {
        await _services.DisposeAsync();
        Directory.Delete(_dbDir, true);
        Directory.Delete(_filesDir, true);
    }

    private FileCrawlerConfiguration MakeConfig(
        IReadOnlyList<string>? extensions = null,
        IReadOnlyList<string>? excluded = null,
        bool recursive = true) =>
        new()
        {
            CrawlerId = Guid.NewGuid(),
            Name = "Test Crawler",
            RootPath = _filesDir,
            Recursive = recursive,
            IncludedExtensions = extensions ?? [".txt", ".md"],
            ExcludedDirectories = excluded ?? [],
            MaxFileSizeMB = 10,
            MaxConcurrentFiles = 2
        };

    [Fact]
    public async Task InitialCrawlIndexesDiscoveredFiles()
    {
        File.WriteAllText(Path.Combine(_filesDir, "notes.txt"), "Meeting notes from today's standup.");
        File.WriteAllText(Path.Combine(_filesDir, "readme.md"), "# Project\nThis is the readme.");

        FileCrawlerConfiguration config = MakeConfig();
        FileCrawlResult result = await Crawler.CrawlAsync(config);

        Assert.Equal(CrawlStatus.Completed, result.Status);
        Assert.Equal(2, result.DiscoveredFiles);
        Assert.Equal(2, result.IndexedFiles);
        Assert.Equal(0, result.UnchangedFiles);
    }

    [Fact]
    public async Task SecondCrawlWithNoChangesSkipsProcessing()
    {
        File.WriteAllText(Path.Combine(_filesDir, "stable.txt"), "Stable content.");
        FileCrawlerConfiguration config = MakeConfig();

        FileCrawlResult first = await Crawler.CrawlAsync(config);
        Assert.Equal(CrawlStatus.Completed, first.Status);

        FileCrawlResult second = await Crawler.CrawlAsync(config);
        Assert.Equal(CrawlStatus.Completed, second.Status);
        Assert.Equal(0, second.IndexedFiles);
        Assert.Equal(first.DiscoveredFiles, second.UnchangedFiles);
    }

    [Fact]
    public async Task ModifiedFileIsReindexed()
    {
        string filePath = Path.Combine(_filesDir, "report.txt");
        File.WriteAllText(filePath, "Original content.");
        FileCrawlerConfiguration config = MakeConfig();

        await Crawler.CrawlAsync(config);

        // The updated content also changes the file size.
        File.WriteAllText(filePath, "Updated content with new information.");

        FileCrawlResult second = await Crawler.CrawlAsync(config);
        Assert.Equal(CrawlStatus.Completed, second.Status);
        Assert.True(second.ProcessedFiles >= 1);
    }

    [Fact]
    public async Task DeletedFileIsRemovedAfterCompleteScan()
    {
        string filePath = Path.Combine(_filesDir, "to_delete.txt");
        File.WriteAllText(filePath, "Will be deleted.");
        FileCrawlerConfiguration config = MakeConfig();

        FileCrawlResult first = await Crawler.CrawlAsync(config);
        Assert.Equal(1, first.IndexedFiles);
        ICrawlStateRepository repository = _services.GetRequiredService<ICrawlStateRepository>();
        FileState pending = Assert.Single(await repository.FindPendingIndexingAsync());
        pending.SyncStatus = CrawlSyncStatus.Indexed;
        pending.PendingMeilisearchTaskUid = null;
        await repository.SaveAsync(pending);
        File.Delete(filePath);

        FileCrawlResult second = await Crawler.CrawlAsync(config);
        Assert.Equal(CrawlStatus.Completed, second.Status);
        Assert.Equal(1, second.DeletedFiles);
    }

    [Fact]
    public async Task RepeatedCrawlsDoNotCreateDuplicates()
    {
        File.WriteAllText(Path.Combine(_filesDir, "doc.txt"), "Content.");
        FileCrawlerConfiguration config = MakeConfig();

        await Crawler.CrawlAsync(config);
        await Crawler.CrawlAsync(config);
        FileCrawlResult third = await Crawler.CrawlAsync(config);

        // All subsequent runs should be unchanged (no new indexing)
        Assert.Equal(CrawlStatus.Completed, third.Status);
        Assert.Equal(0, third.IndexedFiles);
        Assert.True(third.UnchangedFiles > 0);
    }

    [Fact]
    public async Task InvalidRootPathReturnsFailed()
    {
        FileCrawlerConfiguration config = new FileCrawlerConfiguration
        {
            CrawlerId = Guid.NewGuid(),
            RootPath = Path.Combine(_filesDir, "missing"),
            IncludedExtensions = [".txt"],
            MaxConcurrentFiles = 1
        };

        FileCrawlResult result = await Crawler.CrawlAsync(config);
        Assert.Equal(CrawlStatus.Failed, result.Status);
    }

    [Fact]
    public async Task CancellationReturnsCanceledStatus()
    {
        for (int i = 0; i < 5; i++)
            File.WriteAllText(Path.Combine(_filesDir, $"file{i}.txt"), "content " + i);

        FileCrawlerConfiguration config = MakeConfig();
        CancellationTokenSource cts = new CancellationTokenSource();
        cts.Cancel();

        FileCrawlResult result = await Crawler.CrawlAsync(config, cts.Token);
        Assert.Equal(CrawlStatus.Canceled, result.Status);
    }

    [Fact]
    public async Task FilesInExcludedDirectoryAreNotIndexed()
    {
        DirectoryInfo excluded = Directory.CreateDirectory(Path.Combine(_filesDir, "excluded"));
        File.WriteAllText(Path.Combine(_filesDir, "included.txt"), "Included.");
        File.WriteAllText(Path.Combine(excluded.FullName, "ignored.txt"), "Excluded.");

        FileCrawlerConfiguration config = MakeConfig(excluded: ["excluded"]);
        FileCrawlResult result = await Crawler.CrawlAsync(config);

        Assert.Equal(CrawlStatus.Completed, result.Status);
        Assert.Equal(1, result.DiscoveredFiles);
        Assert.Equal(1, result.IndexedFiles);
    }

    [Theory]
    [InlineData("succeeded", CrawlSyncStatus.Indexed)]
    [InlineData("failed", CrawlSyncStatus.Failed)]
    public async Task ReconciliationPersistsTerminalIndexingOutcome(string taskStatus, CrawlSyncStatus expected)
    {
        string path = Path.Combine(_filesDir, "pending.txt");
        File.WriteAllText(path, "Pending indexing result.");
        FileCrawlerConfiguration config = MakeConfig();
        Assert.Equal(1, (await Crawler.CrawlAsync(config)).IndexedFiles);
        ICrawlStateRepository repository = _services.GetRequiredService<ICrawlStateRepository>();
        FileState pending = Assert.Single(await repository.FindPendingIndexingAsync());
        Assert.NotNull(pending.PendingMeilisearchTaskUid);

        const string testKey = "test-indexing-key";
        using HttpClient http = new HttpClient(new IndexingTaskHandler(pending.PendingMeilisearchTaskUid.Value, taskStatus))
        {
            BaseAddress = new Uri("http://meilisearch.test")
        };
        using MeilisearchTaskReconciliationService reconciler = new(repository,
            new TestMeilisearchClientFactory(new MeilisearchClient(http, testKey)), new ReadyMeilisearchCredentials(testKey),
            Options.Create(new MeilisearchOptions()), NullLogger<MeilisearchTaskReconciliationService>.Instance);
        using CancellationTokenSource deadline = new(TimeSpan.FromSeconds(10));
        await reconciler.StartAsync(deadline.Token);
        try
        {
            while ((await repository.FindPendingIndexingAsync(cancellationToken: deadline.Token)).Count != 0)
                await Task.Delay(20, deadline.Token);
            FileState? updated = await repository.FindAsync(config.CrawlerId, pending.CanonicalPath, deadline.Token);
            Assert.NotNull(updated);
            Assert.Equal(expected, updated.SyncStatus);
            Assert.Null(updated.PendingMeilisearchTaskUid);
            if (expected == CrawlSyncStatus.Failed)
                Assert.Contains("test_indexing_error", updated.LastError);
            else
                Assert.Null(updated.LastError);
        }
        finally
        {
            await reconciler.StopAsync(CancellationToken.None);
        }
    }

    private sealed class IndexingTaskHandler(int uid, string status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal($"/tasks/{uid}", request.RequestUri!.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    uid,
                    status,
                    type = "documentAdditionOrUpdate",
                    error = status == "failed" ? new { code = "test_indexing_error" } : null
                })
            });
        }
    }

    private sealed class TestIndex : IDocumentIndexingService, IChunkIndexingService
    {
        private int _taskUid;

        public Task<int> SubmitUpsertAsync(SearchDocument document, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(Interlocked.Increment(ref _taskUid));
        }

        public Task<int?> ReplaceDocumentChunksAsync(string documentId, IEnumerable<SearchChunk> newChunks, CancellationToken cancellationToken) =>
            Task.FromResult<int?>(null);

        public Task DeleteAsync(string documentId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task DeleteChunksByDocumentAsync(string documentId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task EnsureIndexAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task UpsertAsync(SearchDocument document, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task UpsertBatchAsync(IEnumerable<SearchDocument> documents, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task DeleteBatchAsync(IEnumerable<string> documentIds, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task RebuildAsync(IEnumerable<SearchDocument> documents, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task UpsertChunksAsync(IEnumerable<SearchChunk> chunks, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task DeleteChunkAsync(string chunkId, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
