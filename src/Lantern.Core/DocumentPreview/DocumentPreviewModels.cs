using Lantern.Core.Search;

namespace Lantern.Core.DocumentPreview;

public enum DocumentPreviewAvailability
{
    Available,
    Disabled,
    AccessRequired,
    Unsupported,
    MetadataUnavailable
}

public enum DocumentPreviewKind
{
    Pdf,
    Image,
    ExtractedText,
    SourceCode,
    Unavailable
}

/// <summary>Why extended extracted text is or is not part of a preview.</summary>
public enum ExtractedTextState
{
    Available,
    /// <summary>Policy does not permit extended text for this source.</summary>
    NotPermitted,
    /// <summary>Permitted, but no indexed passages exist (e.g. chunk index disabled or not yet built).</summary>
    NotIndexed
}

public enum DocumentPreviewError
{
    Disabled,
    NotFound,
    Forbidden,
    InvalidRequest,
    Unavailable,
    Timeout
}

/// <summary>
/// A preview request. <see cref="ChunkId"/> selects the representative passage of a search hit;
/// <see cref="After"/> / <see cref="Before"/> continue ordered navigation from a passage ordinal
/// already returned for the same document. At most one of the three may be supplied.
/// </summary>
public sealed record DocumentPreviewRequest(
    string DocumentId,
    string? ChunkId = null,
    int? After = null,
    int? Before = null,
    string? HighlightQuery = null);

/// <summary>An ordered passage of indexed document text.</summary>
public sealed record PreviewSection(
    string SectionId,
    int Ordinal,
    string? Heading,
    DocumentSourceLocation? SourceLocation,
    IReadOnlyList<SnippetSegment> Content,
    bool IsRepresentativePassage,
    bool IsTruncated,
    IReadOnlyList<int?>? LineNumbers = null);

/// <summary>Presentation hints. They never replace backend authorization.</summary>
public sealed record DocumentPreviewCapabilities(
    bool CanViewExtractedText,
    bool CanViewOriginal,
    bool CanDownload,
    bool CanOpenSourceUrl,
    bool CanNavigateSections);

/// <summary>Metadata taken from the index; display formatting is left to the UI.</summary>
public sealed record DocumentPreviewMetadata(
    string? FileName,
    string? Extension,
    string? SourceType,
    string? SourcePath,
    string? SourceUrl,
    long? Size,
    DateTimeOffset? ModifiedAt,
    DateTimeOffset? IndexedAt);

public sealed record DocumentPreviewInfo(
    string DocumentId,
    string Title,
    DocumentPreviewKind Kind,
    string? NativePreviewUrl,
    string? OpenUrl,
    string? DownloadUrl,
    DocumentSourceLocation? SourceLocation,
    IReadOnlyList<PreviewSection> Sections,
    DocumentPreviewCapabilities Capabilities,
    DocumentPreviewMetadata Metadata,
    ExtractedTextState ExtractedText,
    bool HasPreviousSection,
    bool HasNextSection,
    bool IsTruncated,
    bool ContentMayBeStale);

public sealed class DocumentPreviewResult
{
    private DocumentPreviewResult() { }

    public bool IsSuccess { get; private init; }
    public DocumentPreviewError? Error { get; private init; }
    public DocumentPreviewInfo? Preview { get; private init; }

    public static DocumentPreviewResult Success(DocumentPreviewInfo preview) => new() { IsSuccess = true, Preview = preview };
    public static DocumentPreviewResult Fail(DocumentPreviewError error) => new() { IsSuccess = false, Error = error };
}
