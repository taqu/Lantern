namespace Lantern.Core.Search;

/// <summary>
/// Version of the structured source location metadata written to indexed passages.
/// Version 0 (field absent) is the legacy flat metadata (pageNumber, slideNumber, sheetName,
/// startLine, endLine); version 1 adds <see cref="SearchChunk.SourceLocation"/> and
/// <see cref="SearchChunk.SourceSpans"/>. Missing versions never make a record unsearchable.
/// </summary>
public static class SourceLocationSchema
{
    public const int CurrentVersion = 1;
}
