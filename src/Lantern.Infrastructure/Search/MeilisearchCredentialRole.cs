namespace Lantern.Infrastructure.Search;

/// <summary>
/// Logical Meilisearch credential roles used by Lantern.
/// Each role maps to a scoped Meilisearch API key provisioned through the
/// <c>/keys</c> endpoint with the minimum necessary actions and index scope.
/// </summary>
/// <remarks>
/// The master key is deliberately NOT a role: it is used only to create and
/// manage the scoped keys below and is never consumed by ordinary services.
/// </remarks>
public enum MeilisearchCredentialRole
{
    /// <summary>Read-only search access. Actions: <c>search</c>.</summary>
    Search = 1,

    /// <summary>
    /// Document write + index/settings management for background crawlers and
    /// indexing services. Actions: <c>search</c>, <c>documents.*</c>,
    /// <c>indexes.*</c>, <c>tasks.get</c>, <c>settings.*</c>, <c>stats.get</c>.
    /// </summary>
    Indexing = 2,

    /// <summary>
    /// Authorized server-side administrative operations: indexing-plus
    /// task management, dumps/snapshots, and version diagnostics. Excludes
    /// <c>keys.*</c>, which remains with the master key alone.
    /// </summary>
    Admin = 3,

    /// <summary>
    /// Read-only upstream credential forwarded to Meilisearch native MCP.
    /// Actions: <c>search</c>, <c>indexes.get</c>, <c>documents.get</c>.
    /// Never exposed to external clients.
    /// </summary>
    Mcp = 4,

    /// <summary>
    /// Read-only exact-ID document retrieval for the search result preview panel.
    /// Actions: <c>documents.get</c> only (no search, no enumeration rights are used).
    /// Lantern authorizes every preview request before using it and derives
    /// chunk identifiers only from the authorized document. Never exposed to browsers.
    /// </summary>
    Preview = 5,
}
