namespace Lantern.Core.Mcp;

/// <summary>
/// Controls whether and how the Lantern MCP gateway accepts external connections.
/// </summary>
public enum McpAccessMode
{
    /// <summary>
    /// MCP gateway is closed. All external requests are rejected.
    /// This is the default.
    /// </summary>
    Disabled = 0,

    /// <summary>
    /// MCP gateway accepts connections from clients presenting a valid issued Lantern token.
    /// Credentials are managed by administrators and are not published to anonymous users.
    /// </summary>
    Restricted = 1,

    /// <summary>
    /// MCP gateway accepts connections using a shared public token that administrators
    /// may publish. Requires explicit administrative approval. Only suitable for indexes
    /// whose content is intended for the exposed audience.
    /// </summary>
    Public = 2,
}
