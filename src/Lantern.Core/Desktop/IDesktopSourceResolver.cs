namespace Lantern.Core.Desktop;

/// <summary>A crawled file expressed relative to its crawler root, for the Desktop Helper.</summary>
public sealed record DesktopSource(
    Guid CrawlerId,
    string Platform,
    string RelativePath,
    string DisplayName,
    DateTimeOffset LastWriteTimeUtc,
    long Size);

public enum DesktopSourceError { None, NotFound, Forbidden, Unsupported }

public interface IDesktopSourceResolver
{
    /// <summary>
    /// Resolves a document ID to a file source whose crawler allows desktop access, using current
    /// database state. Web pages and files outside their crawler root are never resolved.
    /// </summary>
    Task<(DesktopSource? Source, DesktopSourceError Error)> ResolveAsync(string documentId, CancellationToken cancellationToken = default);

    /// <summary>Crawler IDs whose files may be offered desktop actions (presentation hint only).</summary>
    Task<IReadOnlySet<Guid>> GetDesktopEnabledCrawlerIdsAsync(CancellationToken cancellationToken = default);
}
