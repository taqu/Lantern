using System.Diagnostics;
using Lantern.Core.DocumentAccess;
using Lantern.Core.DocumentPreview;
using Lantern.Core.Search;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Lantern.Infrastructure.DocumentPreview;

/// <summary>
/// Builds authorized, bounded previews of indexed documents.
/// <list type="bullet">
/// <item>Every request is authorized through <see cref="IDocumentAccessService.AuthorizeSourceAsync"/>;
/// nothing is cached, so revoking crawler access affects the next request.</item>
/// <item>Native previews only ever point at the existing Document Access <c>/open</c> endpoint.</item>
/// <item>Extracted text comes from the chunk index by exact identifier. Neighbouring passages are
/// addressed with <see cref="ChunkIdentity.Generate"/> from the authorized document ID and the
/// stored chunk ordinal, so a request can never reach another document's passages.</item>
/// </list>
/// </summary>
public sealed class DocumentPreviewService : IDocumentPreviewService
{
    public const int MaxOrdinal = 1_000_000;
    public const int MaxHighlightQueryLength = 500;
    private static readonly TimeSpan StaleTolerance = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);

    private readonly IDocumentAccessService _access;
    private readonly IDocumentContentStore _store;
    private readonly DocumentPreviewOptions _options;
    private readonly DocumentAccessOptions _accessOptions;
    private readonly ILogger<DocumentPreviewService> _logger;

    public DocumentPreviewService(
        IDocumentAccessService access,
        IDocumentContentStore store,
        IOptions<DocumentPreviewOptions> options,
        IOptions<DocumentAccessOptions> accessOptions,
        ILogger<DocumentPreviewService> logger)
    {
        _access = access;
        _store = store;
        _options = options.Value;
        _accessOptions = accessOptions.Value;
        _logger = logger;
    }

    public bool IsEnabled => _options.Enabled && _accessOptions.Enabled;

    public bool IsPreviewCandidate(SearchPageItem item) => GetAvailability(item) == DocumentPreviewAvailability.Available;

    public DocumentPreviewAvailability GetAvailability(SearchPageItem item)
    {
        bool web = SourcePathHelper.IsWebResult(item);
        bool textEnabled = _options.AllowExtractedTextPreview && (!web || _options.AllowWebContentPreview);
        bool nativeEnabled = !web && _options.AllowNativePreview && _accessOptions.AllowInlinePreview;
        if (!IsEnabled || (!textEnabled && !nativeEnabled))
            return DocumentPreviewAvailability.Disabled;
        if (string.IsNullOrWhiteSpace(item.Id))
            return DocumentPreviewAvailability.MetadataUnavailable;
        // DocumentAccess is only attached when the source crawler is approved (files) or the URL is safe (web).
        if (item.DocumentAccess == null)
            return !web && string.IsNullOrWhiteSpace(item.SourceId)
                ? DocumentPreviewAvailability.MetadataUnavailable
                : DocumentPreviewAvailability.AccessRequired;

        string? extension = item.Extension ?? Path.GetExtension(SourcePathHelper.GetCopyPath(item));
        if ((textEnabled && (_store.IsAvailable || _store.HasDocumentText)) || (nativeEnabled && PreviewFormats.IsNativeCandidate(extension)))
            return DocumentPreviewAvailability.Available;
        return textEnabled ? DocumentPreviewAvailability.MetadataUnavailable : DocumentPreviewAvailability.Unsupported;
    }

    public async Task<DocumentPreviewResult> GetPreviewAsync(DocumentPreviewRequest request, CancellationToken cancellationToken = default)
    {
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(RequestTimeout);
        try { return await LoadPreviewAsync(request, deadline.Token); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return DocumentPreviewResult.Fail(DocumentPreviewError.Timeout);
        }
    }

    private async Task<DocumentPreviewResult> LoadPreviewAsync(DocumentPreviewRequest request, CancellationToken cancellationToken)
    {
        if (!_options.Enabled)
            return DocumentPreviewResult.Fail(DocumentPreviewError.Disabled);
        if (!IsValid(request))
            return DocumentPreviewResult.Fail(DocumentPreviewError.InvalidRequest);

        long started = Stopwatch.GetTimestamp();

        DocumentSourceAccess source;
        try
        {
            source = await _access.AuthorizeSourceAsync(request.DocumentId, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Preview authorization failed for document {DocumentId}", request.DocumentId);
            return DocumentPreviewResult.Fail(DocumentPreviewError.Unavailable);
        }

        if (!source.IsAuthorized)
        {
            return DocumentPreviewResult.Fail(source.Error switch
            {
                DocumentAccessError.NotFound => DocumentPreviewError.NotFound,
                DocumentAccessError.Disabled or DocumentAccessError.Forbidden => DocumentPreviewError.Forbidden,
                _ => DocumentPreviewError.Unavailable
            });
        }

        string? fileExtension = source.IsFile ? Path.GetExtension(source.FilePath) : null;
        bool textPermitted = _options.AllowExtractedTextPreview
            && (source.IsFile || (source.IsWeb && _options.AllowWebContentPreview));
        bool nativePermitted = source.IsFile && CanUseNativePreview(fileExtension);

        if (!textPermitted && !nativePermitted)
            return DocumentPreviewResult.Fail(DocumentPreviewError.Forbidden);

        bool isNavigation = request.After != null || request.Before != null;
        if (isNavigation && !textPermitted)
            return DocumentPreviewResult.Fail(DocumentPreviewError.Forbidden);

        PassageWindow window = PassageWindow.Empty;
        if (textPermitted && _store.IsAvailable)
        {
            try
            {
                PassageWindow? loaded = await LoadPassagesAsync(request, source, cancellationToken);
                if (loaded == null)
                    return DocumentPreviewResult.Fail(DocumentPreviewError.InvalidRequest);
                window = loaded;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Preview passage retrieval failed for document {DocumentId}", request.DocumentId);
                if (isNavigation || (!nativePermitted && !_store.HasDocumentText))
                    return DocumentPreviewResult.Fail(DocumentPreviewError.Unavailable);
                // The main index or authorized native file may still be available.
                window = PassageWindow.Empty;
            }
        }

        if (textPermitted && !isNavigation && window.Chunks.All(chunk => string.IsNullOrWhiteSpace(chunk.Content))
            && _store.HasDocumentText)
        {
            try
            {
                SearchDocument? document = await _store.GetDocumentAsync(request.DocumentId, cancellationToken);
                if (document is not null && document.Id == request.DocumentId
                    && Guid.TryParse(document.SourceId, out Guid crawlerId) && crawlerId == source.CrawlerId)
                {
                    SearchChunk fallback = new()
                    {
                        Id = ChunkIdentity.Generate(document.Id, 0),
                        DocumentId = document.Id,
                        Title = document.Title,
                        FileName = document.FileName,
                        Extension = document.Extension,
                        Content = document.Content,
                        Size = document.Size,
                        ModifiedAt = document.ModifiedAt,
                        IndexedAt = document.IndexedAt == default ? null : document.IndexedAt
                    };
                    if (!string.IsNullOrWhiteSpace(fallback.Content))
                        window = new PassageWindow([fallback], null, null, false, false, false);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Primary index preview lookup failed for document {DocumentId}", request.DocumentId);
                if (!nativePermitted)
                    return DocumentPreviewResult.Fail(DocumentPreviewError.Unavailable);
            }
        }

        DocumentPreviewInfo info = Build(request, source, fileExtension, textPermitted, nativePermitted, window);

        _logger.LogDebug(
            "Preview {DocumentId} kind {Kind} sections {SectionCount} chars {Characters} in {ElapsedMs} ms",
            request.DocumentId, info.Kind, info.Sections.Count,
            info.Sections.Sum(s => s.Content.Sum(c => c.Text.Length)),
            Stopwatch.GetElapsedTime(started).TotalMilliseconds);

        return DocumentPreviewResult.Success(info);
    }

    private bool CanUseNativePreview(string? extension) =>
        _options.AllowNativePreview && _accessOptions.Enabled && _accessOptions.AllowInlinePreview
        && PreviewFormats.IsNativeCandidate(extension);

    private static bool IsValid(DocumentPreviewRequest request)
    {
        if (string.IsNullOrEmpty(request.DocumentId) || request.DocumentId.Length > 2048 || request.DocumentId.Any(char.IsControl))
            return false;
        int selectors = (request.ChunkId != null ? 1 : 0) + (request.After != null ? 1 : 0) + (request.Before != null ? 1 : 0);
        if (selectors > 1) return false;
        if (request.ChunkId != null && !IsChunkId(request.ChunkId)) return false;
        if (request.After is < 0 or > MaxOrdinal) return false;
        if (request.Before is < 1 or > MaxOrdinal) return false;
        return true;
    }

    private static bool IsChunkId(string value) =>
        value.Length == 64 && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    // ── Passage retrieval ────────────────────────────────────────────────────

    private sealed record PassageWindow(
        IReadOnlyList<SearchChunk> Chunks,
        int? RepresentativeOrdinal,
        SearchChunk? Representative,
        bool HasPrevious,
        bool HasNext,
        bool Navigable)
    {
        public static readonly PassageWindow Empty = new([], null, null, false, false, false);
    }

    /// <summary>Returns null when the request references a passage of another document.</summary>
    private async Task<PassageWindow?> LoadPassagesAsync(DocumentPreviewRequest request, DocumentSourceAccess source, CancellationToken ct)
    {
        string documentId = request.DocumentId;
        int count = _options.InitialSectionCount;
        SearchChunk? anchor = null;
        int start;

        if (request.ChunkId != null)
        {
            anchor = await _store.GetChunkAsync(request.ChunkId, ct);
            if (anchor != null)
            {
                if (!string.Equals(anchor.DocumentId, documentId, StringComparison.Ordinal) || !BelongsToSource(anchor, source))
                {
                    _logger.LogWarning("Preview rejected: chunk {ChunkId} does not belong to document {DocumentId}", request.ChunkId, documentId);
                    return null;
                }
                if (!IsOrderedChunk(anchor, documentId))
                {
                    // Identity scheme does not match the stored ordinal: show the passage alone
                    // rather than guessing which passages are adjacent.
                    return new PassageWindow([anchor], anchor.ChunkIndex, anchor, false, false, false);
                }
                start = Math.Max(0, anchor.ChunkIndex - (count - 1) / 2);
            }
            else
            {
                // The passage no longer exists (document re-indexed). Fall back to the beginning.
                start = 0;
            }
        }
        else if (request.After is int after)
        {
            start = after + 1;
        }
        else if (request.Before is int before)
        {
            start = Math.Max(0, before - count);
            count = before - start;
        }
        else
        {
            start = 0;
        }

        // Fetch the window plus one passage beyond it to learn whether more content follows.
        int last = Math.Min(start + count, MaxOrdinal);
        Dictionary<int, SearchChunk> fetched = [];
        if (anchor != null && IsOrderedChunk(anchor, documentId)) fetched[anchor.ChunkIndex] = anchor;

        List<int> ordinals = Enumerable.Range(start, Math.Max(0, last - start + 1)).Where(o => !fetched.ContainsKey(o)).ToList();
        SearchChunk?[] results = await Task.WhenAll(ordinals.Select(o => _store.GetChunkAsync(ChunkIdentity.Generate(documentId, o), ct)));
        for (int i = 0; i < ordinals.Count; i++)
        {
            SearchChunk? chunk = results[i];
            if (chunk != null && string.Equals(chunk.DocumentId, documentId, StringComparison.Ordinal)
                && chunk.ChunkIndex == ordinals[i] && IsOrderedChunk(chunk, documentId) && BelongsToSource(chunk, source))
                fetched[ordinals[i]] = chunk;
        }

        int windowEnd = start + count - 1;
        int? centre = anchor != null && fetched.ContainsKey(anchor.ChunkIndex) ? anchor.ChunkIndex
            : request.Before is int b ? (fetched.ContainsKey(b - 1) ? b - 1 : null)
            : (fetched.ContainsKey(start) ? start : null);

        if (centre is not int c)
            return new PassageWindow([], null, null, false, false, true);

        // Keep only passages contiguous with the centre so that gaps are never bridged.
        int first = c;
        while (first - 1 >= start && fetched.ContainsKey(first - 1)) first--;
        int lastKept = c;
        while (lastKept + 1 <= windowEnd && fetched.ContainsKey(lastKept + 1)) lastKept++;

        // Ordinals are assigned contiguously from zero. A gap inside the window means the index is
        // inconsistent (e.g. mid re-index), so navigation is never offered across it.
        bool hasPrevious = first == start && start > 0;
        bool hasNext = lastKept == windowEnd && fetched.ContainsKey(windowEnd + 1);

        List<SearchChunk> chunks = [];
        for (int o = first; o <= lastKept; o++) chunks.Add(fetched[o]);

        SearchChunk? representative = anchor != null && fetched.ContainsKey(anchor.ChunkIndex) ? anchor : null;
        return new PassageWindow(chunks, representative?.ChunkIndex, representative, hasPrevious, hasNext, true);
    }

    private static bool IsOrderedChunk(SearchChunk chunk, string documentId) =>
        chunk.ChunkIndex >= 0 && chunk.ChunkIndex <= MaxOrdinal
        && string.Equals(chunk.Id, ChunkIdentity.Generate(documentId, chunk.ChunkIndex), StringComparison.Ordinal);

    private static bool BelongsToSource(SearchChunk chunk, DocumentSourceAccess source) =>
        !Guid.TryParse(chunk.SourceId, out Guid crawlerId) || crawlerId == source.CrawlerId;

    // ── Result assembly ──────────────────────────────────────────────────────

    private DocumentPreviewInfo Build(
        DocumentPreviewRequest request,
        DocumentSourceAccess source,
        string? fileExtension,
        bool textPermitted,
        bool nativePermitted,
        PassageWindow window)
    {
        SearchChunk? reference = window.Representative ?? window.Chunks.FirstOrDefault();
        string? extension = fileExtension ?? reference?.Extension;
        string encoded = DocumentAccessId.Encode(request.DocumentId);

        List<PreviewSection> sections = BuildSections(window, request.HighlightQuery, out bool truncated, out bool droppedBefore, out bool droppedAfter);

        DocumentSourceLocation? representativeLocation = window.Representative is { } rep
            ? LocationOf(rep)
            : null;

        DocumentPreviewKind kind;
        if (nativePermitted && PreviewFormats.IsPdf(extension)) kind = DocumentPreviewKind.Pdf;
        else if (nativePermitted && PreviewFormats.IsNativeImage(extension)) kind = DocumentPreviewKind.Image;
        else if (sections.Count > 0) kind = PreviewFormats.IsSourceCode(extension) ? DocumentPreviewKind.SourceCode : DocumentPreviewKind.ExtractedText;
        else kind = DocumentPreviewKind.Unavailable;

        string? nativeUrl = null;
        if (nativePermitted)
        {
            nativeUrl = $"/documents/{encoded}/open";
            if (kind == DocumentPreviewKind.Pdf && representativeLocation?.PageNumber is int page)
                nativeUrl += $"#page={page}";
        }

        string? openUrl = source.IsFile
            ? (_accessOptions.AllowInlinePreview || _accessOptions.AllowDownload ? $"/documents/{encoded}/open" : null)
            : source.SourceUrl;
        string? downloadUrl = source.IsFile && _accessOptions.AllowDownload ? $"/documents/{encoded}/download" : null;

        ExtractedTextState textState = !textPermitted ? ExtractedTextState.NotPermitted
            : sections.Count > 0 ? ExtractedTextState.Available
            : ExtractedTextState.NotIndexed;

        bool stale = source.IsFile && reference?.ModifiedAt is DateTimeOffset indexedWrite
            && source.FileLastWriteTimeUtc is DateTimeOffset currentWrite
            && (currentWrite - indexedWrite).Duration() > StaleTolerance;

        string? fileName = reference?.FileName ?? (source.FilePath != null ? Path.GetFileName(source.FilePath) : null);
        string title = !string.IsNullOrWhiteSpace(reference?.Title) ? reference!.Title
            : !string.IsNullOrWhiteSpace(fileName) ? fileName!
            : "(Untitled)";

        DocumentPreviewMetadata metadata = new(
            FileName: fileName,
            Extension: extension,
            SourceType: source.SourceType,
            SourcePath: source.IsFile ? source.FilePath : null,
            SourceUrl: source.IsWeb ? source.SourceUrl : null,
            Size: reference?.Size,
            ModifiedAt: reference?.ModifiedAt,
            IndexedAt: reference?.IndexedAt);

        bool hasPrevious = sections.Count > 0 && (window.HasPrevious || droppedBefore);
        bool hasNext = sections.Count > 0 && (window.HasNext || droppedAfter);

        DocumentPreviewCapabilities capabilities = new(
            CanViewExtractedText: sections.Count > 0,
            CanViewOriginal: nativePermitted,
            CanDownload: downloadUrl != null,
            CanOpenSourceUrl: source.IsWeb && source.SourceUrl != null,
            CanNavigateSections: window.Navigable && (hasPrevious || hasNext));

        return new DocumentPreviewInfo(
            DocumentId: request.DocumentId,
            Title: title,
            Kind: kind,
            NativePreviewUrl: nativeUrl,
            OpenUrl: openUrl,
            DownloadUrl: downloadUrl,
            SourceLocation: representativeLocation,
            Sections: sections,
            Capabilities: capabilities,
            Metadata: metadata,
            ExtractedText: textState,
            HasPreviousSection: window.Navigable && hasPrevious,
            HasNextSection: window.Navigable && hasNext,
            IsTruncated: truncated,
            ContentMayBeStale: stale);
    }

    /// <summary>
    /// Applies the per-response character budget. The representative passage is served first,
    /// then neighbours by distance, so trimming only ever removes passages at the window edges.
    /// </summary>
    private List<PreviewSection> BuildSections(PassageWindow window, string? query, out bool truncated, out bool droppedBefore, out bool droppedAfter)
    {
        truncated = false;
        droppedBefore = false;
        droppedAfter = false;
        if (window.Chunks.All(chunk => string.IsNullOrWhiteSpace(chunk.Content))) return [];

        IReadOnlyList<string> terms = query is { Length: <= MaxHighlightQueryLength }
            ? PreviewHighlighter.ExtractTerms(query)
            : [];

        int centreIndex = 0;
        if (window.RepresentativeOrdinal is int repOrdinal)
        {
            for (int i = 0; i < window.Chunks.Count; i++)
                if (window.Chunks[i].ChunkIndex == repOrdinal) { centreIndex = i; break; }
        }

        int[] order = Enumerable.Range(0, window.Chunks.Count)
            .OrderBy(i => Math.Abs(i - centreIndex)).ThenBy(i => i).ToArray();

        int remaining = _options.MaxCharactersPerResponse;
        string?[] contents = new string?[window.Chunks.Count];
        bool[] cut = new bool[window.Chunks.Count];
        foreach (int i in order)
        {
            string content = window.Chunks[i].Content ?? "";
            if (remaining <= 0) break;
            if (content.Length > remaining && i != centreIndex)
            {
                // Neighbours are kept whole or dropped (and stay reachable through navigation);
                // cutting one would leave a gap next to the passage the user is reading.
                break;
            }
            if (content.Length > remaining)
            {
                contents[i] = content[..remaining];
                cut[i] = true;
                truncated = true;
                remaining = 0;
            }
            else
            {
                contents[i] = content;
                remaining -= content.Length;
            }
        }

        int firstKept = Array.FindIndex(contents, c => c != null);
        int lastKept = Array.FindLastIndex(contents, c => c != null);
        droppedBefore = firstKept > 0;
        droppedAfter = lastKept < window.Chunks.Count - 1;
        if (droppedBefore || droppedAfter) truncated = true;

        List<PreviewSection> sections = [];
        for (int i = firstKept; i <= lastKept; i++)
        {
            SearchChunk chunk = window.Chunks[i];
            string text = contents[i] ?? "";
            sections.Add(new PreviewSection(
                SectionId: chunk.Id,
                Ordinal: chunk.ChunkIndex,
                Heading: string.IsNullOrWhiteSpace(chunk.SectionTitle) ? null : chunk.SectionTitle,
                SourceLocation: LocationOf(chunk),
                Content: PreviewHighlighter.Highlight(text, terms),
                IsRepresentativePassage: window.RepresentativeOrdinal == chunk.ChunkIndex,
                IsTruncated: cut[i],
                LineNumbers: LineNumbersOf(chunk, text)));
        }
        return sections;
    }

    // The location is always derived from the authorized, ownership-checked chunk itself; clients
    // never supply locations, so a location cannot be used to reach other content.
    private static DocumentSourceLocation? LocationOf(SearchChunk chunk) =>
        DocumentSourceLocation.Resolve(chunk.SourceLocation, chunk.SourceLocationVersion,
            chunk.PageNumber, chunk.SlideNumber, chunk.SheetName, chunk.StartLine, chunk.EndLine);

    /// <summary>
    /// Original line (or worksheet row) number of each displayed line, from the chunk's verified line
    /// spans. Null when the chunk has no spans (legacy records, or passages whose text does not
    /// reproduce source lines verbatim); a gutter is then not shown rather than approximated.
    /// </summary>
    private static IReadOnlyList<int?>? LineNumbersOf(SearchChunk chunk, string displayedText)
    {
        if (chunk.SourceLocationVersion is not >= 1 || chunk.SourceSpans == null) return null;
        int storedLines = chunk.Content.AsSpan().Count('\n') + 1;
        if (SourceLineSpan.Unpack(chunk.SourceSpans, storedLines) is not { } spans) return null;
        int displayedLines = displayedText.AsSpan().Count('\n') + 1;
        int?[] numbers = SourceLineSpan.ToLineNumbers(spans, Math.Min(displayedLines, storedLines));
        return numbers.Any(n => n != null) ? numbers : null;
    }
}
