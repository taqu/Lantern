using Lantern.Core.Search;
using Lantern.Infrastructure.Search;
using Meilisearch;
using Microsoft.Extensions.Options;

namespace Lantern.IntegrationTests.DocumentPreview;

/// <summary>
/// Verifies exact-ID passage retrieval against a real Meilisearch instance using a key with the
/// same permissions as the <see cref="MeilisearchCredentialRole.Preview"/> role (documents.get only).
/// </summary>
[Trait("Category", "MeilisearchIntegration")]
public sealed class DocumentContentStoreIntegrationTests : IAsyncLifetime
{
    private readonly MeilisearchTestSession _session = new();
    private string _chunkIndex = null!;
    private Key? _previewKey;
    private MeilisearchClient? _previewClient;
    private readonly string _documentId = new('d', 64);

    public async Task InitializeAsync()
    {
        _chunkIndex = _session.NewIndexUid("preview-chunks");
        await _session.WaitForSuccessAsync(await _session.Client.CreateIndexAsync(_chunkIndex, "id"));

        SearchChunk[] chunks =
        [
            new()
            {
                Id = ChunkIdentity.Generate(_documentId, 0), DocumentId = _documentId, SourceId = Guid.Empty.ToString(),
                SourceType = "file", Title = "CEDEC2012", FileName = "CEDEC2012.pptx", Content = "間接光の概要\n\n光源から一度以上物体に反射して届く光",
                ChunkIndex = 0, SlideNumber = 79, SectionTitle = "間接光の概要", Uri = "file:///C:/Docs/CEDEC2012.pptx",
                Extension = ".pptx", Size = 1234, ModifiedAt = DateTimeOffset.Parse("2026-01-02T03:04:05Z")
            },
            new()
            {
                Id = ChunkIdentity.Generate(_documentId, 1), DocumentId = _documentId, SourceId = Guid.Empty.ToString(),
                SourceType = "file", Title = "CEDEC2012", Content = "float3 f()\n{\n    return 0;\n}", ChunkIndex = 1,
                StartLine = 10, EndLine = 13, Uri = "file:///C:/Docs/CEDEC2012.pptx", Extension = ".pptx"
            },
        ];
        await _session.WaitForSuccessAsync(await _session.Client.Index(_chunkIndex).AddDocumentsAsync(chunks, "id"));

        _previewKey = await _session.Client.CreateKeyAsync(new Key
        {
            Name = "lantern-test-preview-" + Guid.NewGuid().ToString("N"),
            Actions = [KeyAction.DocumentsGet],
            Indexes = [_chunkIndex],
        });
        _previewClient = new MeilisearchClient(_session.Settings.Endpoint.ToString(), _previewKey.KeyUid);
    }

    public async Task DisposeAsync()
    {
        if (_previewKey?.Uid != null)
        {
            try { await _session.Client.DeleteKeyAsync(_previewKey.Uid); } catch { }
        }
        await _session.DisposeAsync();
    }

    private MeilisearchDocumentContentStore CreateStore(bool enabled = true) => new(
        new PreviewOnlyFactory(_previewClient!),
        Options.Create(new HybridSearchOptions { Enabled = enabled, ChunkIndexName = _chunkIndex }));

    [Fact]
    public async Task GetChunk_ReturnsStoredPassageWithLocationMetadata()
    {
        SearchChunk? chunk = await CreateStore().GetChunkAsync(ChunkIdentity.Generate(_documentId, 0));
        Assert.NotNull(chunk);
        Assert.Equal(_documentId, chunk.DocumentId);
        Assert.Equal(0, chunk.ChunkIndex);
        Assert.Equal(79, chunk.SlideNumber);
        Assert.Equal("間接光の概要", chunk.SectionTitle);
        Assert.Equal("間接光の概要\n\n光源から一度以上物体に反射して届く光", chunk.Content);
        Assert.Equal(1234, chunk.Size);
        Assert.Equal(DateTimeOffset.Parse("2026-01-02T03:04:05Z"), chunk.ModifiedAt);

        SearchChunk? code = await CreateStore().GetChunkAsync(ChunkIdentity.Generate(_documentId, 1));
        Assert.Equal("float3 f()\n{\n    return 0;\n}", code!.Content);
        Assert.Equal((10, 13), (code.StartLine, code.EndLine));
    }

    [Fact]
    public async Task GetChunk_UnknownOrMalformedIdentifiers_ReturnNull()
    {
        MeilisearchDocumentContentStore store = CreateStore();
        Assert.Null(await store.GetChunkAsync(ChunkIdentity.Generate(_documentId, 99)));
        Assert.Null(await store.GetChunkAsync("../keys"));
        Assert.Null(await store.GetChunkAsync("*"));
        Assert.Null(await CreateStore(enabled: false).GetChunkAsync(ChunkIdentity.Generate(_documentId, 0)));
    }

    [Fact]
    public async Task PreviewKey_CannotSearchOrEnumerate()
    {
        Meilisearch.Index index = _previewClient!.Index(_chunkIndex);
        await Assert.ThrowsAsync<MeilisearchApiError>(() => index.SearchAsync<SearchChunk>("光"));
        await Assert.ThrowsAsync<MeilisearchApiError>(() => _previewClient.GetKeysAsync());
        await Assert.ThrowsAsync<MeilisearchApiError>(() => index.AddDocumentsAsync(new[] { new { id = "x" } }));
    }

    private sealed class PreviewOnlyFactory(MeilisearchClient previewClient) : IMeilisearchClientFactory
    {
        public Task EnsureClientsAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public MeilisearchClient GetSearchClient() => throw new InvalidOperationException("Preview must not use the search client.");
        public MeilisearchClient GetIndexingClient() => throw new InvalidOperationException("Preview must not use the indexing client.");
        public MeilisearchClient GetAdminClient() => throw new InvalidOperationException("Preview must not use the admin client.");
        public MeilisearchClient GetMcpClient() => throw new InvalidOperationException("Preview must not use the MCP client.");
        public MeilisearchClient GetPreviewClient() => previewClient;
    }
}
