using System.Net;
using System.Text.RegularExpressions;
using Lantern.Core.Administration;
using Lantern.Core.Search;
using Lantern.Infrastructure.Search;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Lantern.IntegrationTests;

[Trait("Category", "Component")]
public sealed class SearchUiTests
{
    [Fact]
    public async Task PublicSearchRendersBothModesAndRestoresModeFromUrl()
    {
        await using var site = new SearchSite();
        string landing = await site.GetAsync("/");
        AssertSelector(landing, SearchMode.Keyword);
        Assert.Empty(site.Search.Requests);

        string keyword = await site.GetAsync("/search?q=rendering");
        AssertSelector(keyword, SearchMode.Keyword);
        Assert.Contains("Keyword result", keyword);
        Assert.Equal(("rendering", 1, SearchMode.Keyword, null), site.Search.Requests.Last());

        const string hybridUrl = "/search?q=rendering&mode=hybrid";
        for (int load = 0; load < 2; load++)
        {
            string hybrid = await site.GetAsync(hybridUrl);
            AssertSelector(hybrid, SearchMode.Hybrid);
            Assert.Contains("Hybrid result", hybrid);
            Assert.Equal(("rendering", 1, SearchMode.Hybrid, null), site.Search.Requests.Last());
        }

        string subsequent = await site.GetAsync("/search?q=missing&mode=hybrid");
        AssertSelector(subsequent, SearchMode.Hybrid);
        Assert.Contains("No documents matched", subsequent);
        Assert.Equal(("missing", 1, SearchMode.Hybrid, null), site.Search.Requests.Last());
    }

    [Theory]
    [InlineData("keyword", SearchMode.Keyword)]
    [InlineData("hybrid", SearchMode.Hybrid)]
    public async Task CategoryAndPaginationLinksPreserveModeAndApplyFilters(string modeParam, SearchMode mode)
    {
        await using var site = new SearchSite();
        await site.AddCategoryAsync();

        string root = await site.GetAsync($"/search?q=rendering&mode={modeParam}");
        string category = $"/search?q=rendering&page=1&mode={modeParam}&category=reports";
        Assert.Contains(category, WebUtility.HtmlDecode(root));

        string filtered = await site.GetAsync(category);
        AssertSelector(filtered, mode);
        Assert.Equal(("rendering", 1, mode, "reports"), site.Search.Requests.Last());
        Assert.Contains(mode == SearchMode.Hybrid ? "Showing 1 document on this page" : "About 20 results", filtered);
        Assert.Contains($"href=\"/search?q=rendering&page=1&mode={modeParam}\"", WebUtility.HtmlDecode(filtered));

        string next = $"/search?q=rendering&page=2&mode={modeParam}&category=reports";
        Assert.Contains(next, WebUtility.HtmlDecode(filtered));
        string lastPage = await site.GetAsync(next);
        AssertSelector(lastPage, mode);
        Assert.DoesNotContain($"/search?q=rendering&page=3&mode={modeParam}", WebUtility.HtmlDecode(lastPage));
        Assert.Contains(mode == SearchMode.Hybrid ? "Page 2</span>" : "Page 2 of 2</span>", lastPage);
        Assert.Equal(("rendering", 2, mode, "reports"), site.Search.Requests.Last());
    }

    [Theory]
    [InlineData(false, "Hybrid search is temporarily unavailable.")]
    [InlineData(true, "Hybrid search failed.")]
    public async Task HybridOutageKeepsSelectorAndNeverRunsKeyword(bool ready, string error)
    {
        await using var site = new SearchSite(ready: ready);
        site.Search.FailHybrid = true;

        AssertSelector(await site.GetAsync("/search"), SearchMode.Keyword);
        string html = await site.GetAsync("/search?q=rendering&mode=hybrid");
        AssertSelector(html, SearchMode.Hybrid);
        Assert.Contains(error, html);
        if (ready)
            Assert.Equal(("rendering", 1, SearchMode.Hybrid, null), Assert.Single(site.Search.Requests));
        else
            Assert.Empty(site.Search.Requests);
    }

    [Fact]
    public async Task DisabledHybridHidesSelectorAndOffersExplicitKeywordSearch()
    {
        await using var site = new SearchSite(enabled: false);
        Assert.DoesNotContain("search-mode-row", await site.GetAsync("/search"));
        string hybrid = await site.GetAsync("/search?q=rendering&mode=hybrid");
        Assert.DoesNotContain("search-mode-row", hybrid);
        Assert.Contains("Hybrid search is disabled.", hybrid);
        Assert.Contains("Search by keyword", hybrid);
        Assert.Empty(site.Search.Requests);

        string keyword = await site.GetAsync("/search?q=rendering&mode=keyword");
        Assert.DoesNotContain("search-mode-row", keyword);
        Assert.Contains("Keyword result", keyword);
        Assert.Equal(("rendering", 1, SearchMode.Keyword, null), Assert.Single(site.Search.Requests));
    }

    private static void AssertSelector(string html, SearchMode selected)
    {
        var modes = Regex.Matches(html, """<input\b[^>]*name="search-mode"[^>]*>""");
        Assert.Equal(2, modes.Count);
        foreach (SearchMode mode in Enum.GetValues<SearchMode>())
        {
            string input = Assert.Single(modes, match => match.Value.Contains($"value=\"{mode}\"")).Value;
            Assert.Equal(mode == selected, Regex.IsMatch(input, """\schecked(?:\s|=|>)"""));
        }
    }

    private sealed class SearchSite : IAsyncDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "lantern-search-ui-" + Guid.NewGuid().ToString("N"));
        private readonly OfflineLanternHost _host;
        private readonly WebApplicationFactory<Program> _app;
        private readonly HttpClient _client;
        public RecordingSearch Search { get; } = new();

        public SearchSite(bool enabled = true, bool ready = true)
        {
            _host = new OfflineLanternHost(_directory);
            var readiness = new HybridSearchReadiness();
            readiness.SetReady(ready);
            _app = _host.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            {
                services.PostConfigure<HybridSearchOptions>(options => options.Enabled = enabled);
                services.AddSingleton(readiness);
                services.AddSingleton<ISearchService>(Search);
            }));
            _client = _app.CreateClient();
        }

        public Task<string> GetAsync(string path) => _client.GetStringAsync(path);

        public async Task AddCategoryAsync()
        {
            using var scope = _app.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<ISearchCategoryRepository>()
                .CreateAsync(new SearchCategory { Key = "reports", Name = "Reports" });
        }

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await _app.DisposeAsync();
            await _host.DisposeAsync();
            OfflineLanternHost.ClearDatabasePool(_directory);
            Directory.Delete(_directory, recursive: true);
        }
    }

    internal sealed class RecordingSearch(string? resultTitle = null) : ISearchService
    {
        public List<(string Query, int Page, SearchMode Mode, string? Category)> Requests { get; } = [];
        public bool FailHybrid { get; set; }

        public Task<SearchPageResponse> SearchPageAsync(string query, int page, CancellationToken ct = default) =>
            SearchPageAsync(query, page, null, ct);

        public Task<SearchPageResponse> SearchPageAsync(string query, int page, SearchFilters? filters, CancellationToken ct) =>
            SearchChunksPageAsync(query, page, SearchMode.Keyword, filters, ct);

        public Task<SearchPageResponse> SearchChunksPageAsync(string query, int page, SearchMode mode, CancellationToken ct = default) =>
            SearchChunksPageAsync(query, page, mode, null, ct);

        public Task<SearchPageResponse> SearchChunksPageAsync(string query, int page, SearchMode mode, SearchFilters? filters, CancellationToken ct = default)
        {
            Requests.Add((query, page, mode, filters?.CategoryKey));
            if (mode == SearchMode.Hybrid && FailHybrid)
                throw new SearchException("Simulated embedding failure.");
            var hits = query == "missing"
                ? Array.Empty<SearchPageItem>()
                : new SearchPageItem[] { new("result", resultTitle ?? $"{mode} result", null, null, null, null) };
            if (mode == SearchMode.Hybrid)
                return Task.FromResult(new SearchPageResponse(hits, null, page, 20, query,
                    HasNextPage: hits.Length > 0 && page == 1));
            return Task.FromResult(query == "missing"
                ? new SearchPageResponse(hits, 0, page, 10, query)
                : new SearchPageResponse(hits, 20, page, 10, query));
        }

        public Task<SearchResult> SearchAsync(string indexUid, string query, CancellationToken ct = default) => throw new NotSupportedException();
        public Task IndexDocumentAsync(string indexUid, SearchDocument document, CancellationToken ct = default) => throw new NotSupportedException();
        public Task DeleteIndexAsync(string indexUid, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
