using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using Lantern.Core.Crawling;
using Lantern.Core.Search;
using Lantern.Crawling;
using Lantern.Infrastructure;
using Lantern.Infrastructure.Persistence;
using Lantern.Infrastructure.Search;
using Meilisearch;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit.Abstractions;

namespace Lantern.IntegrationTests.Crawling;

// The fixture deliberately occupies the shared task scheduler while testing cancellation.
[CollectionDefinition(nameof(HybridFileCrawlCollection), DisableParallelization = true)]
public sealed class HybridFileCrawlCollection;

[Collection(nameof(HybridFileCrawlCollection))]
[Trait("Category", "MeilisearchIntegration")]
[Trait("Category", "Embedding")]
[Trait("Category", "HybridIndexing")]
public sealed class HybridFileCrawlTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const string Embedder = "controlled";
    private readonly MeilisearchTestSession _session = new(reconcilePendingTasks: true);
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"lantern-hybrid-{Guid.NewGuid():N}");
    private readonly CancellationTokenSource _deadline = new(TimeSpan.FromMinutes(3));
    private readonly SemaphoreSlim _providerSlot = new(1);
    private readonly TaskCompletionSource _embeddingStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _queueBlockerStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource? _releaseQueueBlocker;
    private TaskCompletionSource? _releaseEmbedding;
    private WebApplication _provider = null!;
    private FileCrawlerConfiguration _crawlerConfig = null!;
    private string _parentIndex = null!, _chunkIndex = null!;
    private int _embeddingCalls;
    private int _requestId;
    private int _embeddingDelayMilliseconds = 150;
    private CancellationToken Ct => _deadline.Token;

    public async Task InitializeAsync()
    {
        string files = Directory.CreateDirectory(Path.Combine(_root, "files")).FullName;
        _crawlerConfig = new FileCrawlerConfiguration
        {
            CrawlerId = Guid.NewGuid(),
            Name = "Hybrid regression files",
            RootPath = files,
            IncludedExtensions = [".txt"],
            MaxConcurrentFiles = 1,
            MaxFileSizeMB = 1
        };
        _parentIndex = _session.NewIndexUid("hybrid-files");
        _chunkIndex = _session.NewIndexUid("hybrid-file-chunks");
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        _provider = builder.Build();
        _provider.MapPost("/embed", EmbedAsync);
        await _provider.StartAsync(Ct);

        await using var services = CreateServices();
        await using var db = await services.GetRequiredService<IDbContextFactory<LanternDbContext>>().CreateDbContextAsync(Ct);
        await db.Database.MigrateAsync(Ct);
        await services.GetRequiredService<IDocumentIndexingService>().EnsureIndexAsync(Ct);
        await services.GetRequiredService<IChunkIndexingService>().EnsureIndexAsync(Ct);
        var embedder = services.GetRequiredService<EmbedderConfigurationService>();
        string endpoint = $"{_provider.Urls.Single()}/embed";
        await embedder.ConfigureEmbedderAsync(endpoint, Ct);
        output.WriteLine($"REST embedder {Embedder} at {endpoint}, 384 dimensions, one provider worker.");
        using var probe = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        probe.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            await embedder.VerifyConnectionAsync(probe.Token);
            Assert.True(_requestId > 0, "Meilisearch did not contact the REST embedder during its semantic search probe.");
        }
        catch (Exception ex) when (ex is MeilisearchApiError or MeilisearchCommunicationError or OperationCanceledException)
        {
            throw new InvalidOperationException(
                $"Meilisearch could not verify the fixture embedder at {endpoint}. The engine needs access to the runner's loopback; provider requests observed: {_requestId}.", ex);
        }
    }

    private ServiceProvider CreateServices(int unobservableTimeoutSeconds = 120)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Meilisearch:IndexName"] = _parentIndex,
            ["Meilisearch:TaskPollIntervalMilliseconds"] = "100",
            ["Meilisearch:CrawlTaskNoProgressTimeoutSeconds"] = "10",
            ["Meilisearch:CrawlTaskUnobservableTimeoutSeconds"] = unobservableTimeoutSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["HybridSearch:Enabled"] = "true",
            ["HybridSearch:EmbedderName"] = Embedder,
            ["HybridSearch:ChunkIndexName"] = _chunkIndex,
            ["FileCrawling:QueueCapacity"] = "2",
            ["FileCrawling:HybridReadinessTimeoutSeconds"] = "1"
        }).Build();
        return new ServiceCollection().AddLogging(b => b.AddConsole().SetMinimumLevel(LogLevel.Warning)
            .AddFilter(typeof(MeilisearchIndexingService).FullName, LogLevel.Debug))
            .AddDbContextFactory<LanternDbContext>(o => o.UseSqlite($"Data Source={Path.Combine(_root, "crawl.db")};Pooling=False"))
            .AddLanternInfrastructure(config).AddLanternCrawling(config)
            .AddSingleton<IMeilisearchClientFactory>(new TestMeilisearchClientFactory(_session.Client, _session.Http))
            .AddSingleton(_ =>
            {
                var readiness = new HybridSearchReadiness();
                readiness.CompleteIndexingSetup();
                return readiness;
            }).BuildServiceProvider();
    }

    private async Task EmbedAsync(HttpContext context)
    {
        int requestId = Interlocked.Increment(ref _requestId);
        Stopwatch elapsed = Stopwatch.StartNew();
        output.WriteLine($"Provider request {requestId} received at {DateTimeOffset.UtcNow:O}.");
        try
        {
            using var body = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted);
            string text = body.RootElement.GetProperty("text").GetString()!;
            await _providerSlot.WaitAsync(context.RequestAborted);
            try
            {
                output.WriteLine($"Provider request {requestId} acquired the worker after {elapsed.Elapsed}.");
                if (text.Contains("fixtureproviderfailure", StringComparison.Ordinal))
                {
                    context.Response.StatusCode = StatusCodes.Status400BadRequest;
                    await context.Response.WriteAsJsonAsync(new { error = "permanent fixture provider failure" }, context.RequestAborted);
                    return;
                }
                if (text.Contains("fixtureindexedcontent", StringComparison.Ordinal))
                {
                    Interlocked.Increment(ref _embeddingCalls);
                    _embeddingStarted.TrySetResult();
                    await Task.Delay(_embeddingDelayMilliseconds, context.RequestAborted);
                    if (_releaseEmbedding is { } release) await release.Task.WaitAsync(context.RequestAborted);
                }
                if (text.Contains("fixturequeueblocker", StringComparison.Ordinal))
                {
                    _queueBlockerStarted.TrySetResult();
                    await _releaseQueueBlocker!.Task.WaitAsync(context.RequestAborted);
                }
                float[] vector = new float[384];
                vector[0] = 1;
                await context.Response.WriteAsJsonAsync(new { embedding = vector }, context.RequestAborted);
                await context.Response.CompleteAsync();
            }
            finally { _providerSlot.Release(); }
        }
        finally
        {
            output.WriteLine($"Provider request {requestId} finished after {elapsed.Elapsed}, status {context.Response.StatusCode}, aborted {context.RequestAborted.IsCancellationRequested}.");
        }
    }

    private async Task<string> WriteFileAsync(int number, string content = "fixtureindexedcontent")
    {
        string path = Path.Combine(_crawlerConfig.RootPath, $"file-{number:D2}.txt");
        await File.WriteAllTextAsync(path, $"{content} in document {number}.", Ct);
        return path;
    }

    private string DocumentId(string path) => DocumentIdentity.Generate("file", _crawlerConfig.CrawlerId.ToString(), path);

    private async Task AssertStoredAsync(IEnumerable<string> paths)
    {
        foreach (string path in paths)
        {
            string id = DocumentId(path);
            JsonElement parent = await _session.Http.GetFromJsonAsync<JsonElement>($"indexes/{_parentIndex}/documents/{id}?retrieveVectors=true", Ct);
            Assert.False(MeilisearchChunkIndexingService.HasValidVector(parent, Embedder));
            string chunkId = ChunkIdentity.Generate(id, 0);
            JsonElement chunk = await _session.Http.GetFromJsonAsync<JsonElement>($"indexes/{_chunkIndex}/documents/{chunkId}?retrieveVectors=true", Ct);
            Assert.True(MeilisearchChunkIndexingService.HasValidVector(chunk, Embedder));
        }
    }

    private static void AssertCrawl(FileCrawlResult result, int indexed, int unchanged)
    {
        Assert.True(result.Status == CrawlStatus.Completed, string.Join(Environment.NewLine, result.Errors));
        Assert.Equal(indexed + unchanged, result.DiscoveredFiles);
        Assert.Equal(result.DiscoveredFiles, result.CompletedFiles);
        Assert.Equal(indexed, result.IndexedOrUpdatedFiles);
        Assert.Equal(unchanged, result.UnchangedFiles);
        Assert.Equal(0, result.FailedFiles);
        Assert.Equal(0, result.CanceledFiles);
        Assert.Equal(0, result.SkippedFiles);
        Assert.Equal(0, result.DeletedFiles);
    }

    [Fact]
    public async Task NineteenHealthyEmbeddingsDrainWithOneWorkerAndRepeatWithoutInference()
    {
        _embeddingDelayMilliseconds = 5000;
        string[] paths = await Task.WhenAll(Enumerable.Range(0, 19).Select(i => WriteFileAsync(i)));
        await using var services = CreateServices();
        var crawler = services.GetRequiredService<IFileCrawler>();
        Stopwatch elapsed = Stopwatch.StartNew();
        var chunks = _session.Client.Index(_chunkIndex);
        _releaseQueueBlocker = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskInfo blocker = await chunks.AddDocumentsAsync(
            new[] { new SearchChunk { Id = "queue-blocker", DocumentId = "queue-blocker", Title = "Queue blocker", Content = "fixturequeueblocker" } },
            cancellationToken: Ct);
        await _queueBlockerStarted.Task.WaitAsync(Ct);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        Task<FileCrawlResult> crawl = crawler.CrawlAsync(_crawlerConfig, cancel.Token);
        try
        {
            while (true)
            {
                var queued = await _session.Client.GetTasksAsync(new Meilisearch.QueryParameters.TasksQuery
                {
                    IndexUids = [_parentIndex],
                    Statuses = [TaskInfoStatus.Enqueued],
                    Limit = 1
                }, Ct);
                if (queued.Results.Any())
                    break;
                Assert.False(crawl.IsCompleted, "The crawl ended before submitting parent work behind the blocker.");
                await Task.Delay(100, Ct);
            }
            await Task.Delay(TimeSpan.FromSeconds(10.5), Ct);
        }
        catch
        {
            await cancel.CancelAsync();
            await crawl;
            throw;
        }
        finally { _releaseQueueBlocker.TrySetResult(); }
        AssertCrawl(await crawl, 19, 0);
        await _session.WaitForSuccessAsync(blocker, Ct);
        await _session.WaitForSuccessAsync(await chunks.DeleteOneDocumentAsync("queue-blocker", Ct), Ct);
        Assert.True(elapsed.Elapsed > TimeSpan.FromSeconds(90));
        await AssertStoredAsync(paths);
        Assert.Equal(19, _embeddingCalls);
        var tasks = await _session.Client.GetTasksAsync(new Meilisearch.QueryParameters.TasksQuery
        {
            IndexUids = [_parentIndex, _chunkIndex],
            Types = [TaskInfoType.DocumentAdditionOrUpdate],
            Limit = 100
        }, Ct);
        Assert.Contains(tasks.Results, task => task.IndexUid == _parentIndex &&
            task.StartedAt - task.EnqueuedAt > TimeSpan.FromSeconds(10));

        var hybrid = await _session.Client.Index(_chunkIndex).SearchAsync<JsonElement>("hybrid lookup",
            new SearchQuery { Limit = 20, Hybrid = new HybridSearch { Embedder = Embedder, SemanticRatio = 1 } }, Ct);
        Assert.Equal(19, hybrid.Hits.Select(hit => hit.GetProperty("documentId").GetString()).Distinct().Count());
        AssertCrawl(await crawler.CrawlAsync(_crawlerConfig, Ct), 0, 19);
        Assert.Equal(19, _embeddingCalls);
    }

    [Fact]
    public async Task RestartRecoversSeventeenParentOnlyFilesAndPreservesTheTwoValidVectors()
    {
        string[] paths = await Task.WhenAll(Enumerable.Range(0, 2).Select(i => WriteFileAsync(i)));
        await using (var before = CreateServices())
        {
            AssertCrawl(await before.GetRequiredService<IFileCrawler>().CrawlAsync(_crawlerConfig, Ct), 2, 0);
            var parents = before.GetRequiredService<IDocumentIndexingService>();
            var states = before.GetRequiredService<ICrawlStateRepository>();
            foreach (int number in Enumerable.Range(2, 17))
            {
                string path = await WriteFileAsync(number);
                FileInfo file = new(path);
                string id = DocumentId(path);
                await parents.UpsertAsync(DocumentNormalizer.Normalize(new SearchDocument
                {
                    SourceId = _crawlerConfig.CrawlerId.ToString(),
                    SourceType = "file",
                    Path = path,
                    Title = Path.GetFileNameWithoutExtension(file.Name),
                    Content = await File.ReadAllTextAsync(path, Ct),
                    ModifiedAt = file.LastWriteTimeUtc,
                    Extension = file.Extension,
                    Size = file.Length
                }), Ct);
                await states.SaveAsync(new FileState
                {
                    CrawlerId = _crawlerConfig.CrawlerId,
                    DocumentId = id,
                    CanonicalPath = path,
                    FileSize = file.Length,
                    LastWriteTimeUtc = file.LastWriteTimeUtc,
                    SyncStatus = CrawlSyncStatus.ParentIndexed
                }, Ct);
                Assert.Equal(0, (await _session.Client.Index(_chunkIndex).GetDocumentsAsync<JsonElement>(
                    new Meilisearch.QueryParameters.DocumentsQuery { Filter = $"documentId = \"{id}\"" }, Ct)).Total);
            }
        }
        await AssertStoredAsync(paths);
        await using var after = CreateServices();
        AssertCrawl(await after.GetRequiredService<IFileCrawler>().CrawlAsync(_crawlerConfig, Ct), 17, 2);
        await AssertStoredAsync(Directory.GetFiles(_crawlerConfig.RootPath));
        Assert.Equal(19, _embeddingCalls);
        Assert.Equal(19, (await _session.Client.Index(_chunkIndex).GetStatsAsync(Ct)).NumberOfDocuments);
        var parentWrites = await _session.Client.GetTasksAsync(new Meilisearch.QueryParameters.TasksQuery
        {
            IndexUids = [_parentIndex],
            Types = [TaskInfoType.DocumentAdditionOrUpdate],
            Limit = 100
        }, Ct);
        Assert.Equal(19, parentWrites.Results.Count());
    }

    [Fact]
    public async Task CrawlRepairsMissingParentMissingChunkAndExplicitlyEmptyVector()
    {
        string[] paths = await Task.WhenAll(Enumerable.Range(0, 4).Select(i => WriteFileAsync(i)));
        await using var services = CreateServices();
        var crawler = services.GetRequiredService<IFileCrawler>();
        AssertCrawl(await crawler.CrawlAsync(_crawlerConfig, Ct), 4, 0);
        await _session.WaitForSuccessAsync(await _session.Client.Index(_parentIndex).DeleteOneDocumentAsync(DocumentId(paths[0])), Ct);
        var chunks = _session.Client.Index(_chunkIndex);
        await _session.WaitForSuccessAsync(await chunks.DeleteOneDocumentAsync(ChunkIdentity.Generate(DocumentId(paths[1]), 0)), Ct);
        string emptyId = ChunkIdentity.Generate(DocumentId(paths[2]), 0);
        using HttpResponseMessage response = await _session.Http.PutAsJsonAsync($"indexes/{_chunkIndex}/documents", new[]
        {
            new { id = emptyId, _vectors = new Dictionary<string, object> { [Embedder] = new { regenerate = false, embeddings = Array.Empty<float[]>() } } }
        }, Ct);
        response.EnsureSuccessStatusCode();
        await _session.WaitForSuccessAsync((await response.Content.ReadFromJsonAsync<TaskInfo>(Ct))!, Ct);
        JsonElement empty = await _session.Http.GetFromJsonAsync<JsonElement>($"indexes/{_chunkIndex}/documents/{emptyId}?retrieveVectors=true", Ct);
        Assert.False(MeilisearchChunkIndexingService.HasValidVector(empty, Embedder));

        AssertCrawl(await crawler.CrawlAsync(_crawlerConfig, Ct), 3, 1);
        Assert.Equal(6, _embeddingCalls);
        await AssertStoredAsync(paths);

        // File timestamp and byte count alone cannot prove the stored text is current.
        DateTime lastWrite = File.GetLastWriteTimeUtc(paths[3]);
        await File.WriteAllTextAsync(paths[3], "fixtureindexedcontent in document 9.", Ct);
        File.SetLastWriteTimeUtc(paths[3], lastWrite);
        AssertCrawl(await crawler.CrawlAsync(_crawlerConfig, Ct), 1, 3);
        Assert.Equal(7, _embeddingCalls);
        await AssertStoredAsync(paths);

        string parentId = DocumentId(paths[3]);
        await _session.WaitForSuccessAsync(await chunks.AddDocumentsAsync(new[]
        {
            new SearchChunk { Id = ChunkIdentity.Generate(parentId, 4), DocumentId = parentId, Title = "Old passage", Content = "Obsolete body" }
        }, cancellationToken: Ct), Ct);
        AssertCrawl(await crawler.CrawlAsync(_crawlerConfig, Ct), 1, 3);
        Assert.Equal(7, _embeddingCalls);
        Assert.Equal(4, (await chunks.GetStatsAsync(Ct)).NumberOfDocuments);
    }

    [Fact]
    public async Task CancellationPreservesTheSubmittedChunkTaskForRestart()
    {
        string path = await WriteFileAsync(0);
        _releaseEmbedding = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int uid;
        await using (var before = CreateServices())
        {
            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            Task<FileCrawlResult> crawl = before.GetRequiredService<IFileCrawler>().CrawlAsync(_crawlerConfig, cancel.Token);
            try
            {
                Task first = await Task.WhenAny(_embeddingStarted.Task, crawl).WaitAsync(Ct);
                if (first == crawl)
                    Assert.Fail($"The crawl stopped before inference began. {string.Join(Environment.NewLine, (await crawl).Errors)}");
            }
            finally
            {
                await cancel.CancelAsync();
                await crawl;
            }
            var result = await crawl;
            Assert.Equal(CrawlStatus.Canceled, result.Status);
            Assert.Equal(1, result.CanceledFiles);
            var state = await before.GetRequiredService<ICrawlStateRepository>().FindAsync(_crawlerConfig.CrawlerId, path, Ct);
            uid = Assert.IsType<int>(state?.PendingMeilisearchTaskUid);
        }
        _releaseEmbedding.SetResult();
        await using var after = CreateServices();
        AssertCrawl(await after.GetRequiredService<IFileCrawler>().CrawlAsync(_crawlerConfig, Ct), 1, 0);
        Assert.Equal(TaskInfoStatus.Succeeded, (await _session.Client.GetTaskAsync(uid, Ct)).Status);
        Assert.Equal(1, _embeddingCalls);
        await AssertStoredAsync([path]);
        var chunkWrites = await _session.Client.GetTasksAsync(new Meilisearch.QueryParameters.TasksQuery
        {
            IndexUids = [_chunkIndex],
            Types = [TaskInfoType.DocumentAdditionOrUpdate]
        }, Ct);
        Assert.Equal(uid, Assert.Single(chunkWrites.Results).Uid);
    }

    [Fact]
    public async Task PermanentProviderFailureIsReportedFromTheChunkTask()
    {
        await WriteFileAsync(0, "fixtureproviderfailure");
        await using var services = CreateServices();
        FileCrawlResult result = await services.GetRequiredService<IFileCrawler>().CrawlAsync(_crawlerConfig, Ct);
        Assert.Equal(CrawlStatus.CompletedWithErrors, result.Status);
        Assert.Equal(1, result.FailedFiles);
        Assert.Contains("vector_embedding_error", Assert.Single(result.Errors));
    }

    [Fact]
    public async Task HealthyInferenceCanRemainProcessingBeyondTenSeconds()
    {
        string path = await WriteFileAsync(0);
        _embeddingDelayMilliseconds = 12_000;
        _releaseEmbedding = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var services = CreateServices();
        Task<FileCrawlResult> crawl = services.GetRequiredService<IFileCrawler>().CrawlAsync(_crawlerConfig, Ct);
        try
        {
            Assert.Same(_embeddingStarted.Task, await Task.WhenAny(_embeddingStarted.Task, crawl).WaitAsync(Ct));
            await Task.Delay(TimeSpan.FromSeconds(10.5), Ct);
            var active = await _session.Client.GetTasksAsync(new Meilisearch.QueryParameters.TasksQuery
            {
                IndexUids = [_chunkIndex],
                Statuses = [TaskInfoStatus.Processing]
            }, Ct);
            Assert.Single(active.Results);
        }
        finally
        {
            _releaseEmbedding.TrySetResult();
            await crawl;
        }
        AssertCrawl(await crawl, 1, 0);
        await AssertStoredAsync([path]);
    }

    [Fact]
    public async Task StalledInferenceRetainsTaskAndCleanupLetsAnotherIndexStart()
    {
        string path = await WriteFileAsync(0);
        _releaseEmbedding = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var services = CreateServices(unobservableTimeoutSeconds: 3);
        FileCrawlResult result = await services.GetRequiredService<IFileCrawler>().CrawlAsync(_crawlerConfig, Ct);
        Assert.Contains("index_task_progress_unknown", Assert.Single(result.Errors));
        var state = await services.GetRequiredService<ICrawlStateRepository>().FindAsync(_crawlerConfig.CrawlerId, path, Ct);
        int uid = Assert.IsType<int>(state?.PendingMeilisearchTaskUid);
        Assert.Equal(TaskInfoStatus.Processing, (await _session.Client.GetTaskAsync(uid, Ct)).Status);

        await using var next = new MeilisearchTestSession();
        string unrelated = next.NewIndexUid("queued-during-interruption");
        TaskInfo queued = await next.Client.CreateIndexAsync(unrelated, "id", Ct);
        Assert.Equal(TaskInfoStatus.Enqueued, (await next.Client.GetTaskAsync(queued.TaskUid, Ct)).Status);
        await DisposeSessionAsync();
        await next.WaitForSuccessAsync(queued, Ct);
        Assert.Contains((await next.Client.GetTaskAsync(uid, Ct)).Status,
            new[] { TaskInfoStatus.Succeeded, TaskInfoStatus.Canceled });
        var missing = await Assert.ThrowsAsync<MeilisearchApiError>(() => next.Client.GetIndexAsync(_chunkIndex, Ct));
        Assert.Equal("index_not_found", missing.Code);
        string index = next.NewIndexUid("after-interruption");
        await next.WaitForSuccessAsync(await next.Client.CreateIndexAsync(index, "id", Ct), Ct);
    }

    private ValueTask DisposeSessionAsync()
    {
        _releaseQueueBlocker?.TrySetResult();
        _releaseEmbedding?.TrySetResult();
        return _session.DisposeAsync();
    }

    public async Task DisposeAsync()
    {
        await _deadline.CancelAsync();
        try { await DisposeSessionAsync(); }
        finally
        {
            if (_provider is not null) await _provider.DisposeAsync();
            _deadline.Dispose();
            _providerSlot.Dispose();
            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }
    }
}
