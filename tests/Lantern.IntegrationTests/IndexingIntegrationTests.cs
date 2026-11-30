using Lantern.Core.Search;
using Lantern.Infrastructure.Search;
using Meilisearch;
using Microsoft.Extensions.Logging.Abstractions;

namespace Lantern.IntegrationTests;

[Trait("Category", "Integration")]
public sealed class IndexingIntegrationTests : IAsyncLifetime
{
    private readonly string _name = $"lantern-phase2-test-{Guid.NewGuid():N}";
    private readonly string _key = MeilisearchTestSettings.RequireMasterKey();
    private MeilisearchClient _client = null!;
    private MeilisearchIndexingService _service = null!;

    public Task InitializeAsync()
    {
        _client = new(MeilisearchTestSettings.Host, _key);
        _service = new(new TestMeilisearchClientFactory(_client), new MeilisearchOptions { IndexName = _name, MaxDocumentsPerBatch = 2 }, NullLogger<MeilisearchIndexingService>.Instance);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        if (_client != null)
            await _client.DeleteTestIndexAsync(_name);
    }

    private static SearchDocument Doc(int i, string content = "日本語 lantern foundation") => new()
    {
        SourceId = "test",
        SourceType = "web",
        Uri = $"https://example.com/{i}",
        Title = $"Document {i}",
        Content = content,
        MimeType = "text/html",
        Size = 100
    };

    [Fact]
    public async Task ConfigureUpsertSearchUpdateDeleteAndRebuild()
    {
        await _service.EnsureIndexAsync();
        await _service.EnsureIndexAsync();
        Meilisearch.Index index = await _client.GetIndexAsync(_name);
        Assert.Equal("id", index.PrimaryKey);
        Settings settings = await index.GetSettingsAsync();
        Assert.Equal(new[] { "title", "content" }, settings.SearchableAttributes);
        Assert.Equal(new[] { "indexedAt", "modifiedAt", "size" }, settings.SortableAttributes!.Order());
        Assert.Equal(5, settings.FilterableAttributes!.Count());
        await _service.UpsertAsync(Doc(0));
        MeilisearchIndexingService reinitialize = new MeilisearchIndexingService(new TestMeilisearchClientFactory(_client), new MeilisearchOptions { IndexName = _name }, NullLogger<MeilisearchIndexingService>.Instance);
        await reinitialize.EnsureIndexAsync();
        Assert.Equal(1L, (await index.GetStatsAsync()).NumberOfDocuments);
        await _service.UpsertBatchAsync(Enumerable.Range(1, 5).Select(i => Doc(i)));
        await _service.UpsertAsync(Doc(0, "replacement content"));
        Assert.Equal(6L, (await index.GetStatsAsync()).NumberOfDocuments);
        Core.Administration.SearchEngineStatus health = await new MeilisearchHealthService(new TestMeilisearchClientFactory(_client), new MeilisearchOptions { IndexName = _name }).GetAsync(true);
        Assert.True(health.Available);
        Assert.Equal(6L, health.DocumentCount);
        Assert.Equal(_name, health.IndexName);
        ISearchable<SearchDocument> found = await index.SearchAsync<SearchDocument>("replacement");
        SearchDocument hit = Assert.Single(found.Hits);
        Assert.Equal("test", hit.SourceId);
        Assert.Equal("https://example.com/0", hit.Uri);
        Assert.Equal("web", hit.SourceType);
        Assert.Equal("text/html", hit.MimeType);
        MeilisearchOptions searchOpts = new MeilisearchOptions { Url = MeilisearchTestSettings.Host, IndexName = _name };
        MeilisearchSearchService search = new MeilisearchSearchService(new TestMeilisearchClientFactory(_client), searchOpts,
            NullLogger<MeilisearchSearchService>.Instance, _service);
        SearchPageResponse page = await search.SearchPageAsync("replacement", 1);
        Assert.Equal(hit.Uri, Assert.Single(page.Items).Url);
        Assert.Equal("test", page.Items[0].SourceId);
        Assert.Equal("text/html", page.Items[0].MimeType);
        await _service.DeleteAsync(hit.Id);
        await _service.DeleteAsync(hit.Id);
        await _service.DeleteBatchAsync(new[] { DocumentNormalizer.Normalize(Doc(1)).Id, DocumentNormalizer.Normalize(Doc(2)).Id });
        Assert.Equal(3L, (await index.GetStatsAsync()).NumberOfDocuments);
        await _service.RebuildAsync(new[] { Doc(10, "rebuilt corpus") });
        Assert.Equal(1L, (await index.GetStatsAsync()).NumberOfDocuments);
        Assert.Single((await index.SearchAsync<SearchDocument>("rebuilt")).Hits);
        // Force validation failure after at least one bounded batch has reached the temporary index.
        await Assert.ThrowsAsync<ArgumentException>(() => _service.RebuildAsync(new[] { Doc(20), Doc(21), Doc(22), new SearchDocument { Title = "", Content = "" } }));
        Assert.Single((await index.SearchAsync<SearchDocument>("rebuilt")).Hits);
        await _service.UpsertAsync(Doc(11));
        Assert.Equal(2L, (await index.GetStatsAsync()).NumberOfDocuments);
        ResourceResults<IEnumerable<Meilisearch.Index>> indexes = await _client.GetAllIndexesAsync();
        Assert.DoesNotContain(indexes.Results, i => i.Uid.StartsWith(_name + "-rebuild-", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FailedTaskIsReportedWithTaskIdentity()
    {
        await _service.EnsureIndexAsync();
        TaskInfo task = await _client.Index(_name).AddDocumentsAsync(new[] { new { id = "invalid id with spaces" } });
        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => _service.WaitAsync(task.TaskUid, "invalid document"));
        Assert.Contains(task.TaskUid.ToString(), error.Message);
        Assert.Contains("invalid_document_id", error.Message);
    }

    [Fact]
    public async Task CancellationDoesNotReportSuccess()
    {
        using CancellationTokenSource cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _service.UpsertAsync(Doc(0), cts.Token));
    }

    [Fact]
    public async Task EnsureIndexAsync_ExistingEmptyIndexWithNoPrimaryKey_AssignsPrimaryKeyAndSucceeds()
    {
        // Pre-create the index without a primary key (simulating a legacy or manually-created index)
        TaskInfo create = await _client.CreateIndexAsync(_name);
        await _service.WaitAsync(create.TaskUid, "create keyless index");
        Meilisearch.Index before = await _client.GetIndexAsync(_name);
        Assert.True(string.IsNullOrEmpty(before.PrimaryKey), "Precondition: index should have no primary key.");

        await _service.EnsureIndexAsync();

        Meilisearch.Index after = await _client.GetIndexAsync(_name);
        Assert.Equal("id", after.PrimaryKey);
    }

    [Fact]
    public async Task EnsureIndexAsync_ExistingIndexWithIncompatiblePrimaryKey_ThrowsIncompatibilityError()
    {
        TaskInfo create = await _client.CreateIndexAsync(_name, "url");
        await _service.WaitAsync(create.TaskUid, "create incompatible index");

        InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.EnsureIndexAsync());
        Assert.Contains("incompatible primary key", ex.Message);
        Assert.Contains("url", ex.Message);
    }
}
