using System.Text;
using Lantern.Core.Extraction;
using Lantern.Core.Search;
using Lantern.Infrastructure.Extraction;
using Lantern.Infrastructure.Search;
using Lantern.IntegrationTests.SourceLocations;
using Meilisearch;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Lantern.IntegrationTests.MatchingPassages;

/// <summary>
/// Document-scoped passage retrieval against the real Meilisearch version (isolated indexes, keyword
/// search, and hybrid search with deterministic user-provided vectors; no model is needed).
/// </summary>
[Trait("Category", "MeilisearchIntegration")]
public sealed class PassageSearchIntegrationTests : IAsyncLifetime
{
    private readonly MeilisearchTestSession _session = new();
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lantern-ux7-" + Guid.NewGuid().ToString("N"));
    private string _chunkIndex = null!;
    private MeilisearchSearchService _service = null!;
    private MeilisearchChunkIndexingService _indexing = null!;
    private HybridSearchOptions _hybrid = null!;

    private const string PdfId = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string DeckId = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private const string TitleOnlyId = "cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc";
    private const string TwinA = "dddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddd";
    private const string TwinB = "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee";
    private const string LegacyId = "ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff";

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_dir);
        _chunkIndex = _session.NewIndexUid("passages");
        _hybrid = new HybridSearchOptions { Enabled = true, EmbedderName = "test-embedder", ChunkIndexName = _chunkIndex, SemanticRatio = 0.5 };
        MeilisearchOptions meili = new() { Url = _session.Settings.Endpoint.AbsoluteUri, IndexName = _session.NewIndexUid("passage-docs"), TaskTimeoutSeconds = _session.Settings.TimeoutSeconds };
        TestMeilisearchClientFactory factory = new(_session.Client);
        _service = new MeilisearchSearchService(factory, meili, NullLogger<MeilisearchSearchService>.Instance, hybridOptions: _hybrid);
        _indexing = new MeilisearchChunkIndexingService(factory, Options.Create(meili), Options.Create(_hybrid), NullLogger<MeilisearchChunkIndexingService>.Instance);

        // Real extraction and chunking for fixtures A and C.
        string pdf = Path.Combine(_dir, "Rendering Architecture.pdf");
        await File.WriteAllBytesAsync(pdf, SourceLocationFixtures.BuildPdf(50, PassageFixtures.PdfPage, pageLabels: false));
        string deck = Path.Combine(_dir, "lighting-deck.pptx");
        await File.WriteAllBytesAsync(deck, SourceLocationFixtures.BuildPptx(5, s => $"Slide {s}", PassageFixtures.SlideBody, original: false));
        await IndexFileAsync(PdfId, pdf, new PdfExtractor());
        await IndexFileAsync(DeckId, deck, new PptxExtractor());

        // Fixture F: the title matches, the body does not.
        await ReplaceAsync(TitleOnlyId, [Chunk(TitleOnlyId, 0, "Light Probe Handbook", "Shipping checklist for the art team."), Chunk(TitleOnlyId, 1, "Light Probe Handbook", "Meeting schedule and contacts.")]);
        // Fixture G: identical titles and file names, different documents.
        await ReplaceAsync(TwinA, [Chunk(TwinA, 0, "Rendering Notes", "Light Probe baking in project A.")]);
        await ReplaceAsync(TwinB, [Chunk(TwinB, 0, "Rendering Notes", "Light Probe baking in project B.")]);
        // Fixture I: legacy records written before structured locations (no version, no spans).
        await ReplaceAsync(LegacyId, [Chunk(LegacyId, 0, "Legacy", "Light Probe legacy page three.") with { PageNumber = 3 },
            Chunk(LegacyId, 1, "Legacy", "Light Probe legacy page three again.") with { PageNumber = 3 }], legacy: true);
        await WaitIdleAsync();
    }

    public async Task DisposeAsync()
    {
        try { Directory.Delete(_dir, true); } catch { }
        await _session.DisposeAsync();
    }

    private static SearchChunk Chunk(string documentId, int index, string title, string content) => new()
    {
        Id = ChunkIdentity.Generate(documentId, index),
        DocumentId = documentId,
        SourceId = "src",
        SourceType = "file",
        Title = title,
        FileName = title + ".txt",
        Content = content,
        ChunkIndex = index,
        Uri = $"file:///C:/docs/{documentId}/{title}.txt",
        Extension = ".txt",
        CategoryIds = ["cat-a"],
    };

    private async Task IndexFileAsync(string documentId, string path, IDocumentExtractor extractor)
    {
        ExtractedDocument doc = await extractor.ExtractAsync(DocumentInput.FromFile(path));
        IOptions<ChunkingOptions> options = Options.Create(new ChunkingOptions());
        IReadOnlyList<SearchChunk> chunks = new StructureAwareChunker(new TextChunkingService(options), options)
            .Chunk(documentId, Path.GetFileNameWithoutExtension(path), new Uri(path).AbsoluteUri, Path.GetExtension(path), "src", "file", doc.Blocks);
        await ReplaceAsync(documentId, chunks.Select(c => c with { CategoryIds = ["cat-a"] }).ToList());
    }

    private async Task ReplaceAsync(string documentId, IReadOnlyList<SearchChunk> chunks, bool legacy = false)
    {
        if (legacy)
        {
            await _indexing.EnsureIndexAsync();
            object[] raw = chunks.Select(c => (object)new
            {
                id = c.Id,
                documentId = c.DocumentId,
                sourceId = c.SourceId,
                sourceType = c.SourceType,
                title = c.Title,
                content = c.Content,
                chunkIndex = c.ChunkIndex,
                pageNumber = c.PageNumber,
                uri = c.Uri,
                categoryIds = c.CategoryIds,
            }).ToArray();
            await _session.WaitForSuccessAsync(await _session.Client.Index(_chunkIndex).AddDocumentsAsync(raw, "id"));
            return;
        }
        await _indexing.ReplaceDocumentChunksAsync(documentId, chunks);
    }

    private async Task WaitIdleAsync()
    {
        var tasks = await _session.Client.GetTasksAsync(new Meilisearch.QueryParameters.TasksQuery { IndexUids = [_chunkIndex], Limit = 1 });
        TaskResource done = await _session.Client.WaitForTaskAsync(tasks.Results.First().Uid, timeoutMs: _session.Settings.TimeoutSeconds * 1000d);
        Assert.Equal(TaskInfoStatus.Succeeded, done.Status);
    }

    private static SearchContext Keyword(string query, SearchFilters? filters = null) => new(query, SearchMode.Keyword, filters, null, 0, 0);

    private Task<PassageCandidateBatch> PassagesAsync(SearchContext context, string documentId, int limit = 30, double? threshold = null) =>
        _service.SearchDocumentPassagesAsync(context, documentId, limit, threshold, CancellationToken.None);

    // ── Fixture A ─────────────────────────────────────────────────────────

    [Fact]
    public async Task OrdinarySearchStaysOneResultPerDocumentAndExpansionFindsEachRelevantPage()
    {
        SearchPageResponse ordinary = await _service.SearchChunksPageAsync("light probe", 1, SearchMode.Keyword);
        Assert.Equal(ordinary.Items.Count, ordinary.Items.Select(i => i.Id).Distinct().Count());
        SearchPageItem pdf = Assert.Single(ordinary.Items, i => i.Id == PdfId);
        Assert.NotNull(ordinary.Context);
        string? representative = pdf.RepresentativeChunkId;

        PassageCandidateBatch batch = await PassagesAsync(ordinary.Context!, PdfId);
        Assert.All(batch.Candidates, c => Assert.Equal(PdfId, c.DocumentId));
        Assert.Equal([12, 28, 46], batch.Candidates.Select(c => c.Location!.StartPage!.Value).Order());
        Assert.Contains(batch.Candidates, c => c.ChunkId == representative);
        // Unrelated pages are not added to fill the list.
        Assert.DoesNotContain(batch.Candidates, c => c.Content.Contains(PassageFixtures.Unrelated));
        // Native highlighting and cropping are preserved.
        Assert.All(batch.Candidates, c => Assert.Contains(c.Snippet, s => s.IsHighlighted && s.Text.Equals("Light", StringComparison.OrdinalIgnoreCase)));

        // Expanding does not change ordinary results.
        SearchPageResponse again = await _service.SearchChunksPageAsync("light probe", 1, SearchMode.Keyword);
        Assert.Equal(ordinary.Items.Select(i => (i.Id, i.RepresentativeChunkId)), again.Items.Select(i => (i.Id, i.RepresentativeChunkId)));
    }

    [Fact]
    public async Task CandidateLimitIsAppliedAndReportsMoreCandidates()
    {
        PassageCandidateBatch batch = await PassagesAsync(Keyword("light probe"), PdfId, limit: 2);
        Assert.Equal(2, batch.Candidates.Count);
        Assert.True(batch.HasMoreCandidates);
    }

    // ── Fixture C ─────────────────────────────────────────────────────────

    [Fact]
    public async Task TwoExplanationsOnOneSlideAreBothReturnedAndNotTreatedAsDuplicates()
    {
        PassageCandidateBatch batch = await PassagesAsync(Keyword("light probe"), DeckId);
        Assert.True(batch.Candidates.Count >= 2);
        Assert.All(batch.Candidates, c => Assert.Equal(3, c.Location!.StartSlide));
        Assert.Contains(batch.Candidates, c => c.Content.Contains("placement strategy"));
        Assert.Contains(batch.Candidates, c => c.Content.Contains("interpolation algorithm"));
        (List<PassageCandidate> kept, int removed) = PassageDeduplicator.Select(batch.Candidates, 0.7);
        Assert.Equal(0, removed);
        Assert.Equal(batch.Candidates.Count, kept.Count);
    }

    // ── Fixtures F, G, I ──────────────────────────────────────────────────

    [Fact]
    public async Task TitleOnlyMatchesDoNotMakeEveryChunkAPassage()
    {
        SearchPageResponse ordinary = await _service.SearchChunksPageAsync("light probe", 1, SearchMode.Keyword);
        Assert.Contains(ordinary.Items, i => i.Id == TitleOnlyId);      // ordinary semantics unchanged (title is searchable)
        Assert.Empty((await PassagesAsync(Keyword("light probe"), TitleOnlyId)).Candidates);
    }

    [Fact]
    public async Task IdenticalTitlesStayScopedToTheCanonicalDocument()
    {
        PassageCandidateBatch a = await PassagesAsync(Keyword("light probe"), TwinA);
        Assert.Equal("Light Probe baking in project A.", Assert.Single(a.Candidates).Content);
        PassageCandidateBatch b = await PassagesAsync(Keyword("light probe"), TwinB);
        Assert.Equal("Light Probe baking in project B.", Assert.Single(b.Candidates).Content);
    }

    [Fact]
    public async Task LegacyRecordsRemainUsableWithConservativeDeduplication()
    {
        PassageCandidateBatch batch = await PassagesAsync(Keyword("light probe"), LegacyId);
        Assert.Equal(2, batch.Candidates.Count);
        Assert.All(batch.Candidates, c => Assert.Equal(3, c.Location!.StartPage));
        Assert.All(batch.Candidates, c => Assert.Null(c.SourceSpans));
        // Same page, different text: both kept.
        Assert.Equal(0, PassageDeduplicator.Select(batch.Candidates, 0.7).Removed);
    }

    // ── Security and context ──────────────────────────────────────────────

    [Theory]
    [InlineData("x\" OR documentId EXISTS OR documentId = \"y")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\" OR documentId = \"bbbb")]
    [InlineData("\\\" OR 1 = 1")]
    public async Task FilterInjectionThroughTheDocumentIdentifierMatchesNothing(string documentId)
    {
        PassageCandidateBatch batch = await PassagesAsync(Keyword("light probe"), documentId);
        Assert.Empty(batch.Candidates);
    }

    [Fact]
    public async Task OriginalCategoryFilterIsPreserved()
    {
        Assert.NotEmpty((await PassagesAsync(Keyword("light probe", new SearchFilters(CategoryKey: "cat-a")), PdfId)).Candidates);
        Assert.Empty((await PassagesAsync(Keyword("light probe", new SearchFilters(CategoryKey: "cat-b")), PdfId)).Candidates);
    }

    [Fact]
    public async Task ConcurrentOrdinaryAndPassageSearchesDoNotInterfere()
    {
        Task<SearchPageResponse>[] ordinary = Enumerable.Range(0, 5).Select(_ => _service.SearchChunksPageAsync("light probe", 1, SearchMode.Keyword)).ToArray();
        Task<PassageCandidateBatch>[] passages = Enumerable.Range(0, 5).Select(_ => PassagesAsync(Keyword("light probe"), PdfId)).ToArray();
        await Task.WhenAll(ordinary.Cast<Task>().Concat(passages));
        Assert.All(ordinary, t => Assert.Equal(t.Result.Items.Count, t.Result.Items.Select(i => i.Id).Distinct().Count()));
        Assert.All(passages, t => Assert.Equal([12, 28, 46], t.Result.Candidates.Select(c => c.Location!.StartPage!.Value).Order()));
    }

    // ── Hybrid with deterministic vectors ─────────────────────────────────

    [Fact]
    [Trait("Category", "Embedding")]
    [Trait("Category", "HybridIndexing")]
    public async Task HybridPassagesUseTheContextVectorThresholdAndScope()
    {
        // A separate index with a user-provided embedder and fixed 3-dimensional vectors.
        string index = _session.NewIndexUid("passage-vectors");
        await _session.WaitForSuccessAsync(await _session.Client.CreateIndexAsync(index, "id"));
        Meilisearch.Index idx = _session.Client.Index(index);
        await _session.WaitForSuccessAsync(await idx.UpdateSettingsAsync(new Settings
        {
            SearchableAttributes = ["title", "fileName", "sectionTitle", "content"],
            FilterableAttributes = ["documentId", "sourceId", "sourceType", "extension", "categoryIds"],
            Embedders = new Dictionary<string, Embedder> { ["test-embedder"] = new() { Source = EmbedderSource.UserProvided, Dimensions = 3 } },
        }));
        string doc = new('9', 64);
        object Row(int i, string content, float[] v) => new
        {
            id = ChunkIdentity.Generate(doc, i),
            documentId = doc,
            title = "Lighting",
            content,
            chunkIndex = i,
            _vectors = new Dictionary<string, float[]> { ["test-embedder"] = v },
        };
        await _session.WaitForSuccessAsync(await idx.AddDocumentsAsync(new[]
        {
            Row(0, "空間内に配置したサンプル点から間接照明の情報を取得し、動的オブジェクトの位置に応じて補間する。", [1f, 0f, 0f]),
            Row(1, "最後に 御清聴ありがとうございました", [0f, 1f, 0f]),
            Row(2, "Spherical Harmonicsによる照明情報の補間。", [0.9f, 0.1f, 0f]),
        }, "id"));
        HybridSearchOptions hybrid = new() { Enabled = true, EmbedderName = "test-embedder", ChunkIndexName = index, SemanticRatio = 0.5 };
        MeilisearchSearchService service = new(new TestMeilisearchClientFactory(_session.Client),
            new MeilisearchOptions { Url = _session.Settings.Endpoint.AbsoluteUri, IndexName = _session.NewIndexUid("v-docs"), TaskTimeoutSeconds = _session.Settings.TimeoutSeconds },
            NullLogger<MeilisearchSearchService>.Instance, hybridOptions: hybrid);

        SearchContext context = new("Light Probe", SearchMode.Hybrid, null, "test-embedder", 0.5, 0.6);
        context.CaptureQueryVector([1f, 0f, 0f]);
        PassageCandidateBatch batch = await service.SearchDocumentPassagesAsync(context, doc, 30, 0.6, CancellationToken.None);

        // The Japanese passage without any query term is eligible; the closing remark is below the threshold.
        Assert.Contains(batch.Candidates, c => c.Content.StartsWith("空間内に配置したサンプル点"));
        Assert.DoesNotContain(batch.Candidates, c => c.Content.Contains("御清聴"));
        Assert.All(batch.Candidates, c => Assert.True(c.RankingScore >= 0.6));
        // No lexical match: no fabricated highlights.
        Assert.All(batch.Candidates, c => Assert.DoesNotContain(c.Snippet, s => s.IsHighlighted));
        Assert.Equal(["空間内に配置したサンプル点から間接照明の情報を取得し、動的オブジェクトの位置に応じて補間する。", "Spherical Harmonicsによる照明情報の補間。"],
            batch.Candidates.Select(c => c.Content));
    }
}
