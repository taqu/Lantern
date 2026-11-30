using Lantern.Core.Search;
using Lantern.Infrastructure.Search;
using Meilisearch;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Lantern.IntegrationTests;

/// <summary>
/// Integration tests for hybrid (semantic + keyword) search via MeilisearchSearchService.
///
/// Uses an isolated Meilisearch instance and, for embedding cases, a real REST embedder.
/// </summary>
[Collection(nameof(RealEmbeddingTests))]
public sealed class HybridSearchIntegrationTests : IAsyncLifetime
{
    private readonly string _masterKey;
    private readonly string _host;
    private IHost? _embeddingHost;

    private readonly string _docIndex;
    private readonly string _chunkIndex;

    private MeilisearchClient? _rawClient;
    private HybridSearchOptions _hybridOptions = null!;
    private MeilisearchOptions _meiliOptions = null!;
    private MeilisearchSearchService _service = null!;

    public HybridSearchIntegrationTests()
    {
        _masterKey = MeilisearchTestSettings.RequireMasterKey();
        _host = MeilisearchTestSettings.Host;

        string suffix = $"{Guid.NewGuid():N}";
        _docIndex = $"hybrid-test-docs-{suffix}";
        _chunkIndex = $"hybrid-test-chunks-{suffix}";
    }

    public Task InitializeAsync()
    {

        _rawClient = new MeilisearchClient(_host, _masterKey);
        _hybridOptions = new HybridSearchOptions
        {
            Enabled = true,
            EmbedderName = "test-embedder",
            ChunkIndexName = _chunkIndex,
            SemanticRatio = 0.5
        };
        _meiliOptions = new MeilisearchOptions
        {
            Url = _host,
            IndexName = _docIndex,
            TaskTimeoutSeconds = 60
        };
        _service = new MeilisearchSearchService(
            new TestMeilisearchClientFactory(_rawClient),
            _meiliOptions,
            NullLogger<MeilisearchSearchService>.Instance,
            hybridOptions: _hybridOptions);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        try
        {
            if (_rawClient == null) return;
            try
            {
                await _rawClient.DeleteTestIndexAsync(_chunkIndex);
            }
            finally
            {
                await _rawClient.DeleteTestIndexAsync(_docIndex);
            }
        }
        finally
        {
            if (_embeddingHost != null)
            {
                using (_embeddingHost)
                    await _embeddingHost.StopAsync();
            }
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private async Task EnsureChunkIndexWithDocumentsAsync(IReadOnlyList<SearchChunk> chunks)
    {
        TaskInfo create = await _rawClient!.CreateIndexAsync(_chunkIndex, "id");
        await _rawClient!.WaitForSuccessAsync(create);

        Meilisearch.Index index = _rawClient.Index(_chunkIndex);
        TaskInfo settings = await index.UpdateSettingsAsync(new Settings
        {
            SearchableAttributes = ["title", "sectionTitle", "content"],
            FilterableAttributes = ["documentId", "sourceId", "sourceType", "extension", "categoryIds"],
        });
        await _rawClient!.WaitForSuccessAsync(settings);

        if (chunks.Count > 0)
            await _rawClient.WaitForSuccessAsync(await index.AddDocumentsAsync(chunks, primaryKey: "id"));
    }

    private async Task ConfigureEmbedderAsync()
    {
        var config = new EmbedderConfigurationService(new TestMeilisearchClientFactory(_rawClient!),
            Options.Create(_hybridOptions), Options.Create(_meiliOptions), NullLogger<EmbedderConfigurationService>.Instance);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        string? endpoint = Environment.GetEnvironmentVariable("MEILI_EMBED_URL");
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            _embeddingHost = EmbeddingTestHost.Create();
            await EmbeddingTestHost.StartAsync(_embeddingHost, timeout.Token);
            endpoint = EmbeddingTestHost.Endpoint.AbsoluteUri;
        }
        await config.ConfigureEmbedderAsync(endpoint, timeout.Token);
        await config.VerifyConnectionAsync(timeout.Token);
    }

    private static SearchChunk MakeChunk(string docId, int idx, string title, string content, string sourceType = "file") =>
        new()
        {
            Id = ChunkIdentity.Generate(docId, idx),
            DocumentId = docId,
            SourceId = docId,
            SourceType = sourceType,
            Title = title,
            Content = content,
            ChunkIndex = idx,
            Uri = sourceType == "file" ? $"file:///C:/docs/{docId}.txt" : $"https://example.com/{docId}",
            Extension = sourceType == "file" ? ".txt" : null
        };

    // ── Chunk index identity ──────────────────────────────────────────────────

    [Fact]
    [Trait("Category", "Integration")]
    public async Task SearchChunksPageAsync_UsesChunkIndex_NotDocumentIndex()
    {

        string docId = "id-index-identity";
        await EnsureChunkIndexWithDocumentsAsync(new[] { MakeChunk(docId, 0, "Index identity", "unique token xyzzy123") });

        // The chunk index contains the doc; the document index does not exist.
        // A keyword search on the chunk index must find it.
        SearchPageResponse response = await _service.SearchChunksPageAsync("xyzzy123", 1, SearchMode.Keyword);

        Assert.NotNull(response);
        Assert.True(response.TotalHits > 0, "Expected at least one hit on the chunk index.");
        Assert.Contains(response.Items, i => i.Id == ChunkIdentity.Generate(docId, 0));
    }

    // ── Keyword search on chunk index ─────────────────────────────────────────

    [Fact]
    [Trait("Category", "Integration")]
    public async Task SearchChunksPageAsync_KeywordMode_ReturnsPopulatedHits()
    {

        string docId = "id-keyword-chunk";
        await EnsureChunkIndexWithDocumentsAsync(new[] {
            MakeChunk(docId, 0, "Keyword Search Test", "lightweight search engine"),
            MakeChunk("other-doc", 0, "Unrelated", "unrelated content here")
        });

        SearchPageResponse response = await _service.SearchChunksPageAsync("lightweight", 1, SearchMode.Keyword);

        Assert.NotNull(response);
        Assert.NotNull(response.Items);
        Assert.True(response.TotalHits > 0, "Expected hits for 'lightweight' in chunk content.");
        Assert.Contains(response.Items, i => i.Id == ChunkIdentity.Generate(docId, 0));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task SearchChunksPageAsync_EmptyQuery_ReturnsEmptyResponse()
    {

        await EnsureChunkIndexWithDocumentsAsync(new[] { MakeChunk("id-empty", 0, "Title", "content") });

        SearchPageResponse response = await _service.SearchChunksPageAsync("", 1, SearchMode.Keyword);

        Assert.Empty(response.Items);
        Assert.Equal(0, response.TotalHits);
    }

    // ── Chunk-to-SearchPageItem mapping ──────────────────────────────────────

    [Fact]
    [Trait("Category", "Integration")]
    public async Task SearchChunksPageAsync_FileChunk_MapsPathNotUrl()
    {

        string docId = "id-file-mapping";
        await EnsureChunkIndexWithDocumentsAsync(new[] {
            MakeChunk(docId, 0, "File path mapping", "filemapping token abc789", sourceType: "file")
        });

        SearchPageResponse response = await _service.SearchChunksPageAsync("filemapping", 1, SearchMode.Keyword);

        Assert.True(response.TotalHits > 0, "Expected hits.");
        SearchPageItem item = response.Items.First(i => i.Id == ChunkIdentity.Generate(docId, 0));
        Assert.Null(item.Url);
        Assert.NotNull(item.Path);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task SearchChunksPageAsync_WebChunk_MapsUrlNotPath()
    {

        string docId = "id-web-mapping";
        await EnsureChunkIndexWithDocumentsAsync(new[] {
            MakeChunk(docId, 0, "Web URL mapping", "webmapping token xyz456", sourceType: "web")
        });

        SearchPageResponse response = await _service.SearchChunksPageAsync("webmapping", 1, SearchMode.Keyword);

        Assert.True(response.TotalHits > 0, "Expected hits.");
        SearchPageItem item = response.Items.First(i => i.Id == ChunkIdentity.Generate(docId, 0));
        Assert.NotNull(item.Url);
        Assert.Null(item.Path);
    }

    // ── Hybrid search error handling ─────────────────────────────────────────

    [Fact]
    [Trait("Category", "Integration")]
    public async Task SearchChunksPageAsync_HybridMode_EmbedderNotConfigured_ThrowsSearchException()
    {

        await EnsureChunkIndexWithDocumentsAsync(new[] { MakeChunk("id-no-emb", 0, "Title", "content") });
        // No embedder configured on the index.

        SearchException ex = await Assert.ThrowsAsync<SearchException>(
            () => _service.SearchChunksPageAsync("content", 1, SearchMode.Hybrid));

        Assert.NotEmpty(ex.Message);
        // Must NOT be ArgumentNullException from null Hits — the error must be surfaced explicitly.
        Assert.IsNotType<ArgumentNullException>(ex.InnerException);
    }

    // ── Japanese query (requires live embedder) ───────────────────────────────

    [Fact]
    [Trait("Category", "EmbeddingIntegration")]
    public async Task SearchChunksPageAsync_HybridMode_JapaneseQuery_ReturnsResults()
    {

        string docId = "id-ja-hybrid";
        await EnsureChunkIndexWithDocumentsAsync(new[] {
            MakeChunk(docId, 0, "パフォーマンス計測", "フレームレートとメモリ使用量のパフォーマンス計測結果"),
            MakeChunk("other-ja", 0, "無関係なドキュメント", "このチャンクは関係ない")
        });
        await ConfigureEmbedderAsync();

        SearchPageResponse response = await _service.SearchChunksPageAsync("パフォーマンス計測", 1, SearchMode.Hybrid);

        Assert.NotNull(response);
        Assert.NotNull(response.Items);
        Assert.True(response.TotalHits > 0, "Expected hybrid search to return hits for パフォーマンス計測.");
        Assert.Contains(response.Items, i => i.Id == ChunkIdentity.Generate(docId, 0));
    }

    // ── Hybrid search with working embedder (requires live embedder) ──────────

    [Fact]
    [Trait("Category", "EmbeddingIntegration")]
    public async Task SearchChunksPageAsync_HybridMode_WithEmbedder_ReturnsPopulatedHits()
    {

        string docId = "id-hybrid-hits";
        await EnsureChunkIndexWithDocumentsAsync(new[] {
            MakeChunk(docId, 0, "Hybrid Search Result", "hybrid search integration test unique token hst001"),
            MakeChunk("noise", 0, "Noise Document", "completely unrelated noise noise noise")
        });
        await ConfigureEmbedderAsync();

        SearchPageResponse response = await _service.SearchChunksPageAsync("hybrid search integration", 1, SearchMode.Hybrid);

        Assert.NotNull(response);
        Assert.NotNull(response.Items);
        Assert.True(response.TotalHits > 0, "Hybrid search must return hits.");
        Assert.All(response.Items, item => Assert.NotNull(item.Id));
    }

    [Fact]
    [Trait("Category", "EmbeddingIntegration")]
    public async Task SearchChunksPageAsync_HybridMode_EmptyResults_HitsIsEmptyNotNull()
    {

        await EnsureChunkIndexWithDocumentsAsync([]);
        await ConfigureEmbedderAsync();

        SearchPageResponse response = await _service.SearchChunksPageAsync("zzzxxx_nomatch_token_9q8r7", 1, SearchMode.Hybrid);

        Assert.Equal(0, response.TotalHits);
        Assert.Empty(response.Items);
    }
}
