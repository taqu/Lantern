using Lantern.Core.Desktop;
using Lantern.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Lantern.Infrastructure.Desktop;

public sealed class DesktopSourceResolver(IDbContextFactory<LanternDbContext> factory) : IDesktopSourceResolver
{
    private const int MaxDocumentIdLength = 128;

    public static string ServerPlatform => OperatingSystem.IsWindows() ? "Windows" : "Linux";

    public async Task<(DesktopSource? Source, DesktopSourceError Error)> ResolveAsync(string documentId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(documentId) || documentId.Length > MaxDocumentIdLength || !documentId.All(char.IsAsciiLetterOrDigit))
            return (null, DesktopSourceError.NotFound);

        await using LanternDbContext db = await factory.CreateDbContextAsync(cancellationToken);
        CrawledFileState? state = await db.CrawledFileStates.AsNoTracking()
            .Where(s => s.DocumentId == documentId)
            .FirstOrDefaultAsync(cancellationToken);
        if (state == null)
        {
            bool isWeb = await db.CrawledUrlStates.AsNoTracking().AnyAsync(s => s.DocumentId == documentId, cancellationToken);
            return (null, isWeb ? DesktopSourceError.Unsupported : DesktopSourceError.NotFound);
        }

        FileCrawlerProfileRecord? profile = await db.FileCrawlerProfiles.AsNoTracking()
            .Where(p => p.CrawlerId == state.CrawlerId)
            .FirstOrDefaultAsync(cancellationToken);
        if (profile == null || !profile.AllowDesktopAccess) return (null, DesktopSourceError.Forbidden);
        bool crawlerExists = await db.CrawlerDefinitions.AsNoTracking().AnyAsync(c => c.Id == state.CrawlerId, cancellationToken);
        if (!crawlerExists) return (null, DesktopSourceError.Forbidden);

        string? relative = RelativeTo(profile.RootPath, state.CanonicalPath);
        if (relative == null) return (null, DesktopSourceError.Forbidden);
        if (!File.Exists(state.CanonicalPath)) return (null, DesktopSourceError.NotFound);

        return (new DesktopSource(state.CrawlerId, ServerPlatform, relative, Path.GetFileName(state.CanonicalPath), state.LastWriteTimeUtc, state.FileSize), DesktopSourceError.None);
    }

    public async Task<IReadOnlySet<Guid>> GetDesktopEnabledCrawlerIdsAsync(CancellationToken cancellationToken = default)
    {
        await using LanternDbContext db = await factory.CreateDbContextAsync(cancellationToken);
        List<Guid> ids = await db.FileCrawlerProfiles.AsNoTracking().Where(p => p.AllowDesktopAccess).Select(p => p.CrawlerId).ToListAsync(cancellationToken);
        return ids.ToHashSet();
    }

    /// <summary>
    /// The '/'-separated path of <paramref name="file"/> below <paramref name="root"/> using this
    /// server's path semantics, or null when the file is not strictly inside the root. Linux names
    /// containing '\' cannot be expressed in the protocol and are rejected.
    /// </summary>
    public static string? RelativeTo(string root, string file)
    {
        try
        {
            string fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
            string fullFile = Path.GetFullPath(file);
            StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            string prefix = fullRoot + Path.DirectorySeparatorChar;
            if (!fullFile.StartsWith(prefix, comparison) || fullFile.Length == prefix.Length) return null;
            string rest = fullFile[prefix.Length..];
            if (!OperatingSystem.IsWindows() && rest.Contains('\\')) return null;
            string[] parts = rest.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (parts.Any(p => p.Length == 0 || p is "." or "..")) return null;
            return string.Join('/', parts);
        }
        catch (Exception ex) when (ex is ArgumentException or PathTooLongException or NotSupportedException)
        {
            return null;
        }
    }
}
