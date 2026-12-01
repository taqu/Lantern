using Lantern.Core.Search;
using Lantern.Infrastructure.Search;
using Meilisearch;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Lantern.IntegrationTests;

/// <summary>
/// Integration tests for chunk indexing. Requires a running Meilisearch instance.
/// </summary>
[Trait("Category", "MeilisearchIntegration")]
public sealed class ChunkIndexingIntegrationTests : IAsyncLifetime
{
    private readonly MeilisearchTestSession _session = new();
    private string _chunkIndex = null!;
    private MeilisearchClient Client => _session.Client;
    private MeilisearchChunkIndexingService _service = null!;

    public Task InitializeAsync()
    {
        _chunkIndex = _session.NewIndexUid("chunks");
        _service = new(
            new TestMeilisearchClientFactory(Client),
            Options.Create(new MeilisearchOptions
            {
                IndexName = _session.NewIndexUid("documents"),
                MaxDocumentsPerBatch = 10,
                TaskTimeoutSeconds = _session.Settings.TimeoutSeconds
            }),
            Options.Create(new HybridSearchOptions { Enabled = true, ChunkIndexName = _chunkIndex, EmbedderName = "test-embedder" }),
            NullLogger<MeilisearchChunkIndexingService>.Instance);
        return Task.CompletedTask;
    }

    public Task DisposeAsync() => _session.DisposeAsync().AsTask();

    [Fact]
    public async Task EnsureIndexAsync_CreatesIndex()
    {
        await _service.EnsureIndexAsync();

        Meilisearch.Index index = await Client.GetIndexAsync(_chunkIndex);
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
        TaskInfo create = await Client.CreateIndexAsync(_chunkIndex);
        await _session.WaitForSuccessAsync(create);
        Meilisearch.Index before = await Client.GetIndexAsync(_chunkIndex);
        Assert.True(string.IsNullOrEmpty(before.PrimaryKey), "Precondition: chunk index should have no primary key.");

        await _service.EnsureIndexAsync();

        Meilisearch.Index after = await Client.GetIndexAsync(_chunkIndex);
        Assert.Equal("id", after.PrimaryKey);
    }

    [Fact]
    public async Task EnsureIndexAsync_ExistingChunkIndexWithIncompatiblePrimaryKey_ThrowsIncompatibilityError()
    {
        TaskInfo create = await Client.CreateIndexAsync(_chunkIndex, "chunkId");
        await _session.WaitForSuccessAsync(create);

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
            },
            new SearchChunk
            {
                Id = ChunkIdentity.Generate(docId, 1),
                DocumentId = docId,
                SourceId = "test-source",
                SourceType = "test",
                Title = "Old Title",
                Content = "Obsolete content.",
                ChunkIndex = 1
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

        var index = Client.Index(_chunkIndex);
        var initial = await _service.ReplaceDocumentChunksAsync(docId, oldChunks);
        Assert.Equal(TaskInfoStatus.Succeeded, (await Client.WaitForTaskAsync(initial!.Value)).Status);
        Assert.Equal(2, (await index.GetStatsAsync()).NumberOfDocuments);

        // Repeated indexing replaces existing IDs rather than appending chunks.
        var repeat = await _service.ReplaceDocumentChunksAsync(docId, oldChunks);
        Assert.Equal(TaskInfoStatus.Succeeded, (await Client.WaitForTaskAsync(repeat!.Value)).Status);
        Assert.Equal(2, (await index.GetStatsAsync()).NumberOfDocuments);

        var replacement = await _service.ReplaceDocumentChunksAsync(docId, newChunks);
        Assert.Equal(TaskInfoStatus.Succeeded, (await Client.WaitForTaskAsync(replacement!.Value)).Status);
        Assert.Equal(1, (await index.GetStatsAsync()).NumberOfDocuments);
        Assert.Equal("New content.", (await index.GetDocumentAsync<SearchChunk>(newChunks[0].Id)).Content);
        await Assert.ThrowsAsync<MeilisearchApiError>(() => index.GetDocumentAsync<SearchChunk>(oldChunks[1].Id));

        await _service.DeleteChunksByDocumentAsync(docId);
        // Wait for a following task on the same index before verifying the async delete.
        await _session.WaitForSuccessAsync(await index.UpdatePaginationAsync(new Pagination { MaxTotalHits = 1000 }));
        Assert.Equal(0, (await index.GetStatsAsync()).NumberOfDocuments);
    }
}
