using Lantern.Core.Search;

namespace Lantern.Core.Tests.Search;

[Trait("Category", "Unit")]
public sealed class ChunkIdentityTests
{
    [Fact]
    public void Generate_ReturnsSha256HexString()
    {
        string id = ChunkIdentity.Generate("doc1", 0);
        Assert.Equal(64, id.Length); // SHA256 = 32 bytes = 64 hex chars
        Assert.Matches("^[0-9a-f]+$", id);
    }

    [Fact]
    public void Generate_IsDeterministic()
    {
        string id1 = ChunkIdentity.Generate("doc-abc", 3);
        string id2 = ChunkIdentity.Generate("doc-abc", 3);
        Assert.Equal(id1, id2);
    }

    [Fact]
    public void Generate_DifferentDocumentId_ReturnsDifferentId()
    {
        string id1 = ChunkIdentity.Generate("doc-a", 0);
        string id2 = ChunkIdentity.Generate("doc-b", 0);
        Assert.NotEqual(id1, id2);
    }

    [Fact]
    public void Generate_DifferentChunkIndex_ReturnsDifferentId()
    {
        string id1 = ChunkIdentity.Generate("doc", 0);
        string id2 = ChunkIdentity.Generate("doc", 1);
        Assert.NotEqual(id1, id2);
    }

    [Fact]
    public void Generate_EmptyDocumentId_Works()
    {
        string id = ChunkIdentity.Generate("", 0);
        Assert.Equal(64, id.Length);
    }

    [Fact]
    public void WithDocumentMetadataKeepsChunkIdentityAndRepresentativeContent()
    {
        var chunk = new SearchChunk
        {
            Id = ChunkIdentity.Generate("canonical-id", 3),
            DocumentId = "canonical-id",
            ChunkIndex = 3,
            Title = "report.txt",
            Content = "Relevant paragraph",
            SectionTitle = "Rendering"
        };
        var document = new SearchDocument
        {
            Id = chunk.DocumentId,
            Title = "Rendering Report",
            Content = "Full document",
            Uri = "file:///C:/source/report.txt",
            Extension = ".txt",
            ModifiedAt = DateTimeOffset.UnixEpoch,
            CategoryIds = ["graphics"]
        };

        SearchChunk result = chunk.WithDocumentMetadata(document);

        Assert.Equal(chunk.Id, result.Id);
        Assert.Equal(chunk.DocumentId, result.DocumentId);
        Assert.Equal(chunk.ChunkIndex, result.ChunkIndex);
        Assert.Equal(chunk.Content, result.Content);
        Assert.Equal(chunk.SectionTitle, result.SectionTitle);
        Assert.Equal(document.Title, result.Title);
        Assert.Equal(document.Uri, result.Uri);
        Assert.Equal(document.Extension, result.Extension);
        Assert.Equal(document.ModifiedAt, result.ModifiedAt);
        Assert.Equal(document.CategoryIds, result.CategoryIds);
    }
}
