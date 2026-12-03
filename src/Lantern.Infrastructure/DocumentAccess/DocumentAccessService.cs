using Lantern.Core.DocumentAccess;
using Lantern.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Lantern.Infrastructure.DocumentAccess;

public sealed class DocumentAccessService : IDocumentAccessService
{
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

        // Only handle file:// URIs — web URLs are linked directly
        if (!documentId.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            return DocumentAccessOutcome.Fail(DocumentAccessError.NotFound);

        await using LanternDbContext db = await _factory.CreateDbContextAsync(ct);

        // Look up the crawled file state by document ID
        CrawledFileState? state = await db.CrawledFileStates
            .AsNoTracking()
            .Where(s => s.DocumentId == documentId)
            .FirstOrDefaultAsync(ct);

        if (state == null)
            return DocumentAccessOutcome.Fail(DocumentAccessError.NotFound);

        // Check crawler-level permission
        FileCrawlerProfileRecord? profile = await db.FileCrawlerProfiles
            .AsNoTracking()
            .Where(p => p.CrawlerId == state.CrawlerId)
            .FirstOrDefaultAsync(ct);

        if (profile == null || !profile.AllowDocumentAccess)
            return DocumentAccessOutcome.Fail(DocumentAccessError.Forbidden);

        // Filesystem containment validation
        string filePath = state.CanonicalPath;
        string rootPath = profile.RootPath;

        string? validationError = ValidateFilesystemContainment(filePath, rootPath);
        if (validationError != null)
        {
            _logger.LogWarning(
                "Filesystem containment validation failed for document {DocumentId}: {Reason}",
                documentId, validationError);
            return DocumentAccessOutcome.Fail(DocumentAccessError.Forbidden);
        }

        // Check the file exists
        if (!File.Exists(filePath))
            return DocumentAccessOutcome.Fail(DocumentAccessError.NotFound);

        // Determine content type and delivery mode
        string extension = Path.GetExtension(filePath);
        bool isInline = InlineContentTypes.IsInline(extension) && _options.AllowInlinePreview && !preferAttachment;

        if (!isInline && !_options.AllowDownload)
            return DocumentAccessOutcome.Fail(DocumentAccessError.Forbidden);

        string contentType = InlineContentTypes.GetContentType(extension) ?? "application/octet-stream";

        _logger.LogInformation(
            "Document access: {DocumentId}, inline={IsInline}",
            documentId, isInline);

        return DocumentAccessOutcome.Success(filePath, contentType, Path.GetFileName(filePath));
    }

    private static string? ValidateFilesystemContainment(string filePath, string rootPath)
    {
        try
        {
            string resolvedFile = ResolvePath(filePath);
            string resolvedRoot = ResolvePath(rootPath);

            // Ensure root ends with a separator to prevent prefix confusion
            // e.g., D:\Documents must not match D:\DocumentsBackup
            if (!resolvedRoot.EndsWith(Path.DirectorySeparatorChar))
                resolvedRoot += Path.DirectorySeparatorChar;

            StringComparison comparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

            if (!resolvedFile.StartsWith(resolvedRoot, comparison))
                return "File is outside the authorized root.";

            return null;
        }
        catch (Exception ex)
        {
            return $"Path resolution failed: {ex.Message}";
        }
    }

    private static string ResolvePath(string path)
    {
        string full = Path.GetFullPath(path);
        try
        {
            if (File.Exists(full))
            {
                FileInfo fi = new FileInfo(full);
                return fi.FullName;
            }
            else if (Directory.Exists(full))
            {
                DirectoryInfo di = new DirectoryInfo(full);
                return di.FullName;
            }
            return full;
        }
        catch
        {
            return full;
        }
    }
}
