namespace Lantern.Core.DocumentAccess;

/// <summary>
/// Result of authorizing an indexed source document against the crawler-level access policy.
/// Holds no file bytes; <see cref="FilePath"/> is server-side only and must never be returned
/// to clients.
/// </summary>
public sealed class DocumentSourceAccess
{
    private DocumentSourceAccess() { }

    public bool IsAuthorized { get; private init; }
    public DocumentAccessError? Error { get; private init; }

    /// <summary>"file" or "web".</summary>
    public string? SourceType { get; private init; }
    public Guid CrawlerId { get; private init; }

    /// <summary>Validated server-side path of an authorized file source.</summary>
    public string? FilePath { get; private init; }
    public DateTimeOffset? FileLastWriteTimeUtc { get; private init; }

    /// <summary>Canonical URL of an authorized web source.</summary>
    public string? SourceUrl { get; private init; }

    public bool IsFile => SourceType == "file";
    public bool IsWeb => SourceType == "web";

    public static DocumentSourceAccess File(Guid crawlerId, string filePath, DateTimeOffset? lastWriteTimeUtc) =>
        new() { IsAuthorized = true, SourceType = "file", CrawlerId = crawlerId, FilePath = filePath, FileLastWriteTimeUtc = lastWriteTimeUtc };

    public static DocumentSourceAccess Web(Guid crawlerId, string sourceUrl) =>
        new() { IsAuthorized = true, SourceType = "web", CrawlerId = crawlerId, SourceUrl = sourceUrl };

    public static DocumentSourceAccess Fail(DocumentAccessError error) =>
        new() { IsAuthorized = false, Error = error };
}
