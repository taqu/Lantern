namespace Lantern.Core.DocumentAccess;

public interface IDocumentAccessService
{
    bool IsAccessEnabled { get; }
    Task<IReadOnlySet<Guid>> GetAllowedCrawlerIdsAsync(CancellationToken ct = default);
    Task<DocumentAccessOutcome> ResolveAsync(string encodedDocumentId, bool preferAttachment, CancellationToken ct = default);

    /// <summary>
    /// Authorizes a canonical document identifier against the crawler-level access policy,
    /// without choosing a delivery mode. File sources must belong to a crawler with
    /// <c>AllowDocumentAccess</c>, stay inside its root and still exist. Web sources must
    /// belong to an existing web crawler and must not be marked as gone.
    /// Evaluated on every call; nothing is cached.
    /// </summary>
    Task<DocumentSourceAccess> AuthorizeSourceAsync(string documentId, CancellationToken ct = default);
}
