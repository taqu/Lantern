using Lantern.Core.Crawling;
using Lantern.Core.DocumentAccess;
using Lantern.Core.Search;
using Lantern.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Lantern.Infrastructure.DocumentAccess;

public sealed class DocumentAccessService : IDocumentAccessService
{
    private const int MaxDocumentIdLength = 2048;

    private readonly IDbContextFactory<LanternDbContext> _factory;
    private readonly DocumentAccessOptions _options;
    private readonly ILogger<DocumentAccessService> _logger;

    public DocumentAccessService(
        IDbContextFactory<LanternDbContext> factory,
        IOptions<DocumentAccessOptions> options,
        ILogger<DocumentAccessService> logger)
    {
        _factory = factory;
        _options = options.Value;
        _logger = logger;
    }

    public bool IsAccessEnabled => _options.Enabled;

    public async Task<IReadOnlySet<Guid>> GetAllowedCrawlerIdsAsync(CancellationToken ct = default)
    {
        if (!_options.Enabled) return new HashSet<Guid>();

        await using LanternDbContext db = await _factory.CreateDbContextAsync(ct);
        List<Guid> ids = await db.FileCrawlerProfiles
            .AsNoTracking()
            .Where(p => p.AllowDocumentAccess)
            .Select(p => p.CrawlerId)
            .ToListAsync(ct);

        return new HashSet<Guid>(ids);
    }

    public async Task<DocumentAccessOutcome> ResolveAsync(
        string encodedDocumentId,
        bool preferAttachment,
        CancellationToken ct = default)
    {
        if (!_options.Enabled)
            return DocumentAccessOutcome.Fail(DocumentAccessError.Disabled);

        // Decode the base64url document ID
        string documentId;
        try
        {
            documentId = DocumentAccessId.Decode(encodedDocumentId);
        }
        catch
        {
            return DocumentAccessOutcome.Fail(DocumentAccessError.NotFound);
        }

        if (!IsPlausibleDocumentId(documentId))
            return DocumentAccessOutcome.Fail(DocumentAccessError.NotFound);

        // Only file sources are delivered here; web results link to their original URL.
        await using LanternDbContext db = await _factory.CreateDbContextAsync(ct);
        DocumentSourceAccess? source = await AuthorizeFileAsync(db, documentId, ct);
        if (source == null)
            return DocumentAccessOutcome.Fail(DocumentAccessError.NotFound);
        if (!source.IsAuthorized)
            return DocumentAccessOutcome.Fail(source.Error!.Value);

        string filePath = source.FilePath!;

        // Determine content type and delivery mode
        string extension = Path.GetExtension(filePath);
        bool isInline = InlineContentTypes.IsInline(extension) && _options.AllowInlinePreview && !preferAttachment;

        if (!isInline && !_options.AllowDownload)
            return DocumentAccessOutcome.Fail(DocumentAccessError.Forbidden);

        string contentType = InlineContentTypes.GetContentType(extension) ?? "application/octet-stream";

        _logger.LogInformation(
            "Document access: {DocumentId}, inline={IsInline}",
            documentId, isInline);

        return DocumentAccessOutcome.Success(filePath, contentType, Path.GetFileName(filePath), isInline);
    }

    public async Task<DocumentSourceAccess> AuthorizeSourceAsync(string documentId, CancellationToken ct = default)
    {
        if (!_options.Enabled)
            return DocumentSourceAccess.Fail(DocumentAccessError.Disabled);
        if (!IsPlausibleDocumentId(documentId))
            return DocumentSourceAccess.Fail(DocumentAccessError.NotFound);

        await using LanternDbContext db = await _factory.CreateDbContextAsync(ct);

        DocumentSourceAccess? file = await AuthorizeFileAsync(db, documentId, ct);
        if (file != null) return file;

        CrawledUrlState? urlState = await db.CrawledUrlStates
            .AsNoTracking()
            .Where(s => s.DocumentId == documentId)
            .FirstOrDefaultAsync(ct);
        if (urlState == null)
            return DocumentSourceAccess.Fail(DocumentAccessError.NotFound);
        if (urlState.SyncStatus == nameof(UrlSyncStatus.NotFound))
            return DocumentSourceAccess.Fail(DocumentAccessError.NotFound);

        bool crawlerExists = await db.WebCrawlerProfiles
            .AsNoTracking()
            .AnyAsync(p => p.CrawlerId == urlState.CrawlerId, ct);
        if (!crawlerExists)
            return DocumentSourceAccess.Fail(DocumentAccessError.Forbidden);
        if (!UrlValidator.IsSafeDisplayUrl(urlState.CanonicalUrl))
            return DocumentSourceAccess.Fail(DocumentAccessError.Forbidden);

        return DocumentSourceAccess.Web(urlState.CrawlerId, urlState.CanonicalUrl);
    }

    /// <summary>
    /// Returns null when the identifier is not a crawled file; otherwise the authorization result.
    /// </summary>
    private async Task<DocumentSourceAccess?> AuthorizeFileAsync(LanternDbContext db, string documentId, CancellationToken ct)
    {
        CrawledFileState? state = await db.CrawledFileStates
            .AsNoTracking()
            .Where(s => s.DocumentId == documentId)
            .FirstOrDefaultAsync(ct);

        if (state == null)
            return null;

        // Check crawler-level permission
        FileCrawlerProfileRecord? profile = await db.FileCrawlerProfiles
            .AsNoTracking()
            .Where(p => p.CrawlerId == state.CrawlerId)
            .FirstOrDefaultAsync(ct);

        if (profile == null || !profile.AllowDocumentAccess)
            return DocumentSourceAccess.Fail(DocumentAccessError.Forbidden);

        // Filesystem containment validation
        string filePath = state.CanonicalPath;
        string? validationError = ValidateFilesystemContainment(filePath, profile.RootPath);
        if (validationError != null)
        {
            _logger.LogWarning(
                "Filesystem containment validation failed for document {DocumentId}: {Reason}",
                documentId, validationError);
            return DocumentSourceAccess.Fail(DocumentAccessError.Forbidden);
        }

        FileInfo info = new FileInfo(filePath);
        if (!info.Exists)
            return DocumentSourceAccess.Fail(DocumentAccessError.NotFound);

        return DocumentSourceAccess.File(state.CrawlerId, filePath, new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero));
    }

    private static bool IsPlausibleDocumentId(string documentId) =>
        documentId.Length is > 0 and <= MaxDocumentIdLength && !documentId.Any(char.IsControl);

    private static string? ValidateFilesystemContainment(string filePath, string rootPath)
    {
        try
        {
            string resolvedFile = ResolvePath(filePath);
            string resolvedRoot = Path.TrimEndingDirectorySeparator(ResolvePath(rootPath));

            StringComparison comparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

            // Ensure root ends with a separator to prevent prefix confusion
            // e.g., D:\Documents must not match D:\DocumentsBackup
            string rootPrefix = resolvedRoot + Path.DirectorySeparatorChar;
            if (!resolvedFile.StartsWith(rootPrefix, comparison))
                return "File is outside the authorized root.";

            // The crawler never follows reparse points (symbolic links, junctions, mount points).
            // Reject any that appear between the root and the file so a path swapped for a link
            // after indexing cannot escape the authorized root.
            string? current = resolvedFile;
            while (current != null && current.Length > resolvedRoot.Length)
            {
                FileSystemInfo info = File.Exists(current) ? new FileInfo(current) : new DirectoryInfo(current);
                if (info.Exists && (info.Attributes & FileAttributes.ReparsePoint) != 0)
                    return "Path contains a reparse point.";
                current = Path.GetDirectoryName(current);
            }

            return null;
        }
        catch (Exception ex)
        {
            return $"Path resolution failed: {ex.Message}";
        }
    }

    private static string ResolvePath(string path) => Path.GetFullPath(path);
}
