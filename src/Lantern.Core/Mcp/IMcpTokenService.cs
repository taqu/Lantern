namespace Lantern.Core.Mcp;

/// <summary>
/// Manages the Lantern MCP client token lifecycle.
/// Client tokens are independent bearer credentials issued by Lantern.
/// They are never usable as Meilisearch REST API credentials.
/// </summary>
public interface IMcpTokenService
{
    /// <summary>
    /// Issues a new restricted client token. Returns the plaintext token value.
    /// Any previously issued restricted token is replaced.
    /// </summary>
    Task<string> GenerateRestrictedTokenAsync(CancellationToken cancellationToken, bool replaceExisting = true);

    /// <summary>
    /// Issues or replaces the shared public token. Returns the plaintext value.
    /// </summary>
    Task<string> GeneratePublicTokenAsync(CancellationToken cancellationToken, bool replaceExisting = true);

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
    Task<McpCredentialStatus> GetCredentialStatusAsync(McpTokenType type, CancellationToken cancellationToken);

    /// <summary>
    /// Reads a credential and its status together. Only active credentials include a token.
    /// </summary>
    Task<(McpCredentialStatus Status, string? Token)> GetCredentialAsync(
        McpTokenType type, CancellationToken cancellationToken);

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

public enum McpCredentialState
{
    NotGenerated,
    Active,
    Revoked,
    Unavailable,
}

public enum McpCredentialIssue
{
    MissingSecret,
    DecryptionFailed,
    StorageFailed,
    InconsistentData,
    IssuanceIncomplete,
}

public sealed record McpCredentialStatus(
    McpCredentialState State,
    DateTimeOffset? IssuedAt = null,
    DateTimeOffset? RevokedAt = null,
    McpCredentialIssue? Issue = null);
