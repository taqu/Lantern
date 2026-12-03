namespace Lantern.Core.DocumentAccess;

public interface IDocumentAccessService
{
    bool IsAccessEnabled { get; }
    Task<IReadOnlySet<Guid>> GetAllowedCrawlerIdsAsync(CancellationToken ct = default);
    Task<DocumentAccessOutcome> ResolveAsync(string encodedDocumentId, bool preferAttachment, CancellationToken ct = default);
}
