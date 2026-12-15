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
    private readonly MeilisearchTestSession _session = new();
    private IHost? _embeddingHost;

    private string _chunkIndex = null!;
    private MeilisearchClient Client => _session.Client;
    private HybridSearchOptions _hybridOptions = null!;
    private MeilisearchOptions _meiliOptions = null!;
    private MeilisearchSearchService _service = null!;

    public Task InitializeAsync()
    {
        _chunkIndex = _session.NewIndexUid("hybrid-chunks");
        _hybridOptions = new HybridSearchOptions
        {
            Enabled = true,
            EmbedderName = "test-embedder",
            ChunkIndexName = _chunkIndex,
            SemanticRatio = 0.5
        };
        _meiliOptions = new MeilisearchOptions
        {
            Url = _session.Settings.Endpoint.AbsoluteUri,
            IndexName = _session.NewIndexUid("hybrid-documents"),
            TaskTimeoutSeconds = _session.Settings.TimeoutSeconds
        };
        _service = new MeilisearchSearchService(
            new TestMeilisearchClientFactory(Client),
            _meiliOptions,
            NullLogger<MeilisearchSearchService>.Instance,
            hybridOptions: _hybridOptions);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        try
        {
            if (_embeddingHost != null)
            {
                using (_embeddingHost)
                    await _embeddingHost.StopAsync();
            }
        }
        finally
        {
            await _session.DisposeAsync();
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private async Task EnsureChunkIndexWithDocumentsAsync(IReadOnlyList<SearchChunk> chunks)
    {
        TaskInfo create = await Client.CreateIndexAsync(_chunkIndex, "id");
        await _session.WaitForSuccessAsync(create);

        Meilisearch.Index index = Client.Index(_chunkIndex);
        TaskInfo settings = await index.UpdateSettingsAsync(new Settings
        {
            SearchableAttributes = ["title", "sectionTitle", "content"],
            FilterableAttributes = ["documentId", "sourceId", "sourceType", "extension", "categoryIds"],
        });
        await _session.WaitForSuccessAsync(settings);

        if (chunks.Count > 0)
            await _session.WaitForSuccessAsync(await index.AddDocumentsAsync(chunks, primaryKey: "id"));
    }

    private async Task ConfigureEmbedderAsync()
    {
        var config = new EmbedderConfigurationService(new TestMeilisearchClientFactory(Client),
            Options.Create(_hybridOptions), Options.Create(_meiliOptions), NullLogger<EmbedderConfigurationService>.Instance);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(_session.Settings.TimeoutSeconds));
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
    [Trait("Category", "MeilisearchIntegration")]
    public async Task SearchChunksPageAsync_UsesChunkIndex_NotDocumentIndex()
    {

        string docId = "id-index-identity";
        await EnsureChunkIndexWithDocumentsAsync(new[] { MakeChunk(docId, 0, "Index identity", "unique token xyzzy123") });

        // The chunk index contains the doc; the document index does not exist.
        // A keyword search on the chunk index must find it.
        SearchPageResponse response = await _service.SearchChunksPageAsync("xyzzy123", 1, SearchMode.Keyword);

        Assert.NotNull(response);
        Assert.True(response.TotalHits > 0, "Expected at least one hit on the chunk index.");
        Assert.Contains(response.Items, i => i.Id == docId);
    }

    // ── Keyword search on chunk index ─────────────────────────────────────────

    [Fact]
    [Trait("Category", "MeilisearchIntegration")]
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
        Assert.Contains(response.Items, i => i.Id == docId);
    }

    [Fact]
    [Trait("Category", "MeilisearchIntegration")]
    public async Task SearchChunksPageAsync_EmptyQuery_ReturnsEmptyResponse()
    {

        await EnsureChunkIndexWithDocumentsAsync(new[] { MakeChunk("id-empty", 0, "Title", "content") });

        SearchPageResponse response = await _service.SearchChunksPageAsync("", 1, SearchMode.Keyword);

        Assert.Empty(response.Items);
        Assert.Equal(0, response.TotalHits);
    }

    // ── Chunk-to-SearchPageItem mapping ──────────────────────────────────────

    [Fact]
    [Trait("Category", "MeilisearchIntegration")]
    public async Task SearchChunksPageAsync_FileChunk_MapsPathNotUrl()
    {

        string docId = "id-file-mapping";
        await EnsureChunkIndexWithDocumentsAsync(new[] {
            MakeChunk(docId, 0, "File path mapping", "filemapping token abc789", sourceType: "file")
        });

        SearchPageResponse response = await _service.SearchChunksPageAsync("filemapping", 1, SearchMode.Keyword);

        Assert.True(response.TotalHits > 0, "Expected hits.");
        SearchPageItem item = response.Items.First(i => i.Id == docId);
        Assert.Null(item.Url);
        Assert.NotNull(item.Path);
    }

    [Fact]
    [Trait("Category", "MeilisearchIntegration")]
    public async Task SearchChunksPageAsync_WebChunk_MapsUrlNotPath()
    {

        string docId = "id-web-mapping";
        await EnsureChunkIndexWithDocumentsAsync(new[] {
            MakeChunk(docId, 0, "Web URL mapping", "webmapping token xyz456", sourceType: "web")
        });

        SearchPageResponse response = await _service.SearchChunksPageAsync("webmapping", 1, SearchMode.Keyword);

        Assert.True(response.TotalHits > 0, "Expected hits.");
        SearchPageItem item = response.Items.First(i => i.Id == docId);
        Assert.NotNull(item.Url);
        Assert.Null(item.Path);
    }

    // ── Hybrid search error handling ─────────────────────────────────────────

    [Fact]
    [Trait("Category", "MeilisearchIntegration")]
    [Trait("Category", "Embedding")]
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
    [Trait("Category", "ExternalEmbedding")]
    [Trait("Category", "EmbeddingIntegration")]
    [Trait("Category", "Embedding")]
    [Trait("Category", "HybridIndexing")]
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
        Assert.Null(response.TotalHits);
        Assert.Contains(response.Items, i => i.Id == docId);
    }

    // ── Hybrid search with working embedder (requires live embedder) ──────────

    [Fact]
    [Trait("Category", "ExternalEmbedding")]
    [Trait("Category", "EmbeddingIntegration")]
    [Trait("Category", "Embedding")]
    [Trait("Category", "HybridIndexing")]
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
        Assert.NotEmpty(response.Items);
        Assert.Null(response.TotalHits);
        Assert.All(response.Items, item => Assert.NotNull(item.Id));
    }

    [Fact]
    [Trait("Category", "ExternalEmbedding")]
    [Trait("Category", "EmbeddingIntegration")]
    [Trait("Category", "Embedding")]
    [Trait("Category", "HybridIndexing")]
    public async Task SearchChunksPageAsync_HybridMode_EmptyResults_HitsIsEmptyNotNull()
    {

        await EnsureChunkIndexWithDocumentsAsync([]);
        await ConfigureEmbedderAsync();

        SearchPageResponse response = await _service.SearchChunksPageAsync("zzzxxx_nomatch_token_9q8r7", 1, SearchMode.Hybrid);

        Assert.Null(response.TotalHits);
        Assert.False(response.HasNextPage);
        Assert.Empty(response.Items);
    }

    [Fact]
    [Trait("Category", "ExternalEmbedding")]
    [Trait("Category", "EmbeddingIntegration")]
    [Trait("Category", "Embedding")]
    [Trait("Category", "HybridIndexing")]
    public async Task HybridPagesContainRankedDocumentsAndStopAtTheEngineLimit()
    {
        const string query = "gpu rendering performance";
        const string title = "report.txt";
        const string bestPassage = "GPU rendering performance";
        const int matchingDocuments = 43;
        var chunks = new List<SearchChunk>();
        for (int document = 0; document <= matchingDocuments; document++)
        {
            // Same filename, different source paths. One long document dominates the raw chunk hits.
            int chunkCount = document == 0 ? 30 : 3;
            for (int chunk = 0; chunk < chunkCount; chunk++)
            {
                string content = document == 0 && chunk == 0 ? bestPassage
                    : document < 22 ? $"A note on GPU rendering performance, section {chunk}."
                    : $"Measure graphics frame rates and shader efficiency, section {chunk}.";
                chunks.Add(MakeChunk($"report-{document}", chunk, title, content) with
                {
                    Uri = $"file:///C:/fixtures/{document}/report.txt",
                    CategoryIds = [document < matchingDocuments ? "graphics" : "other"],
                });
            }
        }

        await EnsureChunkIndexWithDocumentsAsync(chunks);
        var index = Client.Index(_chunkIndex);
        await _session.WaitForSuccessAsync(await index.AddDocumentsAsync(new[]
        {
            new { id = "missing-id", title, content = bestPassage, sectionTitle = "", categoryIds = new[] { "graphics" } }
        }));
        await _session.WaitForSuccessAsync(await index.AddDocumentsAsync(new[]
        {
            new { id = "empty-id", documentId = "", title, content = bestPassage, sectionTitle = "", categoryIds = new[] { "graphics" } }
        }));
        await ConfigureEmbedderAsync();

        const string validGraphics = "categoryIds = 'graphics' AND documentId EXISTS AND documentId IS NOT NULL AND documentId IS NOT EMPTY";
        var raw = (Meilisearch.SearchResult<SearchChunk>)await index.SearchAsync<SearchChunk>(query, new SearchQuery
        {
            Filter = validGraphics,
            Limit = chunks.Count,
            Hybrid = new HybridSearch { Embedder = _hybridOptions.EmbedderName, SemanticRatio = _hybridOptions.SemanticRatio }
        });
        Assert.True(raw.Hits.Count > matchingDocuments);
        var rankedDocuments = raw.Hits.DistinctBy(chunk => chunk.DocumentId).ToArray();
        Assert.Equal(matchingDocuments, rankedDocuments.Length);

        var filters = new SearchFilters(CategoryKey: "graphics");
        var first = await _service.SearchChunksPageAsync(query, 1, SearchMode.Hybrid, filters);
        var second = await _service.SearchChunksPageAsync(query, 2, SearchMode.Hybrid, filters);
        var last = await _service.SearchChunksPageAsync(query, 3, SearchMode.Hybrid, filters);
        Assert.Equal(20, first.PageSize);
        Assert.Equal(20, first.Items.Count);
        Assert.Equal(20, second.Items.Count);
        Assert.Equal(3, last.Items.Count);
        Assert.True(first.HasNextPage);
        Assert.True(second.HasNextPage);
        Assert.False(last.HasNextPage);
        Assert.Null(first.TotalHits);

        SearchPageItem[] results = [.. first.Items, .. second.Items, .. last.Items];
        Assert.Equal(matchingDocuments, results.Select(item => item.Id).Distinct().Count());
        Assert.Equal(matchingDocuments, results.Select(item => item.Path).Distinct().Count());
        Assert.Equal(rankedDocuments.Select(chunk => chunk.DocumentId), results.Select(item => item.Id));
        var repeated = await _service.SearchChunksPageAsync(query, 1, SearchMode.Hybrid, filters);
        Assert.Equal(first.Items.Select(item => item.Id), repeated.Items.Select(item => item.Id));
        Assert.All(results, item =>
        {
            Assert.Equal(title, item.Title);
            Assert.Equal("graphics", Assert.Single(Assert.IsType<string[]>(item.CategoryIds)));
        });
        // Compare the snippet for every shown document to a native-ranked chunk from the same source.
        foreach (var item in results)
            Assert.Equal(rankedDocuments.Single(chunk => chunk.DocumentId == item.Id).Content, item.Snippet);
        Assert.Equal(bestPassage, results.Single(item => item.Id == "report-0").Snippet);

        await _session.WaitForSuccessAsync(await index.UpdatePaginationAsync(new Pagination { MaxTotalHits = 40 }));
        second = await _service.SearchChunksPageAsync(query, 2, SearchMode.Hybrid, filters);
        Assert.Equal(20, second.Items.Count);
        Assert.False(second.HasNextPage);
        var unreachable = await _service.SearchChunksPageAsync(query, 3, SearchMode.Hybrid, filters);
        Assert.Empty(unreachable.Items);
        Assert.False(unreachable.HasNextPage);
    }

    // ── Snippet highlighting ─────────────────────────────────────────────────

    [Fact]
    [Trait("Category", "MeilisearchIntegration")]
    public async Task SearchChunksPageAsync_KeywordMatch_ReturnsSnippetSegmentsWithHighlight()
    {
        string docId = "id-snippet-highlight";
        await EnsureChunkIndexWithDocumentsAsync(new[]
        {
            MakeChunk(docId, 0, "Lighting Guide",
                "背景以外のオブジェクトには Light Probe を用いる")
        });

        SearchPageResponse response = await _service.SearchChunksPageAsync("Light", 1, SearchMode.Keyword);

        SearchPageItem item = Assert.Single(response.Items);
        Assert.NotNull(item.SnippetSegments);
        Assert.Contains(item.SnippetSegments!, seg => seg.IsHighlighted && seg.Text.Contains("Light"));
        Assert.DoesNotContain(item.SnippetSegments!, seg => seg.IsHighlighted && seg.Text.Contains("<"));
    }

    [Fact]
    [Trait("Category", "MeilisearchIntegration")]
    public async Task SearchChunksPageAsync_TitleMatch_ReturnsTitleSegmentsWithHighlight()
    {
        string docId = "id-title-highlight";
        await EnsureChunkIndexWithDocumentsAsync(new[]
        {
            MakeChunk(docId, 0, "Light Probe Configuration", "Unrelated body text without the query term.")
        });

        SearchPageResponse response = await _service.SearchChunksPageAsync("Light", 1, SearchMode.Keyword);

        SearchPageItem item = Assert.Single(response.Items);
        Assert.NotNull(item.TitleSegments);
        Assert.Contains(item.TitleSegments!, seg => seg.IsHighlighted && seg.Text.Contains("Light"));
    }

    [Fact]
    [Trait("Category", "MeilisearchIntegration")]
    public async Task SearchChunksPageAsync_XssInContent_IsReturnedAsLiteralText()
    {
        string docId = "id-xss-snippet";
        await EnsureChunkIndexWithDocumentsAsync(new[]
        {
            MakeChunk(docId, 0, "<script>alert(1)</script>",
                "content with <img src=x onerror=alert(1)> and Light token xsstest")
        });

        SearchPageResponse response = await _service.SearchChunksPageAsync("Light", 1, SearchMode.Keyword);

        SearchPageItem item = Assert.Single(response.Items);
        // All segment text must be plain strings, not executed markup.
        if (item.TitleSegments != null)
            Assert.All(item.TitleSegments, seg => Assert.False(seg.IsHighlighted && seg.Text.StartsWith("<")));
        if (item.SnippetSegments != null)
            Assert.Contains(item.SnippetSegments, seg => seg.IsHighlighted && seg.Text == "Light");
    }

    [Fact]
    [Trait("Category", "MeilisearchIntegration")]
    public async Task SearchChunksPageAsync_LocationLabel_PopulatedForPageNumber()
    {
        string docId = "id-location-page";
        var chunk = MakeChunk(docId, 0, "PDF Guide", "content with pagetoken") with { PageNumber = 7 };
        await EnsureChunkIndexWithDocumentsAsync(new[] { chunk });

        SearchPageResponse response = await _service.SearchChunksPageAsync("pagetoken", 1, SearchMode.Keyword);

        SearchPageItem item = Assert.Single(response.Items);
        Assert.Equal("Page 7", item.LocationLabel);
    }

    [Fact]
    [Trait("Category", "MeilisearchIntegration")]
    public async Task SearchChunksPageAsync_LocationLabel_PopulatedForSlideNumber()
    {
        string docId = "id-location-slide";
        var chunk = MakeChunk(docId, 0, "Presentation", "content with slidetoken") with { SlideNumber = 24 };
        await EnsureChunkIndexWithDocumentsAsync(new[] { chunk });

        SearchPageResponse response = await _service.SearchChunksPageAsync("slidetoken", 1, SearchMode.Keyword);

        SearchPageItem item = Assert.Single(response.Items);
        Assert.Equal("Slide 24", item.LocationLabel);
    }

    [Fact]
    [Trait("Category", "MeilisearchIntegration")]
    public async Task SearchChunksPageAsync_LocationLabel_PopulatedForLineRange()
    {
        string docId = "id-location-lines";
        var chunk = MakeChunk(docId, 0, "Source File", "content with linetoken") with { StartLine = 128, EndLine = 146 };
        await EnsureChunkIndexWithDocumentsAsync(new[] { chunk });

        SearchPageResponse response = await _service.SearchChunksPageAsync("linetoken", 1, SearchMode.Keyword);

        SearchPageItem item = Assert.Single(response.Items);
        Assert.Equal("Lines 128\u2013146", item.LocationLabel);
    }

    [Fact]
    [Trait("Category", "MeilisearchIntegration")]
    public async Task SearchChunksPageAsync_NoLocationMetadata_LocationLabelIsNull()
    {
        string docId = "id-no-location";
        await EnsureChunkIndexWithDocumentsAsync(new[]
        {
            MakeChunk(docId, 0, "Plain Text", "content with nolocation token")
        });

        SearchPageResponse response = await _service.SearchChunksPageAsync("nolocation", 1, SearchMode.Keyword);

        SearchPageItem item = Assert.Single(response.Items);
        Assert.Null(item.LocationLabel);
    }

    // ── Multilingual keyword regression (fix_search §11–12) ──────────────────
    //
    // Fixtures from spec §11:
    //   A  Title "Light Probe",           body: "Light Light Probe 背景以外のオブジェクトには Light Probe を用いる"
    //   B  Title "Rendering Architecture", body: "Indirect illumination is calculated using light probes."
    //   C  Title "Global Illumination",    body: "間接照明の計算には環境光の情報を使用する。"
    //   D  Title "Physics Simulation",     body: "Collision detection and rigid body simulation."

    [Fact]
    [Trait("Category", "MeilisearchIntegration")]
    public async Task KeywordSearch_Light_DocumentWithJapaneseText_IsReturned()
    {
        // Document A: title contains "Light", body has mixed EN/JA with multiple "Light" occurrences.
        string docA = "reg-ja-a";
        await EnsureChunkIndexWithDocumentsAsync(new[]
        {
            MakeChunk(docA, 0, "Light Probe",
                "Light Light Probe 背景以外のオブジェクトには Light Probe を用いる"),
            MakeChunk("reg-ja-d", 0, "Physics Simulation",
                "Collision detection and rigid body simulation.")
        });

        SearchPageResponse response = await _service.SearchChunksPageAsync("Light", 1, SearchMode.Keyword);

        Assert.Contains(response.Items, i => i.Id == docA);
    }

    [Fact]
    [Trait("Category", "MeilisearchIntegration")]
    public async Task KeywordSearch_Light_BodyOnlyMatch_IsReturned()
    {
        // Document B: title has no "Light", body has "light probes".
        string docB = "reg-body-b";
        await EnsureChunkIndexWithDocumentsAsync(new[]
        {
            MakeChunk(docB, 0, "Rendering Architecture",
                "Indirect illumination is calculated using light probes."),
            MakeChunk("reg-body-d", 0, "Physics Simulation",
                "Collision detection and rigid body simulation.")
        });

        SearchPageResponse response = await _service.SearchChunksPageAsync("Light", 1, SearchMode.Keyword);

        Assert.Contains(response.Items, i => i.Id == docB);
        Assert.DoesNotContain(response.Items, i => i.Id == "reg-body-d");
    }

    [Fact]
    [Trait("Category", "MeilisearchIntegration")]
    public async Task KeywordSearch_LightCaseInsensitive_IsReturned()
    {
        string docId = "reg-case-ci";
        await EnsureChunkIndexWithDocumentsAsync(new[]
        {
            MakeChunk(docId, 0, "Light Probe", "Light Probe document content")
        });

        // Query uses lowercase; Meilisearch full-text search is case-insensitive by default.
        SearchPageResponse response = await _service.SearchChunksPageAsync("light", 1, SearchMode.Keyword);

        Assert.Contains(response.Items, i => i.Id == docId);
    }

    [Fact]
    [Trait("Category", "MeilisearchIntegration")]
    public async Task KeywordSearch_MultipleOccurrencesAndChunks_ReturnsOneDocumentResult()
    {
        // Document A spread across two chunks, each containing "Light".
        string docId = "reg-multi-dedup";
        await EnsureChunkIndexWithDocumentsAsync(new[]
        {
            MakeChunk(docId, 0, "Light Probe",
                "Light Light Probe 背景以外のオブジェクトには Light Probe を用いる"),
            MakeChunk(docId, 1, "Light Probe",
                "More Light Probe content, another Light reference.")
        });

        SearchPageResponse response = await _service.SearchChunksPageAsync("Light", 1, SearchMode.Keyword);

        // Deduplication must yield exactly one result per document.
        Assert.Single(response.Items, i => i.Id == docId);
    }

    [Fact]
    [Trait("Category", "MeilisearchIntegration")]
    public async Task KeywordSearch_AllFourFixtures_AllMatchingDocumentsDiscoverable()
    {
        // spec §11 canonical four fixtures.
        string docA = "reg-all4-a";
        string docB = "reg-all4-b";
        string docC = "reg-all4-c";
        string docD = "reg-all4-d";

        await EnsureChunkIndexWithDocumentsAsync(new[]
        {
            MakeChunk(docA, 0, "Light Probe",
                "Light Light Probe 背景以外のオブジェクトには Light Probe を用いる"),
            MakeChunk(docB, 0, "Rendering Architecture",
                "Indirect illumination is calculated using light probes."),
            MakeChunk(docC, 0, "Global Illumination",
                "間接照明の計算には環境光の情報を使用する。"),
            MakeChunk(docD, 0, "Physics Simulation",
                "Collision detection and rigid body simulation."),
        });

        SearchPageResponse response = await _service.SearchChunksPageAsync("Light", 1, SearchMode.Keyword);

        // A and B both contain "Light" / "light" — both must appear.
        Assert.Contains(response.Items, i => i.Id == docA);
        Assert.Contains(response.Items, i => i.Id == docB);
        // D has no "Light" anywhere — must not appear.
        Assert.DoesNotContain(response.Items, i => i.Id == docD);
    }

    [Fact]
    [Trait("Category", "MeilisearchIntegration")]
    public async Task KeywordSearch_UnrelatedDocument_ReturnsNoMatch()
    {
        // Document D only — no "Light" anywhere.
        string docD = "reg-unrelated-d";
        await EnsureChunkIndexWithDocumentsAsync(new[]
        {
            MakeChunk(docD, 0, "Physics Simulation",
                "Collision detection and rigid body simulation.")
        });

        SearchPageResponse response = await _service.SearchChunksPageAsync("Light", 1, SearchMode.Keyword);

        Assert.DoesNotContain(response.Items, i => i.Id == docD);
    }
}
