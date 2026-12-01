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

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, """{"message":"Invalid filter","code":"invalid_search_filter","type":"invalid_request","link":""}""")]
    [InlineData(HttpStatusCode.OK, """{"hits":null,"estimatedTotalHits":0}""")]
    [InlineData(HttpStatusCode.OK, """{"hits":[{"id":"missing-document-id"}],"estimatedTotalHits":1}""")]
    [InlineData(HttpStatusCode.OK, """{"hits":[{"id":"blank-document-id","documentId":" "}],"estimatedTotalHits":1}""")]
    public async Task InvalidResponseSurfacesSearchError(HttpStatusCode status, string body)
    {
        using HttpClient http = new HttpClient(new SearchHandler((_, _) => Task.FromResult(Json(status, body))))
        {
            BaseAddress = new Uri("https://search.test")
        };

        await Assert.ThrowsAsync<SearchException>(() => CreateSearchService(http).SearchChunksPageAsync("report", 1, SearchMode.Hybrid));
    }

    private static MeilisearchSearchService CreateSearchService(HttpClient http) =>
        new(new TestMeilisearchClientFactory(new MeilisearchClient(http, "test-search-key")), new MeilisearchOptions(),
            NullLogger<MeilisearchSearchService>.Instance,
            hybridOptions: new HybridSearchOptions { Enabled = true, ChunkIndexName = "test-chunks", EmbedderName = "test-embedder", SemanticRatio = 0.5 });

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class SearchHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            respond(request, cancellationToken);
    }
}
