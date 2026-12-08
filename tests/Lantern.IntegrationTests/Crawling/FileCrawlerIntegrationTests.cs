using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Lantern.Core.Crawling;
using Lantern.Core.Jobs;
using Lantern.Core.Search;
using Lantern.Crawling;
using Lantern.Crawling.Jobs;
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

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task ObservationTimeoutRetainsTaskAndContinuesWithoutResubmission(bool transportFailure, bool terminalFailure)
    {
        string path = Path.Combine(_filesDir, "slow.txt");
        File.WriteAllText(path, "A slow indexing task.");
        var index = _services.GetRequiredService<TestIndex>();
        var secondObservation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int observations = 0;
        index.Wait = async (uid, ct) =>
        {
            Assert.Equal(1, uid);
            if (Interlocked.Increment(ref observations) == 1)
            {
                if (transportFailure) throw new HttpRequestException("Temporary network failure.");
                throw new TimeoutException("Observation expired.");
            }
            secondObservation.TrySetResult();
            await finish.Task.WaitAsync(ct);
            if (terminalFailure) throw new IndexingTaskTerminalException("Meilisearch task 1: Failed; test_indexing_error", canceled: false);
        };
        FileCrawlerConfiguration configuration = MakeConfig();
        configuration.ConfirmIndexing = true;
        using CancellationTokenSource deadline = new(TimeSpan.FromSeconds(15));
        Task<FileCrawlResult> crawl = Crawler.CrawlAsync(configuration, deadline.Token);
        Task progressed = await Task.WhenAny(secondObservation.Task, crawl);
        Assert.Same(secondObservation.Task, progressed);
        var repository = _services.GetRequiredService<ICrawlStateRepository>();
        FileState pending = Assert.IsType<FileState>(await repository.FindAsync(configuration.CrawlerId, path));
        Assert.Equal(CrawlSyncStatus.IndexingPending, pending.SyncStatus);
        Assert.Equal(1, pending.PendingMeilisearchTaskUid);
        finish.SetResult();
        FileCrawlResult report = await crawl;
        Assert.Equal(terminalFailure ? 0 : 1, report.IndexedFiles);
        Assert.Equal(terminalFailure ? 1 : 0, report.FailedFiles);
        FileState resolved = Assert.IsType<FileState>(await repository.FindAsync(configuration.CrawlerId, path));
        Assert.Equal(terminalFailure ? CrawlSyncStatus.Failed : CrawlSyncStatus.Indexed, resolved.SyncStatus);
        if (terminalFailure) Assert.Contains("test_indexing_error", resolved.LastError);
        Assert.Equal(1, index.Submissions);
    }

    [Fact]
    public async Task CanceledCrawlLeavesAcceptedTaskForTheNextRun()
    {
        string path = Path.Combine(_filesDir, "interrupted.txt");
        await File.WriteAllTextAsync(path, "A file with an accepted task.");
        var index = _services.GetRequiredService<TestIndex>();
        var submitted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        index.Wait = async (uid, ct) =>
        {
            Assert.Equal(1, uid);
            submitted.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
        };
        FileCrawlerConfiguration configuration = MakeConfig();
        configuration.ConfirmIndexing = true;
        using CancellationTokenSource cancellation = new(TimeSpan.FromSeconds(15));
        Task<FileCrawlResult> interrupted = Crawler.CrawlAsync(configuration, cancellation.Token);
        await submitted.Task.WaitAsync(cancellation.Token);
        await cancellation.CancelAsync();
        Assert.Equal(CrawlStatus.Canceled, (await interrupted).Status);
        var repository = _services.GetRequiredService<ICrawlStateRepository>();
        FileState pending = Assert.IsType<FileState>(await repository.FindAsync(configuration.CrawlerId, path));
        Assert.Equal(CrawlSyncStatus.IndexingPending, pending.SyncStatus);
        Assert.Equal(1, pending.PendingMeilisearchTaskUid);

        index.Wait = (uid, _) => { Assert.Equal(1, uid); return Task.CompletedTask; };
        Assert.Equal(1, (await Crawler.CrawlAsync(configuration)).IndexedFiles);
        Assert.Equal(1, index.Submissions);
    }

    [Fact]
    public async Task DispatcherRestartResumesTheOriginalTaskAndFinishesTheSameJob()
    {
        string path = Path.Combine(_filesDir, "restart.txt");
        await File.WriteAllTextAsync(path, "A file with a task accepted before shutdown.");
        var index = _services.GetRequiredService<TestIndex>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        index.Wait = async (uid, ct) =>
        {
            Assert.Equal(1, uid);
            started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
        };
        FileCrawlerConfiguration configuration = MakeConfig();
        var jobs = _services.GetRequiredService<ICrawlerJobRepository>();
        Guid jobId = await jobs.CreateJobAsync(new CrawlerJob
        {
            CrawlerId = configuration.CrawlerId,
            CrawlerName = configuration.Name,
            ConfigurationSnapshot = JsonSerializer.Serialize(configuration, new JsonSerializerOptions(JsonSerializerDefaults.Web))
        });
        using CancellationTokenSource deadline = new(TimeSpan.FromSeconds(15));
        using (var original = new JobDispatcherService(jobs, Crawler,
            Options.Create(new JobOptions()), NullLogger<JobDispatcherService>.Instance))
        {
            await original.StartAsync(deadline.Token);
            await started.Task.WaitAsync(deadline.Token);
            await original.StopAsync(deadline.Token);
        }

        var repository = _services.GetRequiredService<ICrawlStateRepository>();
        FileState pending = Assert.IsType<FileState>(await repository.FindAsync(configuration.CrawlerId, path));
        Assert.Equal(jobId, pending.IndexingJobId);
        Assert.Equal(1, pending.PendingMeilisearchTaskUid);
        Assert.Equal(JobStatus.Running, (await jobs.GetJobAsync(jobId))?.Status);

        index.Wait = (uid, _) => { Assert.Equal(1, uid); return Task.CompletedTask; };
        using var restarted = new JobDispatcherService(jobs, Crawler,
            Options.Create(new JobOptions()), NullLogger<JobDispatcherService>.Instance);
        await restarted.StartAsync(deadline.Token);
        try
        {
            CrawlerJob job;
            do
            {
                await Task.Delay(40, deadline.Token);
                job = Assert.IsType<CrawlerJob>(await jobs.GetJobAsync(jobId, deadline.Token));
            } while (job.IsActive);
            Assert.Equal(JobStatus.Completed, job.Status);
            Assert.Equal(1, job.Progress.IndexedFiles);
            Assert.Equal(1, index.Submissions);
        }
        finally { await restarted.StopAsync(CancellationToken.None); }
    }

    private sealed class TestIndex : IDocumentIndexingService, IChunkIndexingService
    {
        private int _taskUid;
        public int Submissions => _taskUid;
        public Func<int, CancellationToken, Task>? Wait { get; set; }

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
        public Task WaitAsync(int taskUid, string operation, CancellationToken cancellationToken) =>
            Wait?.Invoke(taskUid, cancellationToken) ?? throw new NotSupportedException();
        public Task UpsertAsync(SearchDocument document, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task UpsertBatchAsync(IEnumerable<SearchDocument> documents, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task DeleteBatchAsync(IEnumerable<string> documentIds, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task RebuildAsync(IEnumerable<SearchDocument> documents, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task UpsertChunksAsync(IEnumerable<SearchChunk> chunks, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task DeleteChunkAsync(string chunkId, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
