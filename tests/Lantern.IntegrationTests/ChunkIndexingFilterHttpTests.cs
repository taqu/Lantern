using System.Net;
using System.Text;
using System.Text.Json;
using Lantern.Core.Search;
using Lantern.Infrastructure.Search;
using Meilisearch;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Lantern.IntegrationTests;

/// <summary>
/// Component tests for chunk indexing content-length filtering behavior.
/// Does not require a running Meilisearch instance.
/// </summary>
[Trait("Category", "Component")]
public sealed class ChunkIndexingFilterHttpTests
{
    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static MeilisearchChunkIndexingService CreateService(
        HttpClient http, int minChunkContentCharacters = 0) =>
        new(new TestMeilisearchClientFactory(new MeilisearchClient(http, "test-key")),
            Options.Create(new MeilisearchOptions { TaskTimeoutSeconds = 10 }),
            Options.Create(new HybridSearchOptions
            {
                Enabled = true,
                ChunkIndexName = "test-chunks",
                EmbedderName = "test-embedder",
                MinChunkContentCharacters = minChunkContentCharacters,
            }),
            NullLogger<MeilisearchChunkIndexingService>.Instance);

    private static SearchChunk MakeChunk(string id, string docId, string content) => new()
    {
        Id = id,
        DocumentId = docId,
        SourceId = "src",
        SourceType = "file",
        Title = "Test",
        Content = content,
    };

    // Returns a handler that serves index setup responses then captures the AddDocuments body.
    private static (HttpMessageHandler Handler, Func<JsonElement?> GetCapture) MakeIndexingHandler()
    {
        JsonElement? captured = null;
        return (new ChunkHandler(async (request, ct) =>
        {
            string path = request.RequestUri!.AbsolutePath;
            // Index GET
            if (request.Method == HttpMethod.Get && path.EndsWith("/indexes/test-chunks"))
                return Json(HttpStatusCode.OK, """{"uid":"test-chunks","primaryKey":"id","createdAt":"2026-01-01T00:00:00Z","updatedAt":"2026-01-01T00:00:00Z"}""");
            // Settings GET — return mismatched settings so update is triggered
            if (request.Method == HttpMethod.Get && path.Contains("/settings"))
                return Json(HttpStatusCode.OK, """{}""");
            // Settings PATCH — acknowledge settings update
            if ((request.Method == HttpMethod.Patch || request.Method == HttpMethod.Put) && path.Contains("/settings"))
                return Json(HttpStatusCode.Accepted, """{"taskUid":1,"indexUid":"test-chunks","status":"enqueued","type":"settingsUpdate","enqueuedAt":"2026-01-01T00:00:00Z"}""");
            // Task polling — immediately succeeded
            if (request.Method == HttpMethod.Get && path.Contains("/tasks/"))
                return Json(HttpStatusCode.OK, """{"uid":1,"indexUid":"test-chunks","status":"succeeded","type":"settingsUpdate","enqueuedAt":"2026-01-01T00:00:00Z","startedAt":"2026-01-01T00:00:01Z","finishedAt":"2026-01-01T00:00:02Z"}""");
            // Documents upsert
            if (request.Method == HttpMethod.Post && path.Contains("/documents"))
            {
                using JsonDocument doc = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
                captured = doc.RootElement.Clone();
                return Json(HttpStatusCode.Accepted, """{"taskUid":42,"indexUid":"test-chunks","status":"enqueued","type":"documentAdditionOrUpdate","enqueuedAt":"2026-01-01T00:00:00Z"}""");
            }
            return Json(HttpStatusCode.OK, "{}");
        }), () => captured);
    }

    [Fact]
    public async Task UpsertChunks_NoMinLength_IndexesAllChunks()
    {
        var (handler, getCapture) = MakeIndexingHandler();
        using HttpClient http = new HttpClient(handler) { BaseAddress = new Uri("https://search.test") };
        MeilisearchChunkIndexingService service = CreateService(http, minChunkContentCharacters: 0);

        await service.UpsertChunksAsync([
            MakeChunk("chunk-1", "doc-1", "ab"),
            MakeChunk("chunk-2", "doc-2", "this is a longer content"),
        ]);

        JsonElement? body = getCapture();
        Assert.NotNull(body);
        Assert.Equal(2, body.Value.GetArrayLength());
    }

    [Fact]
    public async Task UpsertChunks_WithMinLength_FiltersShortChunks()
    {
        var (handler, getCapture) = MakeIndexingHandler();
        using HttpClient http = new HttpClient(handler) { BaseAddress = new Uri("https://search.test") };
        // 10 non-whitespace chars required; "short" has 5, "ten chars ok" has 10
        MeilisearchChunkIndexingService service = CreateService(http, minChunkContentCharacters: 10);

        await service.UpsertChunksAsync([
            MakeChunk("chunk-short", "doc-short", "short"),
            MakeChunk("chunk-long", "doc-long", "ten chars ok"),
        ]);

        JsonElement? body = getCapture();
        Assert.NotNull(body);
        JsonElement[] items = body.Value.EnumerateArray().ToArray();
        Assert.Single(items);
        Assert.Equal("chunk-long", items[0].GetProperty("id").GetString());
    }

    [Fact]
    public async Task UpsertChunks_AllChunksFiltered_DoesNotCallMeilisearch()
    {
        bool documentsCalled = false;
        HttpMessageHandler handler = new ChunkHandler(async (request, ct) =>
        {
            string path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Get && path.EndsWith("/indexes/test-chunks"))
                return Json(HttpStatusCode.OK, """{"uid":"test-chunks","primaryKey":"id","createdAt":"2026-01-01T00:00:00Z","updatedAt":"2026-01-01T00:00:00Z"}""");
            if (request.Method == HttpMethod.Get && path.Contains("/settings"))
                return Json(HttpStatusCode.OK, """{}""");
            if ((request.Method == HttpMethod.Patch || request.Method == HttpMethod.Put) && path.Contains("/settings"))
                return Json(HttpStatusCode.Accepted, """{"taskUid":1,"indexUid":"test-chunks","status":"enqueued","type":"settingsUpdate","enqueuedAt":"2026-01-01T00:00:00Z"}""");
            if (request.Method == HttpMethod.Get && path.Contains("/tasks/"))
                return Json(HttpStatusCode.OK, """{"uid":1,"indexUid":"test-chunks","status":"succeeded","type":"settingsUpdate","enqueuedAt":"2026-01-01T00:00:00Z","startedAt":"2026-01-01T00:00:01Z","finishedAt":"2026-01-01T00:00:02Z"}""");
            if (request.Method == HttpMethod.Post && path.Contains("/documents"))
            {
                documentsCalled = true;
                return Json(HttpStatusCode.Accepted, """{"taskUid":42,"indexUid":"test-chunks","status":"enqueued","type":"documentAdditionOrUpdate","enqueuedAt":"2026-01-01T00:00:00Z"}""");
            }
            return Json(HttpStatusCode.OK, "{}");
        });
        using HttpClient http = new HttpClient(handler) { BaseAddress = new Uri("https://search.test") };
        MeilisearchChunkIndexingService service = CreateService(http, minChunkContentCharacters: 100);

        // All chunks have fewer than 100 non-whitespace chars
        await service.UpsertChunksAsync([
            MakeChunk("chunk-tiny", "doc-tiny", "hi"),
        ]);

        Assert.False(documentsCalled, "Documents endpoint must not be called when all chunks are filtered out.");
    }

    [Fact]
    public async Task UpsertChunks_WhitespaceCountedCorrectly()
    {
        var (handler, getCapture) = MakeIndexingHandler();
        using HttpClient http = new HttpClient(handler) { BaseAddress = new Uri("https://search.test") };
        // 5 non-whitespace chars required; "  ab  cd  " has 4 non-ws chars → filtered
        // "a b c d e" has 5 non-ws chars → included
        MeilisearchChunkIndexingService service = CreateService(http, minChunkContentCharacters: 5);

        await service.UpsertChunksAsync([
            MakeChunk("chunk-ws", "doc-ws", "  ab  cd  "),
            MakeChunk("chunk-ok", "doc-ok", "a b c d e"),
        ]);

        JsonElement? body = getCapture();
        Assert.NotNull(body);
        JsonElement[] items = body.Value.EnumerateArray().ToArray();
        Assert.Single(items);
        Assert.Equal("chunk-ok", items[0].GetProperty("id").GetString());
    }

    private sealed class ChunkHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            respond(request, cancellationToken);
    }
}
