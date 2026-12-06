using System.Text.Json.Serialization;
using Lantern.Core.DocumentPreview;
using Lantern.Core.Search;
using Meilisearch;
using Microsoft.Extensions.Options;

namespace Lantern.Infrastructure.Search;

/// <summary>
/// Retrieves indexed documents and passages by exact identifier using the
/// <see cref="MeilisearchCredentialRole.Preview"/> credential (<c>documents.get</c> only).
/// It never searches, filters or enumerates; callers derive identifiers from an
/// already-authorized document (see <see cref="ChunkIdentity"/>).
/// </summary>
public sealed class MeilisearchDocumentContentStore : IDocumentContentStore
{
    private static readonly List<string> Fields =
    [
        "id", "documentId", "sourceId", "sourceType", "title", "fileName", "content", "chunkIndex",
        "sectionTitle", "pageNumber", "slideNumber", "sheetName", "startLine", "endLine",
        "uri", "extension", "mimeType", "size", "modifiedAt", "indexedAt",
        "sourceLocation", "sourceLocationVersion", "sourceSpans"
    ];

    private readonly IMeilisearchClientFactory _clientFactory;
    private readonly HybridSearchOptions _hybridOptions;
    private readonly string _documentIndex;

    public MeilisearchDocumentContentStore(IMeilisearchClientFactory clientFactory, IOptions<HybridSearchOptions> hybridOptions,
        IOptions<MeilisearchOptions>? searchOptions = null)
    {
        _clientFactory = clientFactory;
        _hybridOptions = hybridOptions.Value;
        _documentIndex = (searchOptions?.Value ?? new MeilisearchOptions()).IndexName;
    }

    public bool IsAvailable => _hybridOptions.Enabled;
    public bool HasDocumentText => true;

    public async Task<SearchDocument?> GetDocumentAsync(string documentId, CancellationToken cancellationToken = default)
    {
        try
        {
            StoredDocument? stored = await _clientFactory.GetPreviewClient().Index(_documentIndex).GetDocumentAsync<StoredDocument>(
                documentId, ["id", "sourceId", "title", "fileName", "extension", "size", "modifiedAt", "indexedAt", "content"],
                cancellationToken);
            return stored is null ? null : new SearchDocument
            {
                Id = stored.Id ?? "",
                SourceId = stored.SourceId ?? "",
                Title = stored.Title ?? "",
                FileName = stored.FileName,
                Extension = stored.Extension,
                Size = stored.Size,
                ModifiedAt = stored.ModifiedAt,
                IndexedAt = stored.IndexedAt ?? default,
                Content = stored.Content ?? ""
            };
        }
        catch (MeilisearchApiError ex) when (ex.Code is "document_not_found" or "index_not_found")
        {
            return null;
        }
        catch (MeilisearchApiError ex) when (ex.Code is "missing_authorization_header" or "invalid_api_key")
        {
            throw new MeilisearchAuthenticationException(ex);
        }
    }

    public async Task<SearchChunk?> GetChunkAsync(string chunkId, CancellationToken cancellationToken = default)
    {
        if (!IsAvailable || !IsChunkId(chunkId)) return null;

        Meilisearch.Index index = _clientFactory.GetPreviewClient().Index(_hybridOptions.ChunkIndexName);
        StoredChunk stored;
        try
        {
            stored = await index.GetDocumentAsync<StoredChunk>(chunkId, Fields, cancellationToken);
        }
        catch (MeilisearchApiError ex) when (ex.Code is "document_not_found" or "index_not_found")
        {
            return null;
        }
        catch (MeilisearchApiError ex) when (ex.Code is "missing_authorization_header" or "invalid_api_key")
        {
            throw new MeilisearchAuthenticationException(ex);
        }

        if (stored == null || string.IsNullOrEmpty(stored.Id) || string.IsNullOrEmpty(stored.DocumentId))
            return null;

        return new SearchChunk
        {
            Id = stored.Id,
            DocumentId = stored.DocumentId,
            SourceId = stored.SourceId ?? "",
            SourceType = stored.SourceType ?? "",
            Title = stored.Title ?? "",
            FileName = stored.FileName,
            Content = stored.Content ?? "",
            ChunkIndex = stored.ChunkIndex,
            SectionTitle = stored.SectionTitle,
            PageNumber = stored.PageNumber,
            SlideNumber = stored.SlideNumber,
            SheetName = stored.SheetName,
            StartLine = stored.StartLine,
            EndLine = stored.EndLine,
            Uri = stored.Uri ?? "",
            Extension = stored.Extension,
            MimeType = stored.MimeType,
            Size = stored.Size,
            ModifiedAt = stored.ModifiedAt,
            IndexedAt = stored.IndexedAt,
            SourceLocation = stored.SourceLocation,
            SourceLocationVersion = stored.SourceLocationVersion,
            SourceSpans = stored.SourceSpans,
        };
    }

    // Chunk identifiers are lowercase SHA-256 hex strings.
    private static bool IsChunkId(string value) =>
        value.Length == 64 && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    private sealed class StoredDocument
    {
        [JsonPropertyName("id")] public string? Id { get; set; }
        [JsonPropertyName("sourceId")] public string? SourceId { get; set; }
        [JsonPropertyName("title")] public string? Title { get; set; }
        [JsonPropertyName("fileName")] public string? FileName { get; set; }
        [JsonPropertyName("extension")] public string? Extension { get; set; }
        [JsonPropertyName("size")] public long? Size { get; set; }
        [JsonPropertyName("modifiedAt")] public DateTimeOffset? ModifiedAt { get; set; }
        [JsonPropertyName("indexedAt")] public DateTimeOffset? IndexedAt { get; set; }
        [JsonPropertyName("content"), JsonConverter(typeof(SearchContentJsonConverter))] public string? Content { get; set; }
    }

    private sealed class StoredChunk
    {
        [JsonPropertyName("id")] public string? Id { get; set; }
        [JsonPropertyName("documentId")] public string? DocumentId { get; set; }
        [JsonPropertyName("sourceId")] public string? SourceId { get; set; }
        [JsonPropertyName("sourceType")] public string? SourceType { get; set; }
        [JsonPropertyName("title")] public string? Title { get; set; }
        [JsonPropertyName("fileName")] public string? FileName { get; set; }
        [JsonPropertyName("content")] public string? Content { get; set; }
        [JsonPropertyName("chunkIndex")] public int ChunkIndex { get; set; }
        [JsonPropertyName("sectionTitle")] public string? SectionTitle { get; set; }
        [JsonPropertyName("pageNumber")] public int? PageNumber { get; set; }
        [JsonPropertyName("slideNumber")] public int? SlideNumber { get; set; }
        [JsonPropertyName("sheetName")] public string? SheetName { get; set; }
        [JsonPropertyName("startLine")] public int? StartLine { get; set; }
        [JsonPropertyName("endLine")] public int? EndLine { get; set; }
        [JsonPropertyName("uri")] public string? Uri { get; set; }
        [JsonPropertyName("extension")] public string? Extension { get; set; }
        [JsonPropertyName("mimeType")] public string? MimeType { get; set; }
        [JsonPropertyName("size")] public long? Size { get; set; }
        [JsonPropertyName("modifiedAt")] public DateTimeOffset? ModifiedAt { get; set; }
        [JsonPropertyName("indexedAt")] public DateTimeOffset? IndexedAt { get; set; }
        [JsonPropertyName("sourceLocation")] public DocumentSourceLocation? SourceLocation { get; set; }
        [JsonPropertyName("sourceLocationVersion")] public int? SourceLocationVersion { get; set; }
        [JsonPropertyName("sourceSpans")] public int[]? SourceSpans { get; set; }
    }
}
