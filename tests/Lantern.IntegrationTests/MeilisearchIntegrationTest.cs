using Meilisearch;

namespace Lantern.IntegrationTests;

/// <summary>
/// Integration tests for Meilisearch connectivity.
///
/// These tests require a running Meilisearch instance.
/// Requires MEILI_MASTER_KEY for an isolated test instance.
/// Optionally set MEILI_HOST (default: http://localhost:7700).
/// </summary>
[Trait("Category", "Integration")]
public sealed class MeilisearchIntegrationTest : IAsyncLifetime
{
    private readonly string IndexUid = $"integration-test-{Guid.NewGuid():N}";
    private const double TimeoutMs = 30_000;

    private readonly string _masterKey;
    private readonly string _host;
    private MeilisearchClient? _client;

    public MeilisearchIntegrationTest()
    {
        _masterKey = MeilisearchTestSettings.RequireMasterKey();
        _host = MeilisearchTestSettings.Host;
    }

    public Task InitializeAsync()
    {
        _client = new MeilisearchClient(_host, _masterKey);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        if (_client != null)
            await _client.DeleteTestIndexAsync(IndexUid);
    }

    [Fact]
    public async Task Meilisearch_IsHealthy()
    {

        MeiliSearchHealth health = await _client!.HealthAsync();
        Assert.Equal("available", health.Status);
    }

    [Fact]
    public async Task IndexDocumentsAndSearch_ReturnsExpectedResults()
    {

        // Create index
        TaskInfo createTask = await _client!.CreateIndexAsync(IndexUid, "id");
        TaskResource createResult = await _client.WaitForTaskAsync(createTask.TaskUid, timeoutMs: TimeoutMs);
        Assert.Equal(TaskInfoStatus.Succeeded, createResult.Status);

        Meilisearch.Index index = _client.Index(IndexUid);

        // Index documents
        TestDocument[] documents = new[]
        {
            new TestDocument { Id = 1, Title = "Lantern Introduction",  Content = "Lantern is a lightweight full-text search platform." },
            new TestDocument { Id = 2, Title = "Document Extraction",   Content = "PDF and Office documents can be indexed." },
            new TestDocument { Id = 3, Title = "Web Crawling",          Content = "Website content can be discovered and searched." },
        };

        TaskInfo addTask = await index.AddDocumentsAsync(documents);
        TaskResource addResult = await _client.WaitForTaskAsync(addTask.TaskUid, timeoutMs: TimeoutMs);
        Assert.Equal(TaskInfoStatus.Succeeded, addResult.Status);

        // Search
        ISearchable<TestDocument> results = await index.SearchAsync<TestDocument>("lightweight");

        Assert.NotNull(results);
        Assert.NotEmpty(results.Hits);
        Assert.Contains(results.Hits, h => h.Id == 1);
    }

    [Fact]
    public async Task Search_ReturnsNoResults_ForUnknownTerm()
    {


        TaskInfo createTask = await _client!.CreateIndexAsync(IndexUid, "id");
        await _client.WaitForSuccessAsync(createTask);

        Meilisearch.Index index = _client.Index(IndexUid);

        TaskInfo addTask = await index.AddDocumentsAsync(new[]
        {
            new TestDocument { Id = 1, Title = "Only Document", Content = "Hello world." }
        });
        await _client.WaitForSuccessAsync(addTask);

        ISearchable<TestDocument> results = await index.SearchAsync<TestDocument>("zzzznonexistentterm");

        Assert.NotNull(results);
        Assert.Empty(results.Hits);
    }

    [Fact]
    public async Task DeleteIndex_Succeeds()
    {

        // Create then delete
        TaskInfo createTask = await _client!.CreateIndexAsync(IndexUid, "id");
        await _client.WaitForSuccessAsync(createTask);

        TaskInfo deleteTask = await _client.DeleteIndexAsync(IndexUid);
        TaskResource deleteResult = await _client.WaitForTaskAsync(deleteTask.TaskUid, timeoutMs: TimeoutMs);

        Assert.Equal(TaskInfoStatus.Succeeded, deleteResult.Status);
    }


    private sealed class TestDocument
    {
        public int Id { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Content { get; set; } = string.Empty;
    }
}
