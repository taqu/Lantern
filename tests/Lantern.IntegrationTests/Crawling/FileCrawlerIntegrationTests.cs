using System.Collections.Concurrent;
using System.Diagnostics;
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

    private IFileCrawler Crawler
    {
        get
        {
            _services.GetRequiredService<HybridSearchReadiness>().CompleteIndexingSetup();
            return _services.GetRequiredService<IFileCrawler>();
        }
    }

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_dbDir);
        Directory.CreateDirectory(_filesDir);

        IConfigurationRoot config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["FileCrawling:QueueCapacity"] = "8",
                ["FileCrawling:HybridReadinessTimeoutSeconds"] = "1"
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
            .AddSingleton(_ =>
            {
                var readiness = new HybridSearchReadiness();
                readiness.SetReady(true);
                return readiness;
            })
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
        bool recursive = true, int concurrency = 2) =>
        new()
        {
            CrawlerId = Guid.NewGuid(),
            Name = "Test Crawler",
            RootPath = _filesDir,
            Recursive = recursive,
            IncludedExtensions = extensions ?? [".txt", ".md"],
            ExcludedDirectories = excluded ?? [],
            MaxFileSizeMB = 10,
            MaxConcurrentFiles = concurrency
        };

    [Fact]
    public async Task SlowIndexDrainsNineteenFilesAndOnlyResubmitsChangedContent()
    {
        const int documents = 19;
        var index = _services.GetRequiredService<TestIndex>();
        var queueFilled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenSource deadline = new(TimeSpan.FromSeconds(100));
        var paths = Enumerable.Range(0, documents).Select(i => Path.Combine(_filesDir, $"slow-{i}.txt")).ToArray();
        for (int i = 0; i < documents; i++)
            await File.WriteAllTextAsync(paths[i], $"Distinct indexed content for document {i}.");

        index.Wait = async (_, ct) =>
        {
            await release.Task.WaitAsync(ct);
            await Task.Delay(TimeSpan.FromSeconds(6.2), ct);
        };
        FileCrawlerConfiguration configuration = MakeConfig();
        Stopwatch elapsed = Stopwatch.StartNew();
        Task<FileCrawlResult> run = Crawler.CrawlAsync(configuration, deadline.Token, (progress, _) =>
        {
            Assert.InRange(progress.ActiveFiles, 0, configuration.MaxConcurrentFiles);
            Assert.InRange(progress.QueuedFiles, 0, 9); // eight channel slots plus the blocked producer
            Assert.Equal(progress.DiscoveredFiles, progress.CompletedFiles + progress.QueuedFiles + progress.ActiveFiles);
            if (progress.QueuedFiles == 9)
                queueFilled.TrySetResult();
            return Task.CompletedTask;
        });
        await queueFilled.Task.WaitAsync(deadline.Token);
        Assert.Empty(index.Documents);
        Assert.Equal(configuration.MaxConcurrentFiles, index.Submissions);
        release.SetResult();
        FileCrawlResult first = await run;
        Assert.Equal(CrawlStatus.Completed, first.Status);
        Assert.Equal(documents, first.DiscoveredFiles);
        Assert.Equal(documents, first.CompletedFiles);
        Assert.Equal(documents, first.IndexedOrUpdatedFiles);
        Assert.Equal(0, first.SkippedFiles);
        Assert.Equal(0, first.FailedFiles);
        Assert.Equal(0, first.CanceledFiles);
        Assert.True(elapsed.Elapsed > TimeSpan.FromSeconds(60));
        Assert.Equal(documents, index.Documents.Count);
        for (int i = 0; i < documents; i++)
        {
            string id = DocumentIdentity.Generate("file", configuration.CrawlerId.ToString(), paths[i]);
            Assert.Contains($"document {i}.", index.Documents[id].Content);
        }

        FileCrawlResult second = await Crawler.CrawlAsync(configuration, deadline.Token);
        Assert.Equal(documents, second.CompletedFiles);
        Assert.Equal(documents, second.UnchangedFiles);
        Assert.Equal(documents, index.Submissions);

        foreach (string path in paths.Take(3))
            await File.WriteAllTextAsync(path, "A different payload after editing the original files.", deadline.Token);
        FileCrawlResult third = await Crawler.CrawlAsync(configuration, deadline.Token);
        Assert.Equal(documents, third.CompletedFiles);
        Assert.Equal(3, third.IndexedOrUpdatedFiles);
        Assert.Equal(documents - 3, third.UnchangedFiles);
        Assert.Equal(documents + 3, index.Submissions);
        Assert.Equal(documents, index.Documents.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Category", "Embedding")]
    [Trait("Category", "HybridIndexing")]
    public async Task ModelReadinessDoesNotTurnDiscoveredDocumentsIntoSkips(bool becomesReady)
    {
        await File.WriteAllTextAsync(Path.Combine(_filesDir, "hybrid.txt"), "A document awaiting hybrid readiness.");
        var readiness = _services.GetRequiredService<HybridSearchReadiness>();
        FileCrawlerConfiguration configuration = MakeConfig();
        var index = _services.GetRequiredService<TestIndex>();
        IFileCrawler crawler = _services.GetRequiredService<IFileCrawler>();
        using CancellationTokenSource deadline = new(TimeSpan.FromSeconds(10));
        Task<FileCrawlResult> run = crawler.CrawlAsync(configuration, deadline.Token);
        if (becomesReady)
        {
            while (index.Documents.IsEmpty)
                await Task.Delay(10, deadline.Token);
            var settings = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            readiness.ReportIndexingSetup("observing Meilisearch embedder settings task 10", settings.Task);
            await Task.Delay(TimeSpan.FromMilliseconds(1200), deadline.Token);
            Assert.False(run.IsCompleted);
            readiness.CompleteIndexingSetup();
            settings.SetResult();
        }
        FileCrawlResult first = await run;
        Assert.Equal(0, first.SkippedFiles);
        Assert.Equal(1, first.CompletedFiles);
        Assert.Equal(becomesReady ? CrawlStatus.Completed : CrawlStatus.IndexingUnresolved, first.Status);
        Assert.Equal(becomesReady ? 0 : 1, first.FailedFiles);
        readiness.CompleteIndexingSetup();
        FileCrawlResult second = await crawler.CrawlAsync(configuration, deadline.Token);
        Assert.Equal(CrawlStatus.Completed, second.Status);
        Assert.Equal(becomesReady ? 1 : 0, second.UnchangedFiles);
        Assert.Equal(1, index.Submissions);
    }

    [Fact]
    [Trait("Category", "Embedding")]
    [Trait("Category", "HybridIndexing")]
    public void StoredChunkVectorsMustMatchTheConfiguredEmbedderAndDimensions()
    {
        static JsonElement StoredVector(string name, int dimensions) => JsonSerializer.SerializeToElement(new
        {
            _vectors = new Dictionary<string, object>
            {
                [name] = new { regenerate = true, embeddings = new[] { new float[dimensions] } }
            }
        });

        Assert.True(MeilisearchChunkIndexingService.HasValidVector(StoredVector("expected", 384), "expected"));
        Assert.False(MeilisearchChunkIndexingService.HasValidVector(StoredVector("other", 384), "expected"));
        Assert.False(MeilisearchChunkIndexingService.HasValidVector(StoredVector("expected", 383), "expected"));
    }

    [Fact]
    [Trait("Category", "Embedding")]
    [Trait("Category", "HybridIndexing")]
    public async Task SharedSearchProbeDoesNotStrandSeventeenDocumentsAfterTwoSucceed()
    {
        var readiness = _services.GetRequiredService<HybridSearchReadiness>();
        var index = _services.GetRequiredService<TestIndex>();
        for (int i = 0; i < 19; i++)
            await File.WriteAllTextAsync(Path.Combine(_filesDir, $"probe-{i:D2}.txt"), $"Distinct searchable text for document {i}.");

        index.Wait = (_, _) =>
        {
            if (index.Submissions == 3)
                readiness.SetReady(false);
            return Task.CompletedTask;
        };
        FileCrawlResult result = await Crawler.CrawlAsync(MakeConfig(concurrency: 1));
        Assert.Equal(19, index.Documents.Count);
        Assert.True(result.IndexedOrUpdatedFiles == 19,
            $"Discovered {result.DiscoveredFiles}, completed {result.CompletedFiles}, indexed {result.IndexedOrUpdatedFiles}, failed {result.FailedFiles}. {result.Errors.FirstOrDefault()}");
    }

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

    [Fact]
    public async Task UnsupportedDiscoveredFileHasAnExplicitSkipReason()
    {
        string path = Path.Combine(_filesDir, "unsupported.noextractor");
        await File.WriteAllBytesAsync(path, [0x00, 0xFF, 0x00, 0xFE, 0xFF, 0x00]);
        var configuration = MakeConfig(extensions: [".noextractor"]);
        FileCrawlResult result = await Crawler.CrawlAsync(configuration);
        Assert.Equal(CrawlStatus.Completed, result.Status);
        Assert.Equal(1, result.DiscoveredFiles);
        Assert.Equal(1, result.CompletedFiles);
        Assert.Equal(1, result.SkippedFiles);
        Assert.Equal(0, result.FailedFiles);
        FileState state = Assert.IsType<FileState>(
            await _services.GetRequiredService<ICrawlStateRepository>().FindAsync(configuration.CrawlerId, path));
        Assert.Equal(CrawlSyncStatus.Skipped, state.SyncStatus);
        Assert.StartsWith("unsupported_format:", state.LastError);
    }

    [Theory]
    [InlineData("succeeded", CrawlSyncStatus.Indexed)]
    [InlineData("failed", CrawlSyncStatus.Failed)]
    public async Task ReconciliationPersistsTerminalIndexingOutcome(string taskStatus, CrawlSyncStatus expected)
    {
        string path = Path.Combine(_filesDir, "pending.txt");
        File.WriteAllText(path, "Pending indexing result.");
        FileCrawlerConfiguration config = MakeConfig();
        var index = _services.GetRequiredService<TestIndex>();
        TaskCompletionSource submitted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        index.Wait = async (_, ct) =>
        {
            submitted.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
        };
        using (var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
        {
            Task<FileCrawlResult> crawl = Crawler.CrawlAsync(config, cancel.Token);
            await submitted.Task.WaitAsync(cancel.Token);
            await cancel.CancelAsync();
            Assert.Equal(CrawlStatus.Canceled, (await crawl).Status);
        }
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
            Assert.Equal(expected == CrawlSyncStatus.Indexed ? CrawlSyncStatus.ParentIndexed : expected, updated.SyncStatus);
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
                    indexUid = "lantern-documents",
                    type = "documentAdditionOrUpdate",
                    error = status == "failed" ? new { code = "test_indexing_error" } : null
                })
            });
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MeilisearchObservationSeparatesQueueProgressFromStalls(bool advancing)
    {
        using var transport = new DelayedTaskHandler(advancing);
        using var http = new HttpClient(transport) { BaseAddress = new Uri("http://meilisearch.test") };
        var index = new MeilisearchIndexingService(new TestMeilisearchClientFactory(new MeilisearchClient(http, "test"), http),
            new MeilisearchOptions
            {
                CrawlTaskNoProgressTimeoutSeconds = 1,
                TaskTimeoutSeconds = 1,
                TaskPollIntervalMilliseconds = 100
            }, NullLogger<MeilisearchIndexingService>.Instance);
        var observed = new List<string>();
        using CancellationTokenSource deadline = new(TimeSpan.FromSeconds(8));
        Task wait = index.WaitForCrawlTaskAsync(50, "test", false, status =>
        {
            observed.Add(status);
            return Task.CompletedTask;
        }, deadline.Token);
        if (advancing)
        {
            await wait;
            Assert.Contains("Enqueued", observed);
            Assert.Contains("Processing", observed);
            Assert.Contains(observed, status => status.Contains("temporarily unknown"));
        }
        else
        {
            IndexingTaskOutcomeUnknownException error = await Assert.ThrowsAsync<IndexingTaskOutcomeUnknownException>(() => wait);
            Assert.Contains("index_task_no_progress", error.Message);
            Assert.Contains("50", error.Message);
        }
        Assert.True(transport.Polls > 1);
    }

    private sealed class DelayedTaskHandler(bool advancing) : HttpMessageHandler
    {
        private readonly Stopwatch _elapsed = Stopwatch.StartNew();
        private readonly DateTimeOffset _enqueued = DateTimeOffset.UtcNow;
        public int Polls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            int ms = (int)_elapsed.ElapsedMilliseconds;
            bool processing = !advancing || ms >= 1600;
            DateTimeOffset startedAt = processing ? _enqueued.AddMilliseconds(100) : _enqueued.AddMilliseconds(-100);
            if (request.RequestUri!.AbsolutePath == "/batches")
            {
                object[] steps = [new { currentStep = "indexing", finished = advancing ? ms / 250 : 0, total = 20 }];
                return Reply(new { results = new[] { new { uid = processing ? 12 : 11, startedAt, progress = new { steps }, duration = ms } } });
            }
            Assert.Equal("/tasks", request.RequestUri.AbsolutePath);
            if (request.RequestUri.Query.Contains("reverse=true", StringComparison.Ordinal))
            {
                // Even if other tasks advance, the monitored processing batch must have progress of its own.
                return Reply(new { total = 2, results = new[] { new { uid = 1 + ms / 250, startedAt } } });
            }
            if (++Polls == 2 && advancing)
                throw new HttpRequestException("Rate limited", null, HttpStatusCode.TooManyRequests);
            string stage = advancing && ms >= 3200 ? "succeeded"
                : processing ? "processing" : "enqueued";
            return Reply(new
            {
                results = new[] { new
            {
                uid = 50,
                indexUid = "lantern-documents",
                status = stage,
                enqueuedAt = _enqueued,
                startedAt = processing ? startedAt : (DateTimeOffset?)null,
                type = "documentAdditionOrUpdate"
            } }
            });
        }

        private static Task<HttpResponseMessage> Reply(object body) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(body) });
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
        using CancellationTokenSource cancellation = new(TimeSpan.FromSeconds(15));
        Task<FileCrawlResult> interrupted = Crawler.CrawlAsync(configuration, cancellation.Token);
        await submitted.Task.WaitAsync(cancellation.Token);
        await cancellation.CancelAsync();
        FileCrawlResult canceled = await interrupted;
        Assert.Equal(CrawlStatus.Canceled, canceled.Status);
        Assert.Equal(1, canceled.CanceledFiles);
        Assert.Equal(canceled.DiscoveredFiles, canceled.CompletedFiles);
        var repository = _services.GetRequiredService<ICrawlStateRepository>();
        FileState pending = Assert.IsType<FileState>(await repository.FindAsync(configuration.CrawlerId, path));
        Assert.Equal(CrawlSyncStatus.IndexingPending, pending.SyncStatus);
        Assert.Equal(1, pending.PendingMeilisearchTaskUid);

        index.Wait = (uid, _) => { Assert.Equal(1, uid); return Task.CompletedTask; };
        Assert.Equal(1, (await Crawler.CrawlAsync(configuration)).IndexedFiles);
        Assert.Equal(1, index.Submissions);
    }

    [Fact]
    public async Task DispatcherPersistsUnresolvedOutcomeWithTheAcceptedTask()
    {
        string path = Path.Combine(_filesDir, "unresolved.txt");
        await File.WriteAllTextAsync(path, "A document whose task has stopped making progress.");
        var index = _services.GetRequiredService<TestIndex>();
        index.Wait = (_, _) => throw new IndexingTaskOutcomeUnknownException("index_task_no_progress: Test task stalled.");
        FileCrawlerConfiguration configuration = MakeConfig();
        var jobs = _services.GetRequiredService<ICrawlerJobRepository>();
        Guid jobId = await jobs.CreateJobAsync(new CrawlerJob
        {
            CrawlerId = configuration.CrawlerId,
            CrawlerName = configuration.Name,
            ConfigurationSnapshot = JsonSerializer.Serialize(configuration, new JsonSerializerOptions(JsonSerializerDefaults.Web))
        });
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var dispatcher = new JobDispatcherService(jobs, Crawler,
            Options.Create(new JobOptions()), NullLogger<JobDispatcherService>.Instance);
        await dispatcher.StartAsync(deadline.Token);
        try
        {
            CrawlerJob job;
            do
            {
                await Task.Delay(25, deadline.Token);
                job = Assert.IsType<CrawlerJob>(await jobs.GetJobAsync(jobId, deadline.Token));
            } while (job.IsActive);
            Assert.True(job.IsIndexingUnresolved, job.ErrorMessage);
            Assert.Equal(1, job.Progress.CompletedFiles);
            Assert.Equal(1, job.Progress.FailedFiles);
            Assert.Equal(0, job.Progress.SkippedFiles);
            FileState state = Assert.IsType<FileState>(
                await _services.GetRequiredService<ICrawlStateRepository>().FindAsync(configuration.CrawlerId, path));
            Assert.Equal(CrawlSyncStatus.IndexingPending, state.SyncStatus);
            Assert.Equal(1, state.PendingMeilisearchTaskUid);
            Assert.Equal(1, index.Submissions);
        }
        finally { await dispatcher.StopAsync(CancellationToken.None); }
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
        private readonly ConcurrentDictionary<int, SearchDocument> _pending = new();
        public ConcurrentDictionary<string, SearchDocument> Documents { get; } = new();
        public int Submissions => _taskUid;
        public Func<int, CancellationToken, Task>? Wait { get; set; }

        public Task<int> SubmitUpsertAsync(SearchDocument document, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int taskUid = Interlocked.Increment(ref _taskUid);
            _pending[taskUid] = document;
            return Task.FromResult(taskUid);
        }

        public Task<int?> ReplaceDocumentChunksAsync(string documentId, IEnumerable<SearchChunk> newChunks, CancellationToken cancellationToken) =>
            Task.FromResult<int?>(null);

        public Task DeleteAsync(string documentId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task DeleteChunksByDocumentAsync(string documentId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task EnsureIndexAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public async Task WaitAsync(int taskUid, string operation, CancellationToken cancellationToken)
        {
            if (Wait is not null)
                await Wait(taskUid, cancellationToken);
            if (_pending.TryRemove(taskUid, out SearchDocument? document))
                Documents[document.Id] = document;
        }
        public Task UpsertAsync(SearchDocument document, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task UpsertBatchAsync(IEnumerable<SearchDocument> documents, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task DeleteBatchAsync(IEnumerable<string> documentIds, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task RebuildAsync(IEnumerable<SearchDocument> documents, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task UpsertChunksAsync(IEnumerable<SearchChunk> chunks, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task DeleteChunkAsync(string chunkId, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
