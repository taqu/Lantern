namespace Lantern.Core.Search;

public interface ITextChunkingService
{
    IReadOnlyList<TextChunk> Chunk(string text, ChunkingOptions? options = null);
    int CountTokens(string text);
}

/// <summary>
/// A chunk of plain text. Offsets are UTF-16 positions in the chunked input: StartOffset is where the
/// first included text starts and EndOffset is where the last included text ends (exclusive). Content
/// may join segments with different separators than the input, so its length need not equal the span.
/// </summary>
public sealed record TextChunk(string Content, int ChunkIndex, int StartOffset, int EndOffset, string? SectionTitle = null);
