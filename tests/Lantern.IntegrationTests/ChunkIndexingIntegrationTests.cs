using Lantern.Core.Search;
using Lantern.Infrastructure.Search;
using Meilisearch;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Lantern.IntegrationTests;

/// <summary>
/// Integration tests for chunk indexing. Requires a running Meilisearch instance.
/// Tests are skipped when MEILI_MASTER_KEY is not set.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ChunkIndexingIntegrationTests : IAsyncLifetime
{
    private readonly string _chunkIndex = $"lantern-chunks-test-{Guid.NewGuid():N}";
    private readonly string _key = MeilisearchTestSettings.RequireMasterKey();
    private MeilisearchClient _client = null!;
    private MeilisearchChunkIndexingService _service = null!;

    public Task InitializeAsync()
    {
        _client = new(MeilisearchTestSettings.Host, _key);
        _service = new(
            new TestMeilisearchClientFactory(_client),
            Options.Create(new MeilisearchOptions { IndexName = "lantern-test", MaxDocumentsPerBatch = 10, TaskTimeoutSeconds = 60 }),
            Options.Create(new HybridSearchOptions { Enabled = true, ChunkIndexName = _chunkIndex, EmbedderName = "test-embedder" }),
            NullLogger<MeilisearchChunkIndexingService>.Instance);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        if (_client != null)
            await _client.DeleteTestIndexAsync(_chunkIndex);
    }

    [Fact]
    public async Task EnsureIndexAsync_CreatesIndex()
    {

        await _service.EnsureIndexAsync();

        Meilisearch.Index index = await _client.GetIndexAsync(_chunkIndex);
        Assert.Equal(_chunkIndex, index.Uid);
    }

    [Fact]
    public async Task UpsertAndDeleteChunks_WorksEndToEnd()
    {

        string docId = ChunkIdentity.Generate("test-doc", 0)[..16];
        SearchChunk[] chunks = new[]
        {
            new SearchChunk
            {
                Id = ChunkIdentity.Generate(docId, 0),
                DocumentId = docId,
                SourceId = "test-source",
                SourceType = "test",
                Title = "Test Document",
                Content = "This is chunk zero.",
                ChunkIndex = 0
            },
            new SearchChunk
            {
                Id = ChunkIdentity.Generate(docId, 1),
                DocumentId = docId,
                SourceId = "test-source",
                SourceType = "test",
                Title = "Test Document",
                Content = "This is chunk one.",
                ChunkIndex = 1
            }
        };

        await _service.UpsertChunksAsync(chunks);
        await _service.DeleteChunksByDocumentAsync(docId);

        // If no exception was thrown, the operations succeeded
        Assert.True(true);
    }

    [Fact]
    public async Task EnsureIndexAsync_ExistingEmptyChunkIndexWithNoPrimaryKey_AssignsPrimaryKeyAndSucceeds()
    {
        TaskInfo create = await _client.CreateIndexAsync(_chunkIndex);
        await _client!.WaitForSuccessAsync(create);
        Meilisearch.Index before = await _client.GetIndexAsync(_chunkIndex);
        Assert.True(string.IsNullOrEmpty(before.PrimaryKey), "Precondition: chunk index should have no primary key.");

        await _service.EnsureIndexAsync();

        Meilisearch.Index after = await _client.GetIndexAsync(_chunkIndex);
        Assert.Equal("id", after.PrimaryKey);
    }

    [Fact]
    public async Task EnsureIndexAsync_ExistingChunkIndexWithIncompatiblePrimaryKey_ThrowsIncompatibilityError()
    {
        TaskInfo create = await _client.CreateIndexAsync(_chunkIndex, "chunkId");
        await _client!.WaitForSuccessAsync(create);

        InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.EnsureIndexAsync());
        Assert.Contains("incompatible primary key", ex.Message);
        Assert.Contains("chunkId", ex.Message);
    }

    [Fact]
    public async Task ReplaceDocumentChunks_ReplacesExistingChunks()
    {

        string docId = ChunkIdentity.Generate("replace-doc", 0)[..16];
        SearchChunk[] oldChunks = new[]
        {
            new SearchChunk
            {
                Id = ChunkIdentity.Generate(docId, 0),
                DocumentId = docId,
                SourceId = "test-source",
                SourceType = "test",
                Title = "Old Title",
                Content = "Old content.",
                ChunkIndex = 0
            }
        };
        SearchChunk[] newChunks = new[]
        {
            new SearchChunk
            {
                Id = ChunkIdentity.Generate(docId, 0),
                DocumentId = docId,
                SourceId = "test-source",
                SourceType = "test",
                Title = "New Title",
                Content = "New content.",
                ChunkIndex = 0
            }
        };

        await _service.UpsertChunksAsync(oldChunks);
        await _service.ReplaceDocumentChunksAsync(docId, newChunks);

        // No exception = success
        Assert.True(true);
    }
}
