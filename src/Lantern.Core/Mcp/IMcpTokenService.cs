namespace Lantern.Core.Mcp;

/// <summary>
/// Manages the Lantern MCP client token lifecycle.
/// Client tokens are independent bearer credentials issued by Lantern.
/// They are never usable as Meilisearch REST API credentials.
/// </summary>
public interface IMcpTokenService
{
    /// <summary>
    /// Returns true when a restricted token has been issued and is active.
    /// </summary>
    Task<bool> HasRestrictedTokenAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Returns true when a public token has been issued and is active.
    /// </summary>
    Task<bool> HasPublicTokenAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Issues a new restricted client token. Returns the plaintext token value.
    /// Any previously issued restricted token is replaced.
    /// </summary>
    Task<string> GenerateRestrictedTokenAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Issues or replaces the shared public token. Returns the plaintext value.
    /// </summary>
    Task<string> GeneratePublicTokenAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Revokes the active restricted token. Subsequent requests using that token
    /// are rejected immediately.
    /// </summary>
    Task RevokeRestrictedTokenAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Revokes the active public token. Subsequent requests using that token
    /// are rejected immediately.
    /// </summary>
    Task RevokePublicTokenAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Validates an incoming bearer token against the active credentials for
    /// the current access mode. Returns the token type if valid, null otherwise.
    /// Uses constant-time comparison.
    /// </summary>
    Task<McpTokenType?> ValidateTokenAsync(
        string token,
        McpAccessMode accessMode,
        CancellationToken cancellationToken);

    /// <summary>
    /// Returns non-sensitive metadata about current token state.
    /// </summary>
    Task<McpTokenStatus> GetStatusAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Returns the plaintext public token when one has been issued.
    /// Returns null when no public token exists.
    /// </summary>
    Task<string?> TryGetPublicTokenAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Returns the plaintext restricted token when one has been issued.
    /// Returns null when no restricted token exists.
    /// </summary>
    Task<string?> TryGetRestrictedTokenAsync(CancellationToken cancellationToken);
}

public enum McpTokenType
{
    Restricted,
    Public,
}

public sealed record McpTokenStatus(
    bool HasRestrictedToken,
    DateTimeOffset? RestrictedTokenIssuedAt,
    bool HasPublicToken,
    DateTimeOffset? PublicTokenIssuedAt);
