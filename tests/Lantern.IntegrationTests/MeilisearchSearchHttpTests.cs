using System.Net;
using System.Text;
using System.Text.Json;
using Lantern.Core.Search;
using Lantern.Infrastructure.Search;
using Meilisearch;
using Microsoft.Extensions.Logging.Abstractions;

namespace Lantern.IntegrationTests;

[Trait("Category", "Component")]
public sealed class MeilisearchSearchHttpTests
{
    [Fact]
    [Trait("Category", "Embedding")]
    public async Task HybridRequestSendsScopedKeyAndMapsSearchHits()
    {
        using HttpClient http = new HttpClient(new SearchHandler(async (request, cancellationToken) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://search.test/indexes/test-chunks/search", request.RequestUri!.AbsoluteUri);
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            Assert.Equal("test-search-key", request.Headers.Authorization?.Parameter);
            using JsonDocument payload = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            JsonElement body = payload.RootElement;
            Assert.Equal("描画", body.GetProperty("q").GetString());
            Assert.Equal("documentId EXISTS AND documentId IS NOT NULL AND documentId IS NOT EMPTY AND extension = '.pdf'",
                body.GetProperty("filter").GetString());
            Assert.Equal("documentId", body.GetProperty("distinct").GetString());
            Assert.Equal(20, body.GetProperty("offset").GetInt32());
            Assert.Equal(21, body.GetProperty("limit").GetInt32());
            Assert.Equal("test-embedder", body.GetProperty("hybrid").GetProperty("embedder").GetString());
            Assert.Equal(0.5, body.GetProperty("hybrid").GetProperty("semanticRatio").GetDouble());
            Assert.Equal(0.6, body.GetProperty("rankingScoreThreshold").GetDouble(), precision: 9);
            return Json(HttpStatusCode.OK, """
                {"hits":[{"id":"test-chunk","documentId":"test-document","title":"Rendering","content":"Representative passage","sourceType":"web","uri":"https://example.test/report","modifiedAt":"2026-01-02T00:00:00Z","categoryIds":["guides"]}],"estimatedTotalHits":75}
                """);
        }))
        { BaseAddress = new Uri("https://search.test") };

        SearchPageResponse response = await CreateSearchService(http).SearchChunksPageAsync("描画", 2, SearchMode.Hybrid,
            new SearchFilters { Extension = ".pdf" });

        Assert.Null(response.TotalHits);
        Assert.False(response.HasNextPage);
        Assert.Equal(2, response.Page);
        SearchPageItem hit = Assert.Single(response.Items);
        Assert.Equal("test-document", hit.Id);
        Assert.Equal("Rendering", hit.Title);
        Assert.Equal("https://example.test/report", hit.Url);
        Assert.Equal("Representative passage", hit.Snippet);
        Assert.Equal(DateTimeOffset.Parse("2026-01-02T00:00:00Z"), hit.ModifiedAt);
        Assert.Equal("guides", Assert.Single(Assert.IsType<string[]>(hit.CategoryIds)));
    }

    [Fact]
    [Trait("Category", "Embedding")]
    public async Task HybridRequest_ExplicitThreshold_SendsConfiguredValue()
    {
        double? capturedThreshold = null;
        using HttpClient http = new HttpClient(new SearchHandler(async (request, cancellationToken) =>
        {
            using JsonDocument payload = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            JsonElement body = payload.RootElement;
            capturedThreshold = body.TryGetProperty("rankingScoreThreshold", out JsonElement t) ? t.GetDouble() : null;
            return Json(HttpStatusCode.OK, """{"hits":[],"estimatedTotalHits":0}""");
        }))
        { BaseAddress = new Uri("https://search.test") };

        await CreateSearchService(http, rankingScoreThreshold: 0.75).SearchChunksPageAsync("test", 1, SearchMode.Hybrid);

        Assert.Equal(0.75, capturedThreshold);
    }

    [Fact]
    [Trait("Category", "Embedding")]
    public async Task HybridRequest_ThresholdZero_OmitsThresholdFromRequest()
    {
        bool thresholdPresent = false;
        using HttpClient http = new HttpClient(new SearchHandler(async (request, cancellationToken) =>
        {
            using JsonDocument payload = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            JsonElement body = payload.RootElement;
            thresholdPresent = body.TryGetProperty("rankingScoreThreshold", out _);
            return Json(HttpStatusCode.OK, """{"hits":[],"estimatedTotalHits":0}""");
        }))
        { BaseAddress = new Uri("https://search.test") };

        await CreateSearchService(http, rankingScoreThreshold: 0.0).SearchChunksPageAsync("test", 1, SearchMode.Hybrid);

        Assert.False(thresholdPresent, "rankingScoreThreshold must not be sent when threshold is 0.0.");
    }

    [Fact]
    public async Task KeywordSearch_NeverSendsRankingScoreThreshold()
    {
        bool thresholdPresent = false;
        using HttpClient http = new HttpClient(new SearchHandler(async (request, cancellationToken) =>
        {
            using JsonDocument payload = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            JsonElement body = payload.RootElement;
            thresholdPresent = body.TryGetProperty("rankingScoreThreshold", out _);
            return Json(HttpStatusCode.OK, """{"hits":[],"estimatedTotalHits":0}""");
        }))
        { BaseAddress = new Uri("https://search.test") };

        await CreateSearchService(http, rankingScoreThreshold: 0.6).SearchChunksPageAsync("test", 1, SearchMode.Keyword);

        Assert.False(thresholdPresent, "rankingScoreThreshold must not be sent for keyword search.");
    }

    [Fact]
    [Trait("Category", "Embedding")]
    public async Task HybridRequest_LogRankingScoresEnabled_SendsShowRankingScore()
    {
        bool showRankingScorePresent = false;
        using HttpClient http = new HttpClient(new SearchHandler(async (request, cancellationToken) =>
        {
            using JsonDocument payload = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            JsonElement body = payload.RootElement;
            showRankingScorePresent = body.TryGetProperty("showRankingScore", out JsonElement v) && v.GetBoolean();
            return Json(HttpStatusCode.OK, """{"hits":[],"estimatedTotalHits":0}""");
        }))
        { BaseAddress = new Uri("https://search.test") };

        await CreateSearchService(http, logRankingScores: true).SearchChunksPageAsync("test", 1, SearchMode.Hybrid);

        Assert.True(showRankingScorePresent, "showRankingScore must be sent when LogRankingScores is enabled.");
    }

    [Fact]
    public async Task KeywordSearch_LogRankingScoresDisabled_OmitsShowRankingScore()
    {
        bool showRankingScorePresent = false;
        using HttpClient http = new HttpClient(new SearchHandler(async (request, cancellationToken) =>
        {
            using JsonDocument payload = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            JsonElement body = payload.RootElement;
            showRankingScorePresent = body.TryGetProperty("showRankingScore", out _);
            return Json(HttpStatusCode.OK, """{"hits":[],"estimatedTotalHits":0}""");
        }))
        { BaseAddress = new Uri("https://search.test") };

        await CreateSearchService(http, logRankingScores: false).SearchChunksPageAsync("test", 1, SearchMode.Keyword);

        Assert.False(showRankingScorePresent, "showRankingScore must not be sent for keyword search when LogRankingScores is disabled.");
    }

    [Fact]
    [Trait("Category", "Embedding")]
    public async Task HybridRequest_AlwaysSendsShowRankingScore()
    {
        bool showRankingScorePresent = false;
        using HttpClient http = new HttpClient(new SearchHandler(async (request, cancellationToken) =>
        {
            using JsonDocument payload = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            JsonElement body = payload.RootElement;
            showRankingScorePresent = body.TryGetProperty("showRankingScore", out JsonElement v) && v.GetBoolean();
            return Json(HttpStatusCode.OK, """{"hits":[],"estimatedTotalHits":0}""");
        }))
        { BaseAddress = new Uri("https://search.test") };

        // Even with LogRankingScores=false, hybrid search must request scores for app-side filtering.
        await CreateSearchService(http, logRankingScores: false).SearchChunksPageAsync("test", 1, SearchMode.Hybrid);

        Assert.True(showRankingScorePresent, "Hybrid search must always send showRankingScore:true for app-side filtering.");
    }

    [Fact]
    [Trait("Category", "Embedding")]
    public async Task HybridRequest_AppSideFiltering_ExcludesChunksBelowThreshold()
    {
        using HttpClient http = new HttpClient(new SearchHandler((_, _) => Task.FromResult(Json(HttpStatusCode.OK, """
            {"hits":[
              {"id":"chunk-high","documentId":"doc-high","title":"Relevant","content":"Light Probe","sourceType":"file","uri":"file:///C:/docs/relevant.pptx","_rankingScore":0.85},
              {"id":"chunk-low","documentId":"doc-low","title":"Unrelated","content":"test placeholder","sourceType":"file","uri":"file:///C:/docs/unrelated.ods","_rankingScore":0.52}
            ],"estimatedTotalHits":2}
            """))))
        { BaseAddress = new Uri("https://search.test") };

        SearchPageResponse response = await CreateSearchService(http, rankingScoreThreshold: 0.6).SearchChunksPageAsync("Light", 1, SearchMode.Hybrid);

        SearchPageItem included = Assert.Single(response.Items);
        Assert.Equal("doc-high", included.Id);
        Assert.Equal("Relevant", included.Title);
    }

    [Fact]
    [Trait("Category", "Embedding")]
    public async Task HybridRequest_AppSideFiltering_IncludesChunksAtExactThreshold()
    {
        using HttpClient http = new HttpClient(new SearchHandler((_, _) => Task.FromResult(Json(HttpStatusCode.OK, """
            {"hits":[
              {"id":"chunk-exact","documentId":"doc-exact","title":"Exact","content":"something","sourceType":"file","uri":"file:///C:/docs/exact.pdf","_rankingScore":0.6},
              {"id":"chunk-below","documentId":"doc-below","title":"Below","content":"something else","sourceType":"file","uri":"file:///C:/docs/below.pdf","_rankingScore":0.5999}
            ],"estimatedTotalHits":2}
            """))))
        { BaseAddress = new Uri("https://search.test") };

        SearchPageResponse response = await CreateSearchService(http, rankingScoreThreshold: 0.6).SearchChunksPageAsync("test", 1, SearchMode.Hybrid);

        SearchPageItem included = Assert.Single(response.Items);
        Assert.Equal("doc-exact", included.Id);
    }

    [Fact]
    [Trait("Category", "Embedding")]
    public async Task HybridRequest_AppSideFiltering_PassesChunksWithNoScore()
    {
        // When _rankingScore is absent (null), the chunk must not be filtered.
        using HttpClient http = new HttpClient(new SearchHandler((_, _) => Task.FromResult(Json(HttpStatusCode.OK, """
            {"hits":[
              {"id":"chunk-no-score","documentId":"doc-no-score","title":"NoScore","content":"something","sourceType":"file","uri":"file:///C:/docs/no-score.pdf"}
            ],"estimatedTotalHits":1}
            """))))
        { BaseAddress = new Uri("https://search.test") };

        SearchPageResponse response = await CreateSearchService(http, rankingScoreThreshold: 0.6).SearchChunksPageAsync("test", 1, SearchMode.Hybrid);

        Assert.Single(response.Items);
    }

    [Fact]
    public async Task KeywordSearch_AppSideFiltering_DoesNotFilter()
    {
        // Keyword search must NOT apply score filtering regardless of threshold config.
        using HttpClient http = new HttpClient(new SearchHandler((_, _) => Task.FromResult(Json(HttpStatusCode.OK, """
            {"hits":[
              {"id":"chunk-low-score","documentId":"doc-low","title":"Low","content":"something","sourceType":"file","uri":"file:///C:/docs/low.pdf","_rankingScore":0.1}
            ],"estimatedTotalHits":1}
            """))))
        { BaseAddress = new Uri("https://search.test") };

        SearchPageResponse response = await CreateSearchService(http, rankingScoreThreshold: 0.6).SearchChunksPageAsync("test", 1, SearchMode.Keyword);

        Assert.Single(response.Items);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, """{"message":"Invalid filter","code":"invalid_search_filter","type":"invalid_request","link":""}""")]
    [InlineData(HttpStatusCode.OK, """{"hits":null,"estimatedTotalHits":0}""")]
    [InlineData(HttpStatusCode.OK, """{"hits":[{"id":"missing-document-id"}],"estimatedTotalHits":1}""")]
    [InlineData(HttpStatusCode.OK, """{"hits":[{"id":"blank-document-id","documentId":" "}],"estimatedTotalHits":1}""")]
    [Trait("Category", "Embedding")]
    public async Task InvalidResponseSurfacesSearchError(HttpStatusCode status, string body)
    {
        using HttpClient http = new HttpClient(new SearchHandler((_, _) => Task.FromResult(Json(status, body))))
        {
            BaseAddress = new Uri("https://search.test")
        };

        await Assert.ThrowsAsync<SearchException>(() => CreateSearchService(http).SearchChunksPageAsync("report", 1, SearchMode.Hybrid));
    }

    private static MeilisearchSearchService CreateSearchService(
        HttpClient http, double rankingScoreThreshold = 0.6, bool logRankingScores = false) =>
        new(new TestMeilisearchClientFactory(new MeilisearchClient(http, "test-search-key")), new MeilisearchOptions(),
            NullLogger<MeilisearchSearchService>.Instance,
            hybridOptions: new HybridSearchOptions
            {
                Enabled = true,
                ChunkIndexName = "test-chunks",
                EmbedderName = "test-embedder",
                SemanticRatio = 0.5,
                RankingScoreThreshold = rankingScoreThreshold,
                LogRankingScores = logRankingScores
            });

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class SearchHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            respond(request, cancellationToken);
    }
}
