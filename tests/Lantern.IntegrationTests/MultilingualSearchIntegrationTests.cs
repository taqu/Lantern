using System.Text;
using Lantern.Core.Administration;
using Lantern.Core.Crawling;
using Lantern.Core.Extraction;
using Lantern.Core.Search;
using Lantern.Crawling.Files;
using Lantern.Crawling.Web;
using Lantern.Infrastructure;
using Lantern.Infrastructure.Persistence;
using Lantern.Infrastructure.Search;
using Meilisearch;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Lantern.IntegrationTests;

[Trait("Category", "MeilisearchIntegration")]
public sealed class MultilingualSearchIntegrationTests : IAsyncLifetime
{
    private const string MixedText = "Light Light Probe 背景以外のオブジェクトには Light Probe を用いる";
    private const string BodyOnlyText = "Indirect illumination is calculated using light probes.";
    private const string RelatedText = "間接照明の計算には環境光の情報を使用する。";
    private const string UnrelatedText = "Collision detection and rigid body simulation.";

    private readonly MeilisearchTestSession _session = new();
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"lantern-multilingual-{Guid.NewGuid():N}");

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_directory);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        try
        {
            await _session.DisposeAsync();
        }
        finally
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public async Task KeywordSearchFindsContentBeyondTheOldCutoffWithHybridDisabled()
    {
        string indexName = _session.NewIndexUid("multilingual-documents");
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Meilisearch:IndexName"] = indexName,
            ["Meilisearch:TaskTimeoutSeconds"] = _session.Settings.TimeoutSeconds.ToString(),
            ["HybridSearch:Enabled"] = "false",
        }).Build();
        await using ServiceProvider services = new ServiceCollection()
            .AddLogging()
            .AddDbContextFactory<LanternDbContext>(o =>
                o.UseSqlite($"Data Source={Path.Combine(_directory, "lantern.db")};Pooling=False"))
            .AddLanternInfrastructure(configuration)
            .AddSingleton<IMeilisearchClientFactory>(new TestMeilisearchClientFactory(_session.Client))
            .BuildServiceProvider();
        var processing = services.GetRequiredService<IDocumentProcessingService>();
        var documents = services.GetRequiredService<MeilisearchIndexingService>();
        var chunks = services.GetRequiredService<IChunkIndexingService>();
        var fileStates = services.GetRequiredService<ICrawlStateRepository>();
        var categories = services.GetRequiredService<ICrawlerCategoryResolver>();
        var files = new FileSynchronizationService(processing, documents, chunks, fileStates, categories,
            NullLogger<FileSynchronizationService>.Instance);
        var urlStates = services.GetRequiredService<ICrawledUrlStateRepository>();
        var web = new WebContentSynchronizer(processing, documents, chunks, urlStates, categories,
            NullLogger<WebContentSynchronizer>.Instance);

        Guid crawler = Guid.NewGuid();
        Guid scan = Guid.NewGuid();
        string padding = string.Concat(Enumerable.Repeat("Rendering pipeline notes. ", 200));
        const string url = "https://example.test/gi.html";
        const string etag = "\"old-etag\"";
        const string bodyFilename = "architecture-appendix.md";
        string bodyPath = Path.Combine(_directory, bodyFilename);
        string longPadding = string.Concat(Enumerable.Repeat("x ", 70_000));
        await File.WriteAllTextAsync(bodyPath, $"# Rendering Architecture\n\n{longPadding}\n\n{BodyOnlyText}");
        var existingFile = new FileInfo(bodyPath);
        string existingId = DocumentIdentity.Generate("file", crawler.ToString(), bodyPath);

        await using (LanternDbContext db = await services.GetRequiredService<IDbContextFactory<LanternDbContext>>().CreateDbContextAsync())
        {
            await db.GetService<IMigrator>().MigrateAsync("20261127000000_AddPendingMeilisearchTask");
            // Rows are written with SQL matching the schema at that migration: the current repositories
            // also write columns added by later migrations (for example SourceLocationVersion).
            string crawlerText = crawler.ToString().ToUpperInvariant();
            string scanText = scan.ToString().ToUpperInvariant();
            string lastWrite = new DateTimeOffset(existingFile.LastWriteTimeUtc, TimeSpan.Zero).ToString("yyyy-MM-dd HH:mm:ss.FFFFFFFzzz", System.Globalization.CultureInfo.InvariantCulture);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO CrawlerDefinitions (Id, Name, CrawlerType, Enabled, CreatedAt, UpdatedAt)
                VALUES ({crawlerText}, 'migration fixture', 'file', 1, {lastWrite}, {lastWrite})
                """);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO CrawledFileStates (CrawlerId, DocumentId, CanonicalPath, FileSize, LastWriteTimeUtc, LastSeenScanId, LastIndexedAt, SyncStatus)
                VALUES ({crawlerText}, {existingId}, {bodyPath}, {existingFile.Length}, {lastWrite}, {scanText}, {lastWrite}, 'Indexed')
                """);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO CrawledUrlStates (CrawlerId, CanonicalUrl, ETag, LastSeenScanId, SyncStatus)
                VALUES ({crawlerText}, {url}, {etag}, {scanText}, 'Indexed')
                """);
            await documents.UpsertAsync(new SearchDocument
            {
                Id = existingId,
                SourceType = "file",
                SourceId = crawler.ToString(),
                Path = bodyPath,
                Title = "Rendering Architecture",
                Content = padding[..4096],
            });
            Assert.Empty((await services.GetRequiredService<ISearchService>().SearchPageAsync("Light", 1)).Items);
            await db.Database.MigrateAsync();
        }
        Assert.Null((await urlStates.FindAsync(crawler, url))!.ETag);

        foreach (var (name, title, text) in new[]
        {
            ("probe.md", "Light Probe", MixedText),
            (bodyFilename, "Rendering Architecture", BodyOnlyText),
            ("physics.md", "Physics Simulation", UnrelatedText)
        })
        {
            string path = Path.Combine(_directory, name);
            if (path != bodyPath)
                await File.WriteAllTextAsync(path, $"# {title}\n\n{padding}\n\n{text}");
            var file = new FileInfo(path);
            var outcome = await files.SyncAsync(new DiscoveredFile(path, file.Length, file.LastWriteTimeUtc), crawler, scan, default);
            Assert.Equal(path == bodyPath ? FileSyncOutcome.Updated : FileSyncOutcome.Indexed, outcome.Outcome);
            var state = await fileStates.FindAsync(crawler, path);
            Assert.NotNull(state);
            Assert.Equal(CrawlSyncStatus.Indexed, state.SyncStatus);
            Assert.Null(state.PendingMeilisearchTaskUid);
        }

        string html = $"<html><head><title>Global Illumination</title></head><body><p>{padding}</p><p>{RelatedText}</p><p>Latewebtoken</p></body></html>";
        var webOutcome = await web.SyncAsync(url, Encoding.UTF8.GetBytes(html), "text/html", etag, null, crawler, scan, default);
        Assert.Equal(WebSyncOutcome.Updated, webOutcome.Outcome);

        var search = services.GetRequiredService<ISearchService>();
        foreach (string query in new[] { "Light", "lIgHt" })
        {
            SearchPageResponse page = await search.SearchPageAsync(query, 1);
            Assert.Equal(2, page.TotalHits);
            Assert.Equal(new[] { "Light Probe", "Rendering Architecture" }, page.Items.Select(hit => hit.Title).Order());
            var bodyMatch = Assert.Single(page.Items, hit => hit.Title == "Rendering Architecture");
            Assert.Equal(existingId, bodyMatch.Id);
            Assert.Contains("light probes", bodyMatch.Snippet);
            Assert.EndsWith(bodyFilename, bodyMatch.Path);
        }

        Assert.Equal("Light Probe", Assert.Single((await search.SearchPageAsync($"\"{MixedText}\"", 1)).Items).Title);
        Assert.Equal("Rendering Architecture", Assert.Single((await search.SearchPageAsync("appendix", 1)).Items).Title);
        Meilisearch.Index index = _session.Client.Index(indexName);
        var titleHits = await index.SearchAsync<SearchDocument>("Light", new SearchQuery { AttributesToSearchOn = ["title"] });
        Assert.Equal("Light Probe", Assert.Single(titleHits.Hits).Title);
        SearchDocument stored = await index.GetDocumentAsync<SearchDocument>(existingId);
        Assert.Equal($"Rendering Architecture\n{longPadding.TrimEnd()}\n{BodyOnlyText}", stored.Content);
        Assert.Equal("Global Illumination", Assert.Single((await search.SearchPageAsync("Latewebtoken", 1)).Items).Title);
        Assert.Equal("Global Illumination", Assert.Single((await search.SearchPageAsync("間接照明", 1)).Items).Title);
    }

    [Fact]
    [Trait("Category", "Embedding")]
    [Trait("Category", "HybridIndexing")]
    public async Task ChunkKeywordSearchDeduplicatesAndPaginatesWithMissingVectors()
    {
        string indexName = _session.NewIndexUid("multilingual-chunks");
        const string embedder = "fixture";
        var factory = new TestMeilisearchClientFactory(_session.Client);
        var options = new MeilisearchOptions { TaskTimeoutSeconds = _session.Settings.TimeoutSeconds };
        var hybrid = new HybridSearchOptions { Enabled = true, ChunkIndexName = indexName, EmbedderName = embedder };
        await new MeilisearchChunkIndexingService(factory, Options.Create(options), Options.Create(hybrid),
            NullLogger<MeilisearchChunkIndexingService>.Instance).EnsureIndexAsync();

        Meilisearch.Index index = _session.Client.Index(indexName);
        await _session.WaitForSuccessAsync(await index.UpdateEmbeddersAsync(new Dictionary<string, Embedder>
        {
            [embedder] = new() { Source = EmbedderSource.UserProvided, Dimensions = 2 },
        }));
        var withoutVector = new Dictionary<string, float[]?> { [embedder] = null };
        var rows = Enumerable.Range(0, 12).SelectMany(i => new[]
        {
            new { id = $"chunk-{i}-a", documentId = $"doc-{i}", title = i == 0 ? "Light Probe" : "Rendering Architecture",
                content = i == 0 ? MixedText : BodyOnlyText, categoryIds = new[] { "rendering" }, _vectors = withoutVector },
            new { id = $"chunk-{i}-b", documentId = $"doc-{i}", title = "Notes",
                content = "Light", categoryIds = new[] { "rendering" }, _vectors = withoutVector }
        }).ToArray();
        await _session.WaitForSuccessAsync(await index.AddDocumentsAsync(rows));
        await _session.WaitForSuccessAsync(await index.AddDocumentsAsync(new[]
        {
            new { id = "related", documentId = "related", title = "Global Illumination", content = RelatedText,
                categoryIds = new[] { "rendering" }, _vectors = new Dictionary<string, float[]> { [embedder] = [1, 0] } },
            new { id = "unrelated", documentId = "unrelated", title = "Physics Simulation", content = UnrelatedText,
                categoryIds = new[] { "other" }, _vectors = new Dictionary<string, float[]> { [embedder] = [0, 1] } },
        }));

        var search = new MeilisearchSearchService(factory, options, NullLogger<MeilisearchSearchService>.Instance,
            hybridOptions: hybrid);
        var filter = new SearchFilters(CategoryKey: "rendering");
        var first = await search.SearchChunksPageAsync("Light", 1, SearchMode.Keyword, filter);
        var second = await search.SearchChunksPageAsync("Light", 2, SearchMode.Keyword, filter);
        Assert.True(first.HasNextPage);
        Assert.False(second.HasNextPage);
        Assert.Equal(10, first.Items.Count);
        Assert.Equal(2, second.Items.Count);
        Assert.Equal(12, first.Items.Concat(second.Items).Select(item => item.Id).Distinct().Count());
        Assert.Equal("doc-0", Assert.Single((await search.SearchChunksPageAsync($"\"{MixedText}\"", 1, SearchMode.Keyword)).Items).Id);

        var query = new SearchQuery { Filter = "categoryIds = 'rendering'", Distinct = "documentId", Limit = 30 };
        var lexical = await index.SearchAsync<SearchChunk>("Light", query);
        query.Hybrid = new HybridSearch { Embedder = embedder, SemanticRatio = 0 };
        var ratioZero = await index.SearchAsync<SearchChunk>("Light", query);
        Assert.Equal(lexical.Hits.Select(hit => hit.Id), ratioZero.Hits.Select(hit => hit.Id));
        Assert.Equal(lexical.Hits.Select(hit => hit.DocumentId), first.Items.Concat(second.Items).Select(item => item.Id));

        query.Vector = [1, 0];
        query.Hybrid.SemanticRatio = 0.5;
        var combined = await index.SearchAsync<SearchChunk>("Light", query);
        Assert.Contains(combined.Hits, hit => hit.DocumentId == "related");
        Assert.Contains(combined.Hits, hit => hit.DocumentId == "doc-0");
        Assert.DoesNotContain(combined.Hits, hit => hit.DocumentId == "unrelated");
        query.Hybrid.SemanticRatio = 1;
        var semantic = await index.SearchAsync<SearchChunk>("Light", query);
        Assert.Contains(semantic.Hits, hit => hit.DocumentId == "related");
        query.Limit = 1;
        var vectorOnly = await index.SearchAsync<SearchChunk>("", query);
        Assert.Equal("related", Assert.Single(vectorOnly.Hits).DocumentId);
    }
}
