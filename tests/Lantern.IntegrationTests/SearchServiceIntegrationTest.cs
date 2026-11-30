using Lantern.Core.Search;
using Lantern.Infrastructure.Search;
using Meilisearch;
using Microsoft.Extensions.Logging.Abstractions;

namespace Lantern.IntegrationTests;

/// <summary>
/// Integration tests for MeilisearchSearchService.
///
/// Requires a running Meilisearch instance.
/// Requires MEILI_MASTER_KEY for an isolated test instance.
/// Optionally set MEILI_HOST (default: http://localhost:7700).
/// </summary>
[Trait("Category", "Integration")]
public sealed class SearchServiceIntegrationTest : IAsyncLifetime
{
    private readonly string IndexName = $"searchservice-test-{Guid.NewGuid():N}";
    private readonly string _masterKey;
    private readonly string _host;
    private MeilisearchClient? _rawClient;

    public SearchServiceIntegrationTest()
    {
        _masterKey = MeilisearchTestSettings.RequireMasterKey();
        _host = MeilisearchTestSettings.Host;
    }

    public Task InitializeAsync()
    {
        _rawClient = new MeilisearchClient(_host, _masterKey);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        if (_rawClient != null)
            await _rawClient.DeleteTestIndexAsync(IndexName);
    }

    private MeilisearchSearchService CreateService()
    {
        MeilisearchOptions options = new MeilisearchOptions { Url = _host, IndexName = IndexName };
        MeilisearchClient client = new MeilisearchClient(_host, _masterKey);
        return new MeilisearchSearchService(new TestMeilisearchClientFactory(client), options, NullLogger<MeilisearchSearchService>.Instance);
    }

    private async Task EnsureIndexReadyAsync(IEnumerable<object> documents)
    {
        // Drop any leftover index
        TaskInfo create = await _rawClient!.CreateIndexAsync(IndexName, "id");
        await _rawClient!.WaitForSuccessAsync(create);

        Meilisearch.Index index = _rawClient.Index(IndexName);
        TaskInfo add = await index.AddDocumentsAsync(documents);
        await _rawClient!.WaitForSuccessAsync(add);
    }

    [Fact]
    public async Task SearchPageAsync_ValidQuery_ReturnsResults()
    {

        var docs = new[]
        {
            new { id = "s-001", title = "Lightweight Search", content = "Lantern is a lightweight full-text search platform.", url = (string?)null, sourcePath = (string?)null, documentType = "HTML" },
            new { id = "s-002", title = "Meilisearch Basics", content = "Meilisearch powers the search backend.", url = (string?)null, sourcePath = (string?)null, documentType = "HTML" },
        };
        await EnsureIndexReadyAsync(docs);

        MeilisearchSearchService service = CreateService();
        SearchPageResponse response = await service.SearchPageAsync("lightweight", 1);

        Assert.NotNull(response);
        Assert.NotEmpty(response.Items);
        Assert.Contains(response.Items, i => i.Id == "s-001");
        Assert.Equal("lightweight", response.Query);
        Assert.Equal(1, response.Page);
    }

    [Fact]
    public async Task SearchPageAsync_EmptyQuery_ReturnsEmptyResponse()
    {

        MeilisearchSearchService service = CreateService();

        SearchPageResponse response = await service.SearchPageAsync("", 1);

        Assert.NotNull(response);
        Assert.Empty(response.Items);
        Assert.Equal(0, response.TotalHits);
    }

    [Fact]
    public async Task SearchPageAsync_WhitespaceQuery_ReturnsEmptyResponse()
    {

        MeilisearchSearchService service = CreateService();
        SearchPageResponse response = await service.SearchPageAsync("   ", 1);

        Assert.NotNull(response);
        Assert.Empty(response.Items);
    }

    [Fact]
    public async Task SearchPageAsync_Pagination_SecondPageExists()
    {

        // Insert 15 documents all containing "platform"
        var docs = Enumerable.Range(1, 15).Select(i => new
        {
            id = $"p-{i:D3}",
            title = $"Document {i}",
            content = $"This is document number {i} about the platform.",
            url = (string?)null,
            sourcePath = (string?)null,
            documentType = "TXT"
        }).ToArray();
        await EnsureIndexReadyAsync(docs);

        MeilisearchSearchService service = CreateService();

        SearchPageResponse page1 = await service.SearchPageAsync("platform", 1);
        SearchPageResponse page2 = await service.SearchPageAsync("platform", 2);

        Assert.Equal(1, page1.Page);
        Assert.Equal(2, page2.Page);
        Assert.True(page1.TotalHits >= 15, $"Expected at least 15 hits, got {page1.TotalHits}");
        Assert.NotEmpty(page2.Items);

        // Ensure page 1 and page 2 have different items
        HashSet<string> page1Ids = page1.Items.Select(i => i.Id).ToHashSet();
        Assert.True(page2.Items.Any(i => !page1Ids.Contains(i.Id)),
            "Page 2 should contain items not present on page 1.");
    }
}
