using Meilisearch;

namespace Lantern.IntegrationTests;

[Trait("Category", "MeilisearchIntegration")]
public sealed class MeilisearchIntegrationTest : IAsyncLifetime
{
    private readonly MeilisearchTestSession _session = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync() => _session.DisposeAsync().AsTask();

    [Fact]
    public async Task Meilisearch_IsHealthy()
    {
        MeiliSearchHealth health = await _session.Client.HealthAsync();
        Assert.Equal("available", health.Status);
    }

    [Fact]
    public async Task IndexDocumentsAndSearch_ReturnsExpectedResults()
    {
        string uid = _session.NewIndexUid("connectivity");
        MeilisearchClient client = _session.Client;
        await _session.WaitForSuccessAsync(await client.CreateIndexAsync(uid, "id"));

        Meilisearch.Index index = client.Index(uid);

        // Index documents
        TestDocument[] documents = new[]
        {
            new TestDocument { Id = 1, Title = "Lantern Introduction",  Content = "Lantern is a lightweight full-text search platform." },
            new TestDocument { Id = 2, Title = "Document Extraction",   Content = "PDF and Office documents can be indexed." },
            new TestDocument { Id = 3, Title = "Web Crawling",          Content = "Website content can be discovered and searched." },
        };

        await _session.WaitForSuccessAsync(await index.AddDocumentsAsync(documents));

        // Search
        ISearchable<TestDocument> results = await index.SearchAsync<TestDocument>("lightweight");

        Assert.NotNull(results);
        Assert.NotEmpty(results.Hits);
        Assert.Contains(results.Hits, h => h.Id == 1);
    }

    [Fact]
    public async Task Search_ReturnsNoResults_ForUnknownTerm()
    {

        string uid = _session.NewIndexUid("connectivity");
        MeilisearchClient client = _session.Client;
        await _session.WaitForSuccessAsync(await client.CreateIndexAsync(uid, "id"));

        Meilisearch.Index index = client.Index(uid);

        TaskInfo addTask = await index.AddDocumentsAsync(new[]
        {
            new TestDocument { Id = 1, Title = "Only Document", Content = "Hello world." }
        });
        await _session.WaitForSuccessAsync(addTask);

        ISearchable<TestDocument> results = await index.SearchAsync<TestDocument>("zzzznonexistentterm");

        Assert.NotNull(results);
        Assert.Empty(results.Hits);
    }

    [Fact]
    public async Task DeleteIndex_Succeeds()
    {
        string uid = _session.NewIndexUid("connectivity");
        MeilisearchClient client = _session.Client;
        await _session.WaitForSuccessAsync(await client.CreateIndexAsync(uid, "id"));

        await _session.WaitForSuccessAsync(await client.DeleteIndexAsync(uid));
    }

    private sealed class TestDocument
    {
        public int Id { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Content { get; set; } = string.Empty;
    }
}
