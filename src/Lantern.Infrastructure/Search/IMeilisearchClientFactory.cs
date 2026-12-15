using Meilisearch;

namespace Lantern.Infrastructure.Search;

/// <summary>
/// Returns <see cref="MeilisearchClient"/> instances whose Bearer token matches
/// the requested logical role. Each role's client is cached for the process
/// lifetime; callers receive a shared, thread-safe instance.
/// </summary>
public interface IMeilisearchClientFactory
{
    /// <summary>
    /// Create clients
    /// </summary>
    /// <returns></returns>
    Task EnsureClientsAsync(CancellationToken cancellationToken);

    /// <summary>Search-only client (<c>search</c> action; <c>lantern-*</c> indexes).</summary>
    MeilisearchClient GetSearchClient();

    /// <summary>
    /// Indexing client for background crawlers and indexing services
    /// (documents, index + settings management, task inspection).
    /// </summary>
    MeilisearchClient GetIndexingClient();

    // The SDK does not expose vector retrieval on the documents API or batch progress.
    HttpClient? GetIndexingHttpClient() => null;

    /// <summary>
    /// Administrative client for authorized server-side maintenance.
    /// Includes <c>Indexing</c> + task cancellation, dumps, and snapshots;
    /// excludes <c>keys.*</c>, which stays with the master key.
    /// </summary>
    MeilisearchClient GetAdminClient();

    /// <summary>
    /// Read-only upstream client for the native MCP gateway.
    /// Actions: <c>search</c>, <c>indexes.get</c>, <c>documents.get</c>.
    /// Never expose this client's key to external callers.
    /// </summary>
    MeilisearchClient GetMcpClient();

    /// <summary>
    /// Exact-ID document retrieval client for authorized previews.
    /// Actions: <c>documents.get</c>. Never expose this client's key to browsers.
    /// </summary>
    MeilisearchClient GetPreviewClient();
}
