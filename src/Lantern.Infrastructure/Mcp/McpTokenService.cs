using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Lantern.Core.Mcp;
using Lantern.Infrastructure.Secrets;
using Microsoft.Extensions.Logging;

namespace Lantern.Infrastructure.Mcp;

/// <summary>
/// Manages Lantern MCP client token lifecycle via ISecretStore.
///
/// Both restricted and public tokens are stored as plaintext (the secret store
/// uses platform encryption) so they can be retrieved by administrators at any
/// time. A SHA-256 verifier is stored alongside each token for constant-time
/// validation without reading the plaintext on every request.
///
/// Token format: 32 random bytes encoded as lowercase hex (64 chars, 256 bits).
/// </summary>
public sealed class McpTokenService : IMcpTokenService
{
    private const string RestrictedTokenKey = "mcp-restricted-token";
    private const string RestrictedVerifierKey = "mcp-restricted-token-verifier";
    private const string RestrictedMetaKey = "mcp-restricted-token-meta";
    private const string PublicTokenKey = "mcp-public-token";
    private const string PublicMetaKey = "mcp-public-token-meta";

    private readonly ISecretStore _store;
    private readonly ILogger<McpTokenService> _logger;

    public McpTokenService(ISecretStore store, ILogger<McpTokenService> logger)
    {
        _store = store;
        _logger = logger;
    }

    public async Task<bool> HasRestrictedTokenAsync(CancellationToken ct) =>
        !string.IsNullOrEmpty(await _store.TryReadAsync(RestrictedVerifierKey, ct));

    public async Task<bool> HasPublicTokenAsync(CancellationToken ct) =>
        !string.IsNullOrEmpty(await _store.TryReadAsync(PublicTokenKey, ct));

    public async Task<string> GenerateRestrictedTokenAsync(CancellationToken ct)
    {
        string token = GenerateToken();
        string verifier = ComputeVerifier(token);
        await _store.WriteAsync(RestrictedTokenKey, token, ct);
        await _store.WriteAsync(RestrictedVerifierKey, verifier, ct);
        await _store.WriteAsync(RestrictedMetaKey, BuildMeta(), ct);
        _logger.LogInformation("Restricted MCP token issued.");
        return token;
    }

    public async Task<string> GeneratePublicTokenAsync(CancellationToken ct)
    {
        string token = GenerateToken();
        await _store.WriteAsync(PublicTokenKey, token, ct);
        await _store.WriteAsync(PublicMetaKey, BuildMeta(), ct);
        _logger.LogInformation("Public MCP token issued.");
        return token;
    }

    public async Task RevokeRestrictedTokenAsync(CancellationToken ct)
    {
        await _store.DeleteAsync(RestrictedTokenKey, ct);
        await _store.DeleteAsync(RestrictedVerifierKey, ct);
        await _store.DeleteAsync(RestrictedMetaKey, ct);
        _logger.LogInformation("Restricted MCP token revoked.");
    }

    public async Task RevokePublicTokenAsync(CancellationToken ct)
    {
        await _store.DeleteAsync(PublicTokenKey, ct);
        await _store.DeleteAsync(PublicMetaKey, ct);
        _logger.LogInformation("Public MCP token revoked.");
    }

    public async Task<McpTokenType?> ValidateTokenAsync(
        string token,
        McpAccessMode accessMode,
        CancellationToken ct)
    {
        if (string.IsNullOrEmpty(token)) return null;

        if (accessMode == McpAccessMode.Restricted || accessMode == McpAccessMode.Public)
        {
            // Always check restricted token (available in both modes).
            string? storedVerifier = await _store.TryReadAsync(RestrictedVerifierKey, ct);
            if (!string.IsNullOrEmpty(storedVerifier))
            {
                string candidate = ComputeVerifier(token);
                if (CryptographicOperations.FixedTimeEquals(
                        Encoding.UTF8.GetBytes(candidate),
                        Encoding.UTF8.GetBytes(storedVerifier)))
                    return McpTokenType.Restricted;
            }
        }

        if (accessMode == McpAccessMode.Public)
        {
            string? publicToken = await _store.TryReadAsync(PublicTokenKey, ct);
            if (!string.IsNullOrEmpty(publicToken))
            {
                byte[] tokenBytes = Encoding.UTF8.GetBytes(token);
                byte[] storedBytes = Encoding.UTF8.GetBytes(publicToken);
                // Pad to equal length before constant-time compare.
                if (tokenBytes.Length == storedBytes.Length &&
                    CryptographicOperations.FixedTimeEquals(tokenBytes, storedBytes))
                    return McpTokenType.Public;
            }
        }

        return null;
    }

    public async Task<McpTokenStatus> GetStatusAsync(CancellationToken ct)
    {
        string? restrictedMeta = await _store.TryReadAsync(RestrictedMetaKey, ct);
        string? publicMeta = await _store.TryReadAsync(PublicMetaKey, ct);
        bool hasRestricted = !string.IsNullOrEmpty(
            await _store.TryReadAsync(RestrictedVerifierKey, ct));
        bool hasPublic = !string.IsNullOrEmpty(
            await _store.TryReadAsync(PublicTokenKey, ct));

        return new McpTokenStatus(
            HasRestrictedToken: hasRestricted,
            RestrictedTokenIssuedAt: ParseMeta(restrictedMeta),
            HasPublicToken: hasPublic,
            PublicTokenIssuedAt: ParseMeta(publicMeta));
    }

    /// <summary>Returns the plaintext public token, or null if none exists.</summary>
    public async Task<string?> TryGetPublicTokenAsync(CancellationToken ct) =>
        await _store.TryReadAsync(PublicTokenKey, ct);

    /// <summary>Returns the plaintext restricted token, or null if none exists.</summary>
    public async Task<string?> TryGetRestrictedTokenAsync(CancellationToken ct) =>
        await _store.TryReadAsync(RestrictedTokenKey, ct);

    // ── Private helpers ───────────────────────────────────────────────────────

    private static string GenerateToken()
    {
        byte[] bytes = new byte[32];
        RandomNumberGenerator.Fill(bytes);
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static string ComputeVerifier(string token)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string BuildMeta() =>
        JsonSerializer.Serialize(new { issuedAt = DateTimeOffset.UtcNow });

    private static DateTimeOffset? ParseMeta(string? json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("issuedAt", out JsonElement el)
                && el.TryGetDateTimeOffset(out DateTimeOffset dt))
                return dt;
        }
        catch { /* stale or corrupted metadata — ignore */ }
        return null;
    }
}
