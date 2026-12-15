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
    public async Task BoundedReplacementRemovesPreviouslyIndexedPassagesThatBecomeIneligible()
    {
        var service = new MeilisearchChunkIndexingService(new TestMeilisearchClientFactory(Client),
            Options.Create(new MeilisearchOptions
            {
                MaxDocumentsPerBatch = 2,
                TaskTimeoutSeconds = _session.Settings.TimeoutSeconds
            }),
            Options.Create(new HybridSearchOptions { Enabled = true, ChunkIndexName = _chunkIndex, MinChunkContentCharacters = 8 }),
            NullLogger<MeilisearchChunkIndexingService>.Instance);
        const string documentId = "changed-document";
        int partialUpserts = 0;
        async Task ConfirmAsync(int uid)
        {
            TaskResource result = await Client.WaitForTaskAsync(uid, timeoutMs: _session.Settings.TimeoutSeconds * 1000);
            Assert.Equal(TaskInfoStatus.Succeeded, result.Status);
        }
        int? final = await service.ReplaceDocumentChunksAsync(documentId,
            [LocatedChunk(documentId, 0, "Enough original text"), LocatedChunk(documentId, 1, "Remaining eligible passage"),
                LocatedChunk(documentId, 2, "A third passage to split the batch")], ConfirmAsync, async uid =>
            {
                partialUpserts++;
                await ConfirmAsync(uid);
            }, default);
        await ConfirmAsync(Assert.IsType<int>(final));
        Assert.Equal(1, partialUpserts);
        Assert.Equal(3, (await Client.Index(_chunkIndex).GetStatsAsync()).NumberOfDocuments);

        int? replacement = await service.ReplaceDocumentChunksAsync(documentId, [LocatedChunk(documentId, 0, "short")]);
        Assert.Null(replacement);
        Assert.Equal(0, (await Client.Index(_chunkIndex).GetStatsAsync()).NumberOfDocuments);
    }

    [Fact]
    public async Task EnsureIndexAsync_CreatesIndex()
    {
        await _service.EnsureIndexAsync();

        Meilisearch.Index index = await Client.GetIndexAsync(_chunkIndex);
        Assert.Equal(_chunkIndex, index.Uid);
    }

    private static SearchChunk LocatedChunk(string docId, int index, string content) => new()
    {
        Id = ChunkIdentity.Generate(docId, index),
        DocumentId = docId,
        SourceId = "test-source",
        SourceType = "file",
        Title = "Located",
        Content = content,
        ChunkIndex = index,
        PageNumber = index + 1,
        SourceLocationVersion = SourceLocationSchema.CurrentVersion,
        SourceLocation = new DocumentSourceLocation { StartPage = index + 1, EndPage = index + 1, PageLabel = "iv" }.Validate(),
        SourceSpans = [0, 1, 7],
    };

    private sealed class StoredLocation
    {
        [System.Text.Json.Serialization.JsonPropertyName("id")] public string Id { get; set; } = "";
        [System.Text.Json.Serialization.JsonPropertyName("content")] public string Content { get; set; } = "";
        [System.Text.Json.Serialization.JsonPropertyName("sourceLocation")] public DocumentSourceLocation? SourceLocation { get; set; }
        [System.Text.Json.Serialization.JsonPropertyName("sourceLocationVersion")] public int? SourceLocationVersion { get; set; }
        [System.Text.Json.Serialization.JsonPropertyName("sourceSpans")] public int[]? SourceSpans { get; set; }
    }

    private async Task<List<StoredLocation>> StoredAsync(string docId)
    {
        await Task.Delay(100);
        ResourceResults<IEnumerable<StoredLocation>> page = await Client.Index(_chunkIndex).GetDocumentsAsync<StoredLocation>(
            new Meilisearch.QueryParameters.DocumentsQuery { Filter = $"documentId = \"{docId}\"", Limit = 100 });
        return page.Results.OrderBy(r => r.Id).ToList();
    }

    private async Task WaitForIdleAsync()
    {
        // Tasks run FIFO per index: waiting for the newest one means every earlier one has finished.
        var tasks = await Client.GetTasksAsync(new Meilisearch.QueryParameters.TasksQuery { IndexUids = [_chunkIndex], Limit = 1 });
        int latest = tasks.Results.First().Uid;
        TaskResource done = await Client.WaitForTaskAsync(latest, timeoutMs: _session.Settings.TimeoutSeconds * 1000d);
        Assert.Equal(TaskInfoStatus.Succeeded, done.Status);
    }

    [Fact]
    public async Task ReplaceDocumentChunks_UpsertsInPlaceAndDeletesOnlyStaleChunks()
    {
        string docId = new('e', 64);
        await _service.ReplaceDocumentChunksAsync(docId, [LocatedChunk(docId, 0, "zero"), LocatedChunk(docId, 1, "one"), LocatedChunk(docId, 2, "two")]);
        await WaitForIdleAsync();
        Assert.Equal(3, (await StoredAsync(docId)).Count);

        // The document now produces two chunks: chunk 2 is stale, chunks 0 and 1 are replaced in place.
        await _service.ReplaceDocumentChunksAsync(docId, [LocatedChunk(docId, 0, "zero"), LocatedChunk(docId, 1, "one changed")]);
        await WaitForIdleAsync();
        List<StoredLocation> stored = await StoredAsync(docId);
        Assert.Equal(new[] { ChunkIdentity.Generate(docId, 0), ChunkIdentity.Generate(docId, 1) }.Order(), stored.Select(s => s.Id));
        Assert.Contains(stored, s => s.Content == "one changed");

        // Removing every chunk deletes them all.
        await _service.ReplaceDocumentChunksAsync(docId, []);
        await WaitForIdleAsync();
        Assert.Empty(await StoredAsync(docId));
    }

    [Fact]
    public async Task StructuredLocationsRoundTripButAreNeitherSearchableNorReturnedInResultLists()
    {
        string docId = new('f', 64);
        await _service.ReplaceDocumentChunksAsync(docId, [LocatedChunk(docId, 0, "structured location body")]);
        await WaitForIdleAsync();

        StoredLocation stored = Assert.Single(await StoredAsync(docId));
        Assert.Equal(SourceLocationSchema.CurrentVersion, stored.SourceLocationVersion);
        Assert.Equal(new DocumentSourceLocation { Kind = SourceLocationKind.PdfPage, StartPage = 1, EndPage = 1, PageLabel = "iv" }, stored.SourceLocation);
        Assert.Equal([0, 1, 7], stored.SourceSpans);

        Meilisearch.Index index = Client.Index(_chunkIndex);
        // Location values are not searchable text: neither the kind nor the page label matches.
        foreach (string term in new[] { "PdfPage", "iv", "sourceLocation" })
        {
            ISearchable<StoredLocation> none = await index.SearchAsync<StoredLocation>(term);
            Assert.Empty(none.Hits);
        }
        // The result-list projection used by search omits the line-span map.
        ISearchable<StoredLocation> hits = await index.SearchAsync<StoredLocation>("structured",
            new SearchQuery { AttributesToRetrieve = MeilisearchSearchService.ChunkResultAttributes });
        StoredLocation hit = Assert.Single(hits.Hits);
        Assert.NotNull(hit.SourceLocation);
        Assert.Null(hit.SourceSpans);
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
