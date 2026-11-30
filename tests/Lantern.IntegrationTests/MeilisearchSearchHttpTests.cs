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
            Assert.Equal("extension = '.pdf'", body.GetProperty("filter").GetString());
            Assert.Equal(10, body.GetProperty("offset").GetInt32());
            Assert.Equal(10, body.GetProperty("limit").GetInt32());
            Assert.Equal("test-embedder", body.GetProperty("hybrid").GetProperty("embedder").GetString());
            Assert.Equal(0.5, body.GetProperty("hybrid").GetProperty("semanticRatio").GetDouble());
            return Json(HttpStatusCode.OK, """
                {"hits":[{"id":"test-hit","title":"Rendering","sourceType":"web","uri":"https://example.test/report"}],"estimatedTotalHits":11}
                """);
        }))
        { BaseAddress = new Uri("https://search.test") };

        SearchPageResponse response = await CreateSearchService(http).SearchChunksPageAsync("描画", 2, SearchMode.Hybrid,
            new SearchFilters { Extension = ".pdf" });

        Assert.Equal(11, response.TotalHits);
        Assert.Equal(2, response.Page);
        SearchPageItem hit = Assert.Single(response.Items);
        Assert.Equal("test-hit", hit.Id);
        Assert.Equal("Rendering", hit.Title);
        Assert.Equal("https://example.test/report", hit.Url);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, """{"message":"Invalid filter","code":"invalid_search_filter","type":"invalid_request","link":""}""")]
    [InlineData(HttpStatusCode.OK, """{"hits":null,"estimatedTotalHits":0}""")]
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
