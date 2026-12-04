using System.Text.Json.Serialization;

namespace Lantern.Core.Search;

public sealed record SearchChunk
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("documentId")] public string DocumentId { get; init; } = "";
    [JsonPropertyName("sourceId")] public string SourceId { get; init; } = "";
    [JsonPropertyName("sourceType")] public string SourceType { get; init; } = "";
    [JsonPropertyName("title")] public required string Title { get; init; }
    [JsonPropertyName("fileName")] public string? FileName { get; init; }
    [JsonPropertyName("content")] public required string Content { get; init; }
    [JsonPropertyName("chunkIndex")] public int ChunkIndex { get; init; }
    [JsonPropertyName("sectionTitle")] public string? SectionTitle { get; init; }
    [JsonPropertyName("pageNumber")] public int? PageNumber { get; init; }
    [JsonPropertyName("slideNumber")] public int? SlideNumber { get; init; }
    [JsonPropertyName("sheetName")] public string? SheetName { get; init; }
    [JsonPropertyName("startOffset")] public int? StartOffset { get; init; }
    [JsonPropertyName("endOffset")] public int? EndOffset { get; init; }
    [JsonPropertyName("uri")] public string Uri { get; init; } = "";
    [JsonPropertyName("extension")] public string? Extension { get; init; }
    [JsonPropertyName("mimeType")] public string? MimeType { get; init; }
    [JsonPropertyName("size")] public long? Size { get; init; }
    [JsonPropertyName("modifiedAt")] public DateTimeOffset? ModifiedAt { get; init; }
    [JsonPropertyName("indexedAt")] public DateTimeOffset? IndexedAt { get; init; }
    [JsonPropertyName("startLine")] public int? StartLine { get; init; }
    [JsonPropertyName("endLine")] public int? EndLine { get; init; }
    [JsonPropertyName("categoryIds")] public string[] CategoryIds { get; init; } = [];

    /// <summary>Structured source location (UX-6). Not searchable and not part of the embedding template.</summary>
    [JsonPropertyName("sourceLocation"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public DocumentSourceLocation? SourceLocation { get; init; }
    /// <summary><see cref="SourceLocationSchema.CurrentVersion"/> when written by UX-6 or later; absent on legacy records.</summary>
    [JsonPropertyName("sourceLocationVersion"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? SourceLocationVersion { get; init; }
    /// <summary>Packed <see cref="SourceLineSpan"/> triples mapping content lines to source lines or rows.</summary>
    [JsonPropertyName("sourceSpans"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int[]? SourceSpans { get; init; }

    public SearchChunk WithDocumentMetadata(SearchDocument document) => this with
    {
        Title = document.Title,
        FileName = document.FileName,
        Uri = document.Uri,
        Extension = document.Extension,
        MimeType = document.MimeType,
        Size = document.Size,
        ModifiedAt = document.ModifiedAt,
        IndexedAt = document.IndexedAt,
        CategoryIds = document.CategoryIds
    };
}
