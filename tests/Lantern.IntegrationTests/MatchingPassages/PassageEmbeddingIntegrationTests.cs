using Lantern.Core.Search;
using Lantern.Embedding;
using Lantern.Infrastructure.Search;
using Lantern.Web.Search;
using Meilisearch;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Lantern.IntegrationTests.MatchingPassages;

/// <summary>
/// Hybrid passage retrieval with the real Granite model through Meilisearch's REST embedder
/// (requires MODEL_PATH and the Meilisearch test settings).
/// </summary>
[Trait("Category", "ExternalEmbedding")]
[Trait("Category", "EmbeddingIntegration")]
[Trait("Category", "Embedding")]
[Trait("Category", "HybridIndexing")]
[Collection(nameof(RealEmbeddingTests))]
public sealed class PassageEmbeddingIntegrationTests : IAsyncLifetime
{
    private readonly MeilisearchTestSession _session = new();
    private IHost? _embeddingHost;
    private MeilisearchSearchService _service = null!;
    private HybridSearchOptions _hybrid = null!;
    private const string Doc = "7777777777777777777777777777777777777777777777777777777777777777";
    private const string Deck = "8888888888888888888888888888888888888888888888888888888888888888";

    public async Task InitializeAsync()
    {
        string chunkIndex = _session.NewIndexUid("passage-hybrid");
        _hybrid = new HybridSearchOptions { Enabled = true, EmbedderName = "test-embedder", ChunkIndexName = chunkIndex, SemanticRatio = 0.5, RankingScoreThreshold = 0.6 };
        MeilisearchOptions meili = new() { Url = _session.Settings.Endpoint.AbsoluteUri, IndexName = _session.NewIndexUid("passage-hybrid-docs"), TaskTimeoutSeconds = _session.Settings.TimeoutSeconds };
        TestMeilisearchClientFactory factory = new(_session.Client);
        _service = new MeilisearchSearchService(factory, meili, NullLogger<MeilisearchSearchService>.Instance, hybridOptions: _hybrid);

        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(_session.Settings.TimeoutSeconds * 3));
        _embeddingHost = EmbeddingTestHost.Create();
        await EmbeddingTestHost.StartAsync(_embeddingHost, timeout.Token);
        MeilisearchChunkIndexingService indexing = new(factory, Options.Create(meili), Options.Create(_hybrid), NullLogger<MeilisearchChunkIndexingService>.Instance);
        await indexing.EnsureIndexAsync(timeout.Token);
        EmbedderConfigurationService embedder = new(factory, Options.Create(_hybrid), Options.Create(meili), NullLogger<EmbedderConfigurationService>.Instance);
        await embedder.ConfigureEmbedderAsync(EmbeddingTestHost.Endpoint.AbsoluteUri, timeout.Token);

        SearchChunk C(string doc, int i, string title, string content) => new()
        {
            Id = ChunkIdentity.Generate(doc, i),
            DocumentId = doc,
            SourceId = "src",
            SourceType = "file",
            Title = title,
            Content = content,
            ChunkIndex = i,
            Uri = $"file:///C:/docs/{doc}.txt",
            Extension = ".txt",
            SourceLocationVersion = 1,
            SourceLocation = new DocumentSourceLocation { StartPage = i + 1 }.Validate(),
        };
        // Fixture D (multilingual) and Fixture E (low-information slides).
        await indexing.ReplaceDocumentChunksAsync(Doc,
        [
            C(Doc, 0, "Lighting", "Light Probe placement."),
            C(Doc, 1, "Lighting", "動的オブジェクトの間接照明には空間内のサンプル点を利用する。"),
            C(Doc, 2, "Lighting", "Spherical Harmonicsによる照明情報の補間。"),
            C(Doc, 3, "Lighting", "Payroll processing deadlines for the finance department."),
        ], timeout.Token);
        TaskInfo last = await _session.Client.Index(chunkIndex).AddDocumentsAsync(new[]
        {
            C(Deck, 0, "Deck", "Light Probe を用いた間接光の表現"),
            C(Deck, 1, "Deck", "最後に 御清聴ありがとうございました"),
            C(Deck, 2, "Deck", "動画:"),
            C(Deck, 3, "Deck", "デモ デモ 2"),
        }, "id", timeout.Token);
        await _session.WaitForSuccessAsync(last, timeout.Token);
    }

    public async Task DisposeAsync()
    {
        try { if (_embeddingHost != null) using (_embeddingHost) await _embeddingHost.StopAsync(); }
        finally { await _session.DisposeAsync(); }
    }

    private SearchContext Hybrid(string query) => new(query, SearchMode.Hybrid, null, _hybrid.EmbedderName, _hybrid.SemanticRatio, _hybrid.RankingScoreThreshold);

    private static QueryEmbeddingClient Client() => new(Options.Create(new EmbeddingOptions
    {
        ListenAddress = EmbeddingTestHost.Endpoint.Host,
        Port = EmbeddingTestHost.Endpoint.Port,
    }));

    [Fact]
    public async Task ReusedQueryVectorGivesTheSameCandidatesAndScoresAsEngineEmbedding()
    {
        SearchContext engine = Hybrid("Light Probe");
        PassageCandidateBatch withoutVector = await _service.SearchDocumentPassagesAsync(engine, Doc, 30, 0.6, CancellationToken.None);

        SearchContext reused = Hybrid("Light Probe");
        using QueryEmbeddingClient client = Client();
        reused.CaptureQueryVector(await client.EmbedQueryAsync("Light Probe", CancellationToken.None));
        Assert.NotNull(reused.QueryVector);
        PassageCandidateBatch withVector = await _service.SearchDocumentPassagesAsync(reused, Doc, 30, 0.6, CancellationToken.None);

        Assert.Equal(withoutVector.Candidates.Select(c => c.ChunkId), withVector.Candidates.Select(c => c.ChunkId));
        foreach ((PassageCandidate a, PassageCandidate b) in withoutVector.Candidates.Zip(withVector.Candidates))
            Assert.Equal(a.RankingScore!.Value, b.RankingScore!.Value, 6);
    }

    /// <summary>The default passage policy applied to the engine's candidates (as MatchingPassageService does).</summary>
    private async Task<List<PassageCandidate>> PolicyAsync(string query, string documentId, double? semanticOnly = 0.86)
    {
        PassageCandidateBatch batch = await _service.SearchDocumentPassagesAsync(Hybrid(query), documentId, 30, 0.6, CancellationToken.None);
        Assert.All(batch.Candidates, c => Assert.True(c.RankingScore >= 0.6));
        return batch.Candidates.Where(c => MatchingPassageService.PassesHybridPolicy(c, query, semanticOnly)).ToList();
    }

    [Fact]
    public async Task MultilingualSemanticPassagesAreEligibleWithoutFabricatedHighlights()
    {
        List<PassageCandidate> passages = await PolicyAsync("Light Probe", Doc);
        string seen = string.Join(" || ", passages.Select(c => $"{c.RankingScore:F4} {string.Concat(c.Snippet.Select(x => x.IsHighlighted ? "[" + x.Text + "]" : x.Text))}"));
        Assert.True(!passages.Any(c => c.Content.StartsWith("Payroll")), seen);
        Assert.Contains(passages, c => c.Content == "Light Probe placement.");
        // The Japanese passage has no query term: it is shown on semantic score alone (no highlights).
        PassageCandidate semantic = Assert.Single(passages, c => c.Content.StartsWith("Spherical Harmonics"));
        Assert.DoesNotContain(semantic.Snippet, s => s.IsHighlighted);
        Assert.DoesNotContain(passages, c => c.Content.StartsWith("Payroll"));
        // Semantic-only passages just below the bar become eligible when an administrator lowers it.
        Assert.Contains(await PolicyAsync("Light Probe", Doc, semanticOnly: 0.84), c => c.Content.StartsWith("動的オブジェクトの間接照明"));
    }

    [Fact]
    public async Task LowInformationSlidesAreNotAddedAsPassages()
    {
        List<PassageCandidate> passages = await PolicyAsync("Light Probe", Deck);
        Assert.Contains(passages, c => c.Content.StartsWith("Light Probe を用いた"));
        Assert.DoesNotContain(passages, c => c.Content.Contains("御清聴") || c.Content == "動画:" || c.Content.StartsWith("デモ"));
    }

    [Fact]
    public async Task TheInheritedDocumentThresholdAloneDoesNotFilterPassages()
    {
        // Recorded finding (UX-7.3): without the passage policy every chunk of this document clears 0.6.
        PassageCandidateBatch all = await _service.SearchDocumentPassagesAsync(Hybrid("Light Probe"), Deck, 30, 0.6, CancellationToken.None);
        Assert.Contains(all.Candidates, c => c.Content.Contains("御清聴"));
    }
}
