namespace Lantern.Core.Mcp;

/// <summary>
/// Configuration for the Lantern MCP gateway.
/// Tokens are stored separately via ISecretStore — never in this file.
/// </summary>
public sealed class McpOptions
{
    public const string SectionName = "Mcp";

    /// <summary>Effective access mode. Default is Disabled.</summary>
    public McpAccessMode AccessMode { get; set; } = McpAccessMode.Disabled;

    /// <summary>
    /// When true, the /integrations/mcp page exposes connection information
    /// (endpoint URL, client config examples) to anonymous visitors
    /// in Public mode. Has no effect when AccessMode is Disabled or Restricted.
    /// </summary>
    public bool ExposeConnectionInfo { get; set; } = true;

    /// <summary>
    /// When true, anonymous users may retrieve the public MCP token via the
    /// credential retrieval endpoint (GET /api/mcp/token).
    /// Only effective when AccessMode is Public and ExposeConnectionInfo is true.
    /// Disabled by default — enable deliberately after understanding that the
    /// distributed token is effectively public information.
    /// </summary>
    public bool AllowAnonymousKeyDisclosure { get; set; } = false;

    /// <summary>
    /// Meilisearch index UIDs accessible through MCP.
    /// An empty list means no access. Wildcard access is not supported.
    /// </summary>
    public List<string> AllowedIndexes { get; set; } = [];

    /// <summary>
    /// Whether the native MCP describeIndex tool is permitted to retrieve
    /// sample documents from allowed indexes.
    /// </summary>
    public bool AllowDocumentRead { get; set; } = true;

    /// <summary>
    /// Optional explicit base URL for the MCP gateway endpoint, used in
    /// connection information pages for reverse-proxy deployments.
    /// When empty, the URL is inferred from the current request.
    /// </summary>
    public string ExternalBaseUrl { get; set; } = "";

    public McpSecurityOptions Security { get; set; } = new();
    public McpRateLimitingOptions RateLimiting { get; set; } = new();
    public McpLimitsOptions Limits { get; set; } = new();
    public McpDiagnosticsOptions Diagnostics { get; set; } = new();

    public string? GetValidationError()
    {
        if (AccessMode == McpAccessMode.Public && AllowedIndexes.Count == 0)
            return "Mcp:AllowedIndexes must contain at least one index when AccessMode is Public.";
        if (Limits.MaxSearchResultsPerQuery < 1 || Limits.MaxSearchResultsPerQuery > 1000)
            return "Mcp:Limits:MaxSearchResultsPerQuery must be between 1 and 1000.";
        if (Limits.MaxQueriesPerRequest < 1 || Limits.MaxQueriesPerRequest > 50)
            return "Mcp:Limits:MaxQueriesPerRequest must be between 1 and 50.";
        if (Limits.RequestTimeoutSeconds < 5 || Limits.RequestTimeoutSeconds > 300)
            return "Mcp:Limits:RequestTimeoutSeconds must be between 5 and 300.";
        return null;
    }
}

public sealed class McpSecurityOptions
{
    /// <summary>Reject MCP requests from non-local clients over plain HTTP.</summary>
    public bool RequireHttpsForRemoteClients { get; set; } = true;
}

public sealed class McpRateLimitingOptions
{
    public bool Enabled { get; set; } = true;
    public int RequestsPerMinute { get; set; } = 60;
    public int MaxConcurrentRequests { get; set; } = 4;
}

public sealed class McpLimitsOptions
{
    public int MaxRequestBodyBytes { get; set; } = 262144;
    public int MaxSearchResultsPerQuery { get; set; } = 50;
    public int MaxQueriesPerRequest { get; set; } = 5;
    public int RequestTimeoutSeconds { get; set; } = 30;
}

public sealed class McpDiagnosticsOptions
{
    public bool EnableAuditLogging { get; set; } = true;
    /// <summary>
    /// When true, search query text is included in audit log entries.
    /// Disabled by default to avoid logging potentially sensitive search terms.
    /// </summary>
    public bool LogQueryText { get; set; } = false;
}
