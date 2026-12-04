using Lantern.Core.DocumentAccess;
using Lantern.Core.Search;
using Lantern.Web.Components.Search;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Lantern.IntegrationTests.MatchingPassages;

[Trait("Category", "Component")]
public sealed class MatchingPassageListRenderingTests
{
    private static readonly SearchPageItem Item = new("doc", "Rendering Architecture", null, "C:\\Docs\\r.pdf", "snippet", "PDF",
        SourceType: "file", Extension: ".pdf", DocumentAccess: new DocumentAccessInfo(true, true, "/open", "/download"),
        RepresentativeChunkId: new string('a', 64));

    private static readonly SearchContext Context = new("light probe", SearchMode.Hybrid, null, "lantern-granite", 0.5, 0.6);

    private static MatchingPassage P(string id, int rank, int order, int? page, bool representative = false, params SnippetSegment[] snippet) =>
        new(id, "doc", snippet.Length > 0 ? snippet : [new($"passage {id}", false)],
            page == null ? null : new DocumentSourceLocation { StartPage = page }.Validate(), rank, order, representative);

    private static MatchingPassageResult Ok(params MatchingPassage[] passages) =>
        new(MatchingPassageStatus.Success, "doc", passages, passages.Length + 2, 1, false, false, passages.Any(p => p.IsRepresentative));

    private static async Task<string> RenderAsync(MatchingPassageResult result, int initial = 3)
    {
        ServiceCollection services = new();
        services.AddSingleton<IMatchingPassageService>(new Stub(result));
        services.AddLogging();
        await using ServiceProvider provider = services.BuildServiceProvider();
        await using HtmlRenderer renderer = new(provider, NullLoggerFactory.Instance);
        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var output = await renderer.RenderComponentAsync<MatchingPassageList>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(MatchingPassageList.Item)] = Item,
                [nameof(MatchingPassageList.Context)] = Context,
                [nameof(MatchingPassageList.Id)] = "passages-0",
                [nameof(MatchingPassageList.InitialCount)] = initial,
            }));
            string html = System.Text.RegularExpressions.Regex.Replace(output.ToHtmlString(), "&#x([0-9A-Fa-f]+);", m =>
            {
                int code = Convert.ToInt32(m.Groups[1].Value, 16);
                return code is '<' or '>' or '&' or '"' or '\'' ? m.Value : char.ConvertFromUtf32(code);
            });
            return System.Text.RegularExpressions.Regex.Replace(html, " b-[a-z0-9]{10}", "");
        });
    }

    [Fact]
    public async Task ShowsAdditionalPassagesWithoutRepeatingTheRepresentative()
    {
        string html = await RenderAsync(Ok(P(new string('a', 64), 1, 11, 12, representative: true), P("b", 2, 27, 28), P("c", 3, 45, 46)));
        Assert.DoesNotContain("passage " + new string('a', 64), html);
        Assert.Contains("Additional matching passages <span class=\"passages-count\">(2)</span>", html);
        Assert.Contains("Page 28", html);
        Assert.Contains("Page 46", html);
        Assert.Contains("<span class=\"passage-badge\">Best match</span>", html); // best of the additional passages
        Assert.Contains("aria-label=\"Preview this passage: Page 28\"", html);
        Assert.Contains("role=\"region\"", html);
        Assert.Contains("id=\"passages-0\"", html);
        Assert.Contains("aria-pressed=\"true\">Relevance</button>", html);
    }

    [Fact]
    public async Task UntrustedPassageTextIsEncodedAndHighlightsAreStructured()
    {
        string html = await RenderAsync(Ok(P("x", 2, 1, 3, false, new("<img src=x onerror=alert(1)> ", false), new("Light", true), new(" \u0001marker\u0002", false))));
        Assert.DoesNotContain("<img src=x", html);
        Assert.Contains("&lt;img src=x onerror=alert(1)&gt;", html);
        Assert.Contains("<strong class=\"search-highlight\">Light</strong>", html);
    }

    [Fact]
    public async Task InitialCountLimitsVisiblePassagesAndOffersShowMore()
    {
        MatchingPassage[] passages = Enumerable.Range(0, 6).Select(i => P($"p{i}", i + 1, i, i + 1)).ToArray();
        string html = await RenderAsync(Ok(passages), initial: 2);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(html, "class=\"passage\"").Count);
        Assert.Contains("Show more (4)", html);
    }

    [Fact]
    public async Task LimitedListsSayTheListIsBoundedRatherThanExhaustive()
    {
        string html = await RenderAsync(Ok(P("b", 2, 1, 2)) with { HasMoreCandidates = true });
        Assert.Contains("Showing the best matches found; the list is limited.", html);
    }

    [Theory]
    [InlineData(MatchingPassageStatus.Forbidden, "Matching passages are not available for this document.")]
    [InlineData(MatchingPassageStatus.Stale, "This document changed after you searched.")]
    [InlineData(MatchingPassageStatus.NotFound, "This document is no longer available.")]
    [InlineData(MatchingPassageStatus.Unavailable, "Matching passages are temporarily unavailable.")]
    public async Task FailuresStayLocalToTheResult(MatchingPassageStatus status, string message)
    {
        string html = await RenderAsync(MatchingPassageResult.Fail(status, "doc"));
        Assert.Contains(message, html);
        Assert.Contains("role=\"alert\"", html);
        Assert.Equal(status == MatchingPassageStatus.Unavailable, html.Contains(">Retry</button>"));
    }

    [Fact]
    public async Task EmptyResultIsAConciseMessageNotAnError()
    {
        string html = await RenderAsync(Ok(P(new string('a', 64), 1, 0, 1, representative: true)));
        Assert.Contains("No additional matching passages.", html);
        Assert.DoesNotContain("role=\"alert\"", html);
    }

    private sealed class Stub(MatchingPassageResult result) : IMatchingPassageService
    {
        public bool IsEnabled => true;
        public bool IsExpansionCandidate(SearchPageItem item, SearchContext? context) => true;
        public Task<MatchingPassageResult> GetPassagesAsync(SearchContext context, SearchPageItem item, CancellationToken cancellationToken = default) => Task.FromResult(result);
    }
}

[Trait("Category", "Component")]
public sealed class SearchPagePassageTests
{
    [Fact]
    public async Task ResultsOfferExpansionWithoutRequestingAnyPassages()
    {
        string dir = Path.Combine(Path.GetTempPath(), "lantern-passage-ui-" + Guid.NewGuid().ToString("N"));
        OfflineLanternHost host = new(dir);
        Counting counting = new();
        WebApplicationFactory<Program> app = host.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("DocumentAccess:Enabled", "true");
            builder.UseSetting("HybridSearch:Enabled", "true");
            builder.UseSetting("Embedding:Enabled", "false");
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<ISearchService>(new ContextSearch());
                services.AddSingleton<IMatchingPassageService>(counting);
            });
        });
        try
        {
            using HttpClient client = app.CreateClient();
            string html = await client.GetStringAsync("/search?q=light&mode=keyword");
            Assert.Contains("Approved document", html);
            // Only the approved result offers expansion; it starts collapsed.
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "class=\"copy-btn passages-toggle"));
            Assert.Contains("aria-expanded=\"false\" aria-controls=\"passages-0\"", html);
            Assert.Contains("aria-label=\"Show matching passages: Approved document\"", html);
            Assert.DoesNotContain("class=\"passages\"", html);
            // Lazy: rendering results never requests passages.
            Assert.Equal(0, counting.Requests);
            // One ordinary result per document is unchanged.
            Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(html, "class=\"result-item").Count);
        }
        finally
        {
            await app.DisposeAsync();
            await host.DisposeAsync();
            OfflineLanternHost.ClearDatabasePool(dir);
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    private sealed class Counting : IMatchingPassageService
    {
        public int Requests;
        public bool IsEnabled => true;
        public bool IsExpansionCandidate(SearchPageItem item, SearchContext? context) => context != null && item.DocumentAccess != null;
        public Task<MatchingPassageResult> GetPassagesAsync(SearchContext context, SearchPageItem item, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Requests);
            return Task.FromResult(MatchingPassageResult.Fail(MatchingPassageStatus.Unavailable, item.Id));
        }
    }

    private sealed class ContextSearch : ISearchService
    {
        private static SearchPageResponse Response(string query, int page, SearchMode mode) => new(
        [
            new SearchPageItem("approved", "Approved document", null, "C:\\Docs\\a.pdf", "snippet", "PDF",
                SourceType: "file", Extension: ".pdf",
                DocumentAccess: new DocumentAccessInfo(true, false, "/documents/YXBwcm92ZWQ/open", null),
                RepresentativeChunkId: new string('a', 64)),
            new SearchPageItem("unapproved", "Unapproved document", null, "C:\\Docs\\b.pdf", "snippet", "PDF",
                SourceType: "file", Extension: ".pdf", RepresentativeChunkId: new string('b', 64)),
        ], 2, page, 10, query, Context: new SearchContext(query, mode, null, null, 0, 0));

        public Task<SearchPageResponse> SearchPageAsync(string query, int page, CancellationToken ct = default) => Task.FromResult(Response(query, page, SearchMode.Keyword));
        public Task<SearchPageResponse> SearchPageAsync(string query, int page, SearchFilters? filters, CancellationToken ct) => Task.FromResult(Response(query, page, SearchMode.Keyword));
        public Task<SearchPageResponse> SearchChunksPageAsync(string query, int page, SearchMode mode, CancellationToken ct = default) => Task.FromResult(Response(query, page, mode));
        public Task<SearchPageResponse> SearchChunksPageAsync(string query, int page, SearchMode mode, SearchFilters? filters, CancellationToken ct = default) => Task.FromResult(Response(query, page, mode));
        public Task<SearchResult> SearchAsync(string indexUid, string query, CancellationToken ct = default) => throw new NotSupportedException();
        public Task IndexDocumentAsync(string indexUid, SearchDocument document, CancellationToken ct = default) => throw new NotSupportedException();
        public Task DeleteIndexAsync(string indexUid, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
