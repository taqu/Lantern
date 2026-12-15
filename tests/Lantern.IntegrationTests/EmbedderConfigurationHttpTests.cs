using System.Net;
using System.Text;
using System.Text.Json;
using Lantern.Core.Search;
using Lantern.Infrastructure.Search;
using Meilisearch;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Lantern.IntegrationTests;

[Trait("Category", "Component")]
[Trait("Category", "Embedding")]
public sealed class EmbedderConfigurationHttpTests
{
    private const string IndexName = "test-chunks";
    private const string EmbedderName = "lantern-granite";
    private const string EmbedUrl = "http://127.0.0.1:7701/embed";

    // Helpers

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage CompletedTaskPage(HttpRequestMessage request, int uid)
    {
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal(uid.ToString(), QueryHelpers.ParseQuery(request.RequestUri!.Query)["uids"].ToString());
        return Json(HttpStatusCode.OK, $$"""
            {"results":[{"uid":{{uid}},"indexUid":"{{IndexName}}","status":"succeeded","type":"settingsUpdate",
            "enqueuedAt":"2026-01-01T00:00:00Z","startedAt":"2026-01-01T00:00:01Z","finishedAt":"2026-01-01T00:00:02Z"}],
            "total":1,"limit":1,"from":{{uid}},"next":null}
            """);
    }

    private static EmbedderConfigurationService CreateService(
        HttpClient http, EmbedderDistributionOptions? distribution = null) =>
        new(new TestMeilisearchClientFactory(new MeilisearchClient(http, "test-master-key")),
            Options.Create(new HybridSearchOptions
            {
                Enabled = true,
                EmbedderName = EmbedderName,
                ChunkIndexName = IndexName,
                Distribution = distribution
            }),
            Options.Create(new MeilisearchOptions()),
            NullLogger<EmbedderConfigurationService>.Instance);

    // ── Distribution configuration tests ────────────────────────────────────

    [Fact]
    public async Task ConfigureEmbedder_WithDistribution_SendsDistributionInRequest()
    {
        JsonElement? capturedEmbedder = null;
        using HttpClient http = new HttpClient(new EmbedderHandler(async (request, ct) =>
        {
            if (request.Method == HttpMethod.Patch && request.RequestUri!.AbsolutePath.Contains("/settings/embedders"))
            {
                using JsonDocument doc = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
                capturedEmbedder = doc.RootElement.GetProperty(EmbedderName).Clone();
                return Json(HttpStatusCode.Accepted, """{"taskUid":1,"indexUid":"test-chunks","status":"enqueued","type":"settingsUpdate","enqueuedAt":"2026-01-01T00:00:00Z"}""");
            }
            if (request.RequestUri!.AbsolutePath == "/tasks")
                return CompletedTaskPage(request, 1);
            if (request.RequestUri!.AbsolutePath.Contains("/settings/embedders"))
                return Json(HttpStatusCode.OK, "{}");
            return Json(HttpStatusCode.NotFound, "{}");
        }))
        { BaseAddress = new Uri("https://search.test") };

        await CreateService(http, distribution: new EmbedderDistributionOptions { Mean = 0.7, Sigma = 0.2 })
            .ConfigureEmbedderAsync(EmbedUrl);

        Assert.NotNull(capturedEmbedder);
        JsonElement dist = capturedEmbedder!.Value.GetProperty("distribution");
        Assert.Equal(0.7, dist.GetProperty("mean").GetDouble(), precision: 9);
        Assert.Equal(0.2, dist.GetProperty("sigma").GetDouble(), precision: 9);
    }

    [Fact]
    public async Task ConfigureEmbedder_WithoutDistribution_OmitsDistributionFromRequest()
    {
        bool distributionPresent = false;
        using HttpClient http = new HttpClient(new EmbedderHandler(async (request, ct) =>
        {
            if (request.Method == HttpMethod.Patch && request.RequestUri!.AbsolutePath.Contains("/settings/embedders"))
            {
                using JsonDocument doc = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
                distributionPresent = doc.RootElement.GetProperty(EmbedderName)
                    .TryGetProperty("distribution", out _);
                return Json(HttpStatusCode.Accepted, """{"taskUid":2,"indexUid":"test-chunks","status":"enqueued","type":"settingsUpdate","enqueuedAt":"2026-01-01T00:00:00Z"}""");
            }
            if (request.RequestUri!.AbsolutePath == "/tasks")
                return CompletedTaskPage(request, 2);
            if (request.RequestUri!.AbsolutePath.Contains("/settings/embedders"))
                return Json(HttpStatusCode.OK, "{}");
            return Json(HttpStatusCode.NotFound, "{}");
        }))
        { BaseAddress = new Uri("https://search.test") };

        await CreateService(http, distribution: null).ConfigureEmbedderAsync(EmbedUrl);

        Assert.False(distributionPresent, "distribution must not be present when Distribution option is null.");
    }

    private sealed class EmbedderHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            respond(request, ct);
    }
}
