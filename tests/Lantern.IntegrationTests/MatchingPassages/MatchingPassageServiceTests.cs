using Lantern.Core.DocumentAccess;
using Lantern.Core.Search;
using Lantern.Infrastructure.Search;
using Lantern.IntegrationTests.DocumentPreview;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Lantern.IntegrationTests.MatchingPassages;

/// <summary>Records document-scoped searches and returns scripted candidates.</summary>
public sealed class FakePassageSearch : IDocumentPassageSearch
{
    public List<(SearchContext Context, string DocumentId, int Limit, double? Threshold, float[]? Vector)> Calls { get; } = [];
    public Func<string, IReadOnlyList<PassageCandidate>> Candidates { get; set; } = _ => [];
    public bool Fail { get; set; }
    public bool HasMore { get; set; }

    public Task<PassageCandidateBatch> SearchDocumentPassagesAsync(SearchContext context, string documentId, int limit, double? rankingScoreThreshold, CancellationToken cancellationToken)
    {
        Calls.Add((context, documentId, limit, rankingScoreThreshold, context.QueryVector));
        if (Fail) throw new SearchException("engine down");
        return Task.FromResult(new PassageCandidateBatch(Candidates(documentId).Take(limit).ToList(), HasMore));
    }
}

public sealed class CountingEmbedding : IQueryEmbeddingProvider
{
    public int Calls;
    public Task<float[]?> EmbedQueryAsync(string text, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref Calls);
        return Task.FromResult<float[]?>(Enumerable.Repeat(0.5f, 384).ToArray());
    }
}

/// <summary>
/// MatchingPassageService on a real Lantern host (SQLite authorization, Document Access and the
/// Document Preview policy); only the engine search and the embedding server are replaced.
/// </summary>
[Trait("Category", "Component")]
public sealed class MatchingPassageServiceTests : IAsyncLifetime
{
    private readonly FakePassageSearch _search = new();
    private readonly CountingEmbedding _embedding = new();
    private PreviewTestSite _site = null!;

    private PreviewTestSite CreateSite(Dictionary<string, string?>? extra = null)
    {
        Dictionary<string, string?> settings = new()
        {
            ["HybridSearch:Enabled"] = "true",
            ["Embedding:Enabled"] = "false",
            ["MatchingPassages:MaxPassagesPerDocument"] = "4",
            ["MatchingPassages:CandidateLimit"] = "8",
            ["MatchingPassages:MaxSnippetCharacters"] = "120",
            ["MatchingPassages:MaxResponseCharacters"] = "400",
        };
        foreach (var (k, v) in extra ?? []) settings[k] = v;
        return new PreviewTestSite(settings, configureServices: services =>
        {
            services.RemoveAll<IDocumentPassageSearch>();
            services.AddSingleton<IDocumentPassageSearch>(_search);
            services.RemoveAll<IQueryEmbeddingProvider>();
            services.AddSingleton<IQueryEmbeddingProvider>(_embedding);
        });
    }

    public async Task InitializeAsync()
    {
        _site = CreateSite();
        await _site.SeedCrawlersAsync();
    }

    public Task DisposeAsync() => _site.DisposeAsync().AsTask();

    private IMatchingPassageService Service => _site.Services.GetRequiredService<IMatchingPassageService>();

    private static SearchContext Hybrid(double threshold = 0.6) => new("light probe", SearchMode.Hybrid, null, "lantern-granite", 0.5, threshold);
    private static SearchContext Keyword() => new("light probe", SearchMode.Keyword, null, null, 0, 0);

    private static SearchPageItem Item(string documentId, string representative, DateTimeOffset? modified = null) => new(
        documentId, "Doc", null, "C:\\x", "snippet", "PDF", SourceType: "file", ModifiedAt: modified,
        DocumentAccess: new DocumentAccessInfo(true, true, "/open", "/download"), RepresentativeChunkId: representative);

    private static PassageCandidate C(string documentId, int ordinal, string text, DocumentSourceLocation? location = null, DateTimeOffset? modified = null) =>
        new(ChunkIdentity.Generate(documentId, ordinal), documentId, ordinal, text, [new SnippetSegment(text, false)], location, null, 0.9, modified);

    [Fact]
    public async Task ReturnsDistinctPassagesInEngineOrderAndMarksTheRepresentative()
    {
        string id = await _site.AddFileAsync("deck.pdf", "%PDF"u8.ToArray());
        _search.Candidates = d => [C(d, 27, "page 28 light probe"), C(d, 11, "page 12 light probe"), C(d, 45, "page 46 sh")];
        MatchingPassageResult result = await Service.GetPassagesAsync(Keyword(), Item(id, ChunkIdentity.Generate(id, 11)));

        Assert.Equal(MatchingPassageStatus.Success, result.Status);
        Assert.True(result.RepresentativeFound);
        Assert.Equal([1, 2, 3], result.Passages.Select(p => p.RelevanceRank));
        Assert.True(result.Passages[1].IsRepresentative);
        Assert.Equal(["page 28 light probe", "page 46 sh"], result.Additional.Select(p => p.Snippet[0].Text));
        Assert.Equal(3, result.CandidateCount);
        Assert.Equal(id, Assert.Single(_search.Calls).DocumentId);
    }

    /// <summary>A candidate whose text verifiably reproduces original lines start..end.</summary>
    private static PassageCandidate Spanned(PassageCandidate c, int start, int end) => c with
    {
        Content = string.Join("\n", Enumerable.Repeat(c.Content, end - start + 1)),
        Location = new DocumentSourceLocation { StartLine = start, EndLine = end },
        SourceSpans = [0, end - start + 1, start],
    };

    [Fact]
    public async Task OverlappingCandidateNeverDisplacesTheRepresentative()
    {
        string id = await _site.AddFileAsync("code.hlsl", "x"u8.ToArray());
        string rep = ChunkIdentity.Generate(id, 1);
        _search.Candidates = d =>
        [
            Spanned(C(d, 0, "outer"), 100, 150),
            Spanned(C(d, 1, "inner"), 105, 145),
            Spanned(C(d, 2, "far"), 250, 280),
        ];
        MatchingPassageResult result = await Service.GetPassagesAsync(Keyword(), Item(id, rep));
        Assert.Equal([rep, ChunkIdentity.Generate(id, 2)], result.Passages.Select(p => p.ChunkId));
        Assert.Equal(1, result.DuplicateCount);
    }

    [Fact]
    public async Task LimitsBoundPassagesSnippetsAndResponseSize()
    {
        string id = await _site.AddFileAsync("big.txt", "x"u8.ToArray());
        _search.HasMore = true;
        _search.Candidates = d => Enumerable.Range(0, 20).Select(i => C(d, i, new string((char)('a' + i % 26), 300), new DocumentSourceLocation { StartLine = i * 10 + 1, EndLine = i * 10 + 5 })).ToList();
        MatchingPassageResult result = await Service.GetPassagesAsync(Keyword(), Item(id, ChunkIdentity.Generate(id, 99)));

        Assert.Equal(8, Assert.Single(_search.Calls).Limit);               // CandidateLimit
        Assert.Equal(8, result.CandidateCount);
        Assert.All(result.Passages, p => Assert.True(p.Snippet.Sum(s => s.Text.Length) <= 121)); // 120 + ellipsis
        Assert.True(result.Passages.Count <= 4);                            // MaxPassagesPerDocument
        Assert.True(result.Passages.Sum(p => p.Snippet.Sum(s => s.Text.Length)) <= 400); // MaxResponseCharacters
        Assert.True(result.IsTruncated);
        Assert.True(result.HasMoreCandidates);
        Assert.False(result.RepresentativeFound);
    }

    [Fact]
    [Trait("Category", "Embedding")]
    public async Task HybridReusesTheOriginalThresholdAndEmbedsTheQueryOncePerContext()
    {
        string a = await _site.AddFileAsync("a.txt", "x"u8.ToArray());
        string b = await _site.AddFileAsync("b.txt", "x"u8.ToArray());
        SearchContext context = Hybrid(0.6);
        await Service.GetPassagesAsync(context, Item(a, ChunkIdentity.Generate(a, 0)));
        await Service.GetPassagesAsync(context, Item(b, ChunkIdentity.Generate(b, 0)));
        await Service.GetPassagesAsync(context, Item(a, ChunkIdentity.Generate(a, 0)));

        Assert.Equal(1, _embedding.Calls);
        Assert.All(_search.Calls, c => Assert.Equal(0.6, c.Threshold));
        Assert.All(_search.Calls, c => Assert.Equal(384, c.Vector!.Length));
        Assert.All(_search.Calls, c => Assert.Same(context, c.Context));

        // Keyword expansions never embed and use no threshold.
        await Service.GetPassagesAsync(Keyword(), Item(a, ChunkIdentity.Generate(a, 0)));
        Assert.Equal(1, _embedding.Calls);
        Assert.Equal(0.0, _search.Calls[^1].Threshold);
    }

    [Fact]
    [Trait("Category", "Embedding")]
    public async Task ConfiguredPassageThresholdCanOnlyBeStricter()
    {
        await using PreviewTestSite weaker = CreateSite(new() { ["MatchingPassages:RankingScoreThreshold"] = "0.3" });
        await weaker.SeedCrawlersAsync();
        string id = await weaker.AddFileAsync("t.txt", "x"u8.ToArray());
        await weaker.Services.GetRequiredService<IMatchingPassageService>().GetPassagesAsync(Hybrid(0.6), Item(id, ChunkIdentity.Generate(id, 0)));
        Assert.Equal(0.6, _search.Calls[^1].Threshold);

        await using PreviewTestSite stricter = CreateSite(new() { ["MatchingPassages:RankingScoreThreshold"] = "0.8" });
        await stricter.SeedCrawlersAsync();
        string id2 = await stricter.AddFileAsync("t.txt", "x"u8.ToArray());
        await stricter.Services.GetRequiredService<IMatchingPassageService>().GetPassagesAsync(Hybrid(0.6), Item(id2, ChunkIdentity.Generate(id2, 0)));
        Assert.Equal(0.8, _search.Calls[^1].Threshold);
    }

    [Fact]
    [Trait("Category", "Embedding")]
    public async Task HybridPolicyKeepsLiteralMatchesAndStrongSemanticPassagesOnly()
    {
        string id = await _site.AddFileAsync("gi.pdf", "%PDF"u8.ToArray());
        PassageCandidate Scored(int ordinal, double score, params SnippetSegment[] snippet) =>
            new(ChunkIdentity.Generate(id, ordinal), id, ordinal, string.Concat(snippet.Select(s => s.Text)), snippet, null, null, score, null);
        _search.Candidates = _ =>
        [
            Scored(0, 0.96, new("Light", true), new(" ", false), new("Probe", true), new(" placement.", false)),
            Scored(1, 0.90, new SnippetSegment("Spherical Harmonicsによる照明情報の補間。", false)),             // semantic, strong
            Scored(2, 0.79, new("Payroll ", false), new("proce", true), new("ssing deadlines.", false)), // typo match only
            Scored(3, 0.78, new SnippetSegment("最後に 御清聴ありがとうございました", false)),                    // semantic, weak
            Scored(4, 0.81, new("Reflection ", false), new("probe", true), new("s capture cubemaps.", false)), // literal prefix
        ];
        MatchingPassageResult result = await Service.GetPassagesAsync(Hybrid(), Item(id, ChunkIdentity.Generate(id, 0)));
        Assert.Equal([0, 1, 4], result.Passages.Select(p => p.SourceOrder));
        Assert.Equal(2, result.BelowRelevanceCount);
        Assert.Equal([1, 2, 5], result.Passages.Select(p => p.RelevanceRank)); // engine positions, never renumbered

        // Keyword mode applies no semantic policy: every engine match is a passage (up to the limit of 4 here).
        MatchingPassageResult keyword = await Service.GetPassagesAsync(Keyword(), Item(id, ChunkIdentity.Generate(id, 0)));
        Assert.Equal(0, keyword.BelowRelevanceCount);
        Assert.Equal(4, keyword.Passages.Count);
        Assert.True(keyword.IsTruncated);
    }

    [Fact]
    public async Task ARevisionChangeSinceTheSearchIsReportedInsteadOfMixingPassages()
    {
        string id = await _site.AddFileAsync("changed.txt", "x"u8.ToArray());
        DateTimeOffset searched = DateTimeOffset.UtcNow.AddDays(-1);
        _search.Candidates = d => [C(d, 0, "new text", modified: DateTimeOffset.UtcNow)];
        MatchingPassageResult result = await Service.GetPassagesAsync(Keyword(), Item(id, ChunkIdentity.Generate(id, 0), searched));
        Assert.Equal(MatchingPassageStatus.Stale, result.Status);
        Assert.Empty(result.Passages);
    }

    // ── Authorization ─────────────────────────────────────────────────────

    [Fact]
    public async Task RestrictedCrawlerIsDeniedBeforeAnySearch()
    {
        string id = await _site.AddFileAsync("secret.txt", "x"u8.ToArray(), _site.BlockedCrawler, _site.BlockedRoot);
        MatchingPassageResult result = await Service.GetPassagesAsync(Keyword(), Item(id, ChunkIdentity.Generate(id, 0)));
        Assert.Equal(MatchingPassageStatus.Forbidden, result.Status);
        Assert.Empty(_search.Calls);
    }

    [Fact]
    public async Task WebPagesRequireTheWebContentPreviewOptIn()
    {
        string id = await _site.AddWebPageAsync("https://intranet.example/page");
        SearchPageItem item = Item(id, ChunkIdentity.Generate(id, 0)) with { SourceType = "web", Url = "https://intranet.example/page", Path = null };
        Assert.False(Service.IsExpansionCandidate(item, Keyword()));
        Assert.Equal(MatchingPassageStatus.Forbidden, (await Service.GetPassagesAsync(Keyword(), item)).Status);
        Assert.Empty(_search.Calls);
    }

    [Fact]
    public async Task RevocationAndDeletionTakeEffectOnTheNextRequest()
    {
        string id = await _site.AddFileAsync("revoked.txt", "x"u8.ToArray());
        SearchPageItem item = Item(id, ChunkIdentity.Generate(id, 0));
        Assert.Equal(MatchingPassageStatus.Success, (await Service.GetPassagesAsync(Keyword(), item)).Status);
        await _site.SetCrawlerAccessAsync(_site.AllowedCrawler, false);
        try { Assert.Equal(MatchingPassageStatus.Forbidden, (await Service.GetPassagesAsync(Keyword(), item)).Status); }
        finally { await _site.SetCrawlerAccessAsync(_site.AllowedCrawler, true); }

        File.Delete(_site.PathOf("revoked.txt"));
        Assert.Equal(MatchingPassageStatus.NotFound, (await Service.GetPassagesAsync(Keyword(), item)).Status);
    }

    [Theory]
    [InlineData("C:\\Windows\\win.ini")]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("documentId != \"x\"")]
    [InlineData("")]
    public async Task ModifiedOrForeignDocumentIdentifiersAreRejected(string documentId)
    {
        MatchingPassageResult result = await Service.GetPassagesAsync(Keyword(), Item(documentId, ChunkIdentity.Generate("x", 0)));
        Assert.NotEqual(MatchingPassageStatus.Success, result.Status);
        Assert.Empty(_search.Calls);
    }

    [Fact]
    public async Task MissingContextOrRepresentativeIsAnInvalidRequest()
    {
        string id = await _site.AddFileAsync("a.txt", "x"u8.ToArray());
        Assert.Equal(MatchingPassageStatus.InvalidRequest, (await Service.GetPassagesAsync(null!, Item(id, "x"))).Status);
        Assert.Equal(MatchingPassageStatus.InvalidRequest, (await Service.GetPassagesAsync(Keyword(), Item(id, ""))).Status);
    }

    [Fact]
    public async Task EngineFailureIsLocalAndRetryable()
    {
        string id = await _site.AddFileAsync("a.txt", "x"u8.ToArray());
        _search.Fail = true;
        Assert.Equal(MatchingPassageStatus.Unavailable, (await Service.GetPassagesAsync(Keyword(), Item(id, ChunkIdentity.Generate(id, 0)))).Status);
    }

    [Fact]
    public async Task DisabledFeatureReturnsNothingAndOffersNoExpansion()
    {
        await using PreviewTestSite off = CreateSite(new() { ["MatchingPassages:Enabled"] = "false" });
        await off.SeedCrawlersAsync();
        string id = await off.AddFileAsync("a.txt", "x"u8.ToArray());
        IMatchingPassageService service = off.Services.GetRequiredService<IMatchingPassageService>();
        Assert.False(service.IsExpansionCandidate(Item(id, "c"), Keyword()));
        Assert.Equal(MatchingPassageStatus.Disabled, (await service.GetPassagesAsync(Keyword(), Item(id, ChunkIdentity.Generate(id, 0)))).Status);
        Assert.Empty(_search.Calls);
    }

    [Fact]
    public async Task PreviewTextPolicyAlsoGovernsPassages()
    {
        await using PreviewTestSite noText = CreateSite(new() { ["DocumentPreview:AllowExtractedTextPreview"] = "false" });
        await noText.SeedCrawlersAsync();
        string id = await noText.AddFileAsync("a.txt", "x"u8.ToArray());
        IMatchingPassageService service = noText.Services.GetRequiredService<IMatchingPassageService>();
        Assert.False(service.IsEnabled);
        Assert.Equal(MatchingPassageStatus.Disabled, (await service.GetPassagesAsync(Keyword(), Item(id, ChunkIdentity.Generate(id, 0)))).Status);
    }

    [Fact]
    public void InvalidConfigurationStopsStartup()
    {
        Exception? error = Record.Exception(() =>
        {
            PreviewTestSite bad = CreateSite(new() { ["MatchingPassages:OverlapThreshold"] = "1.5" });
            _ = bad.Services.GetRequiredService<IMatchingPassageService>();
        });
        Assert.NotNull(error);
    }

    [Fact]
    public void SnippetBoundCutsInsideTheLastSegment()
    {
        IReadOnlyList<SnippetSegment> bounded = MatchingPassageService.Bound([new("abcd", false), new("efgh", true), new("ijkl", false)], 6);
        Assert.Equal(["abcd", "ef", "\u2026"], bounded.Select(s => s.Text));
        Assert.True(bounded[1].IsHighlighted);
    }
}
