using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Lantern.Core.Mcp;
using Lantern.Infrastructure.Secrets;
using Microsoft.Extensions.Logging;

namespace Lantern.Infrastructure.Mcp;

/// <summary>Manages Public and Restricted MCP client credentials in the Lantern secret store.</summary>
public sealed class McpTokenService(ISecretStore store, ILogger<McpTokenService> logger) : IMcpTokenService
{
    private static readonly JsonSerializerOptions MetadataJson = new(JsonSerializerDefaults.Web);
    private readonly SemaphoreSlim _gate = new(1);

    public Task<string> GenerateRestrictedTokenAsync(CancellationToken cancellationToken, bool replaceExisting = true) =>
        GenerateAsync(McpTokenType.Restricted, replaceExisting, cancellationToken);

    public Task<string> GeneratePublicTokenAsync(CancellationToken cancellationToken, bool replaceExisting = true) =>
        GenerateAsync(McpTokenType.Public, replaceExisting, cancellationToken);

    public Task RevokeRestrictedTokenAsync(CancellationToken cancellationToken) =>
        RevokeAsync(McpTokenType.Restricted, cancellationToken);

    public Task RevokePublicTokenAsync(CancellationToken cancellationToken) =>
        RevokeAsync(McpTokenType.Public, cancellationToken);

    public async Task<McpCredentialStatus> GetCredentialStatusAsync(McpTokenType type, CancellationToken cancellationToken) =>
        (await GetCredentialAsync(type, cancellationToken)).Status;

    public async Task<(McpCredentialStatus Status, string? Token)> GetCredentialAsync(
        McpTokenType type, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return await ReadCredentialAsync(type, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<string?> TryGetPublicTokenAsync(CancellationToken cancellationToken) =>
        (await GetCredentialAsync(McpTokenType.Public, cancellationToken)).Token;

    public async Task<string?> TryGetRestrictedTokenAsync(CancellationToken cancellationToken) =>
        (await GetCredentialAsync(McpTokenType.Restricted, cancellationToken)).Token;

    public async Task<McpTokenType?> ValidateTokenAsync(
        string token, McpAccessMode accessMode, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(token) || accessMode is not (McpAccessMode.Restricted or McpAccessMode.Public))
            return null;

        await _gate.WaitAsync(cancellationToken);
        try
        {
            (_, string? restricted) = await ReadCredentialAsync(McpTokenType.Restricted, cancellationToken);
            if (restricted is not null && Matches(token, restricted))
                return McpTokenType.Restricted;

            if (accessMode == McpAccessMode.Public)
            {
                (_, string? shared) = await ReadCredentialAsync(McpTokenType.Public, cancellationToken);
                if (shared is not null && Matches(token, shared))
                    return McpTokenType.Public;
            }

            return null;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<string> GenerateAsync(McpTokenType type, bool replaceExisting, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            (McpCredentialStatus current, _) = await ReadCredentialAsync(type, ct);
            if (!replaceExisting && current.State is not (McpCredentialState.NotGenerated or McpCredentialState.Revoked))
                throw new InvalidOperationException("The current credential requires regeneration.");

            var (secretKey, metadataKey, verifierKey) = Keys(type);
            string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
            string fingerprint = Fingerprint(token);

            // Make interrupted issuance detectable, even if the new secret was already written.
            await WriteMetadataAsync(metadataKey, new(current.IssuedAt, Pending: true), ct);
            await store.WriteAsync(secretKey, token, ct);
            if (verifierKey is not null)
                await store.WriteAsync(verifierKey, fingerprint, ct);
            await WriteMetadataAsync(metadataKey, new(DateTimeOffset.UtcNow, Fingerprint: fingerprint), ct);

            logger.LogInformation("{TokenType} MCP token issued.", type);
            return token;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            logger.LogWarning("Could not persist the {TokenType} MCP credential ({FailureType}).", type, ex.GetType().Name);
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task RevokeAsync(McpTokenType type, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            (McpCredentialStatus current, _) = await ReadCredentialAsync(type, ct);
            if (current.State == McpCredentialState.NotGenerated)
                return;

            var (secretKey, metadataKey, verifierKey) = Keys(type);
            // Persist revocation before cleanup so even a partially deleted credential is rejected.
            await WriteMetadataAsync(metadataKey, new(current.IssuedAt, current.RevokedAt ?? DateTimeOffset.UtcNow), ct);
            if (verifierKey is not null)
                await store.DeleteAsync(verifierKey, ct);
            await store.DeleteAsync(secretKey, ct);

            logger.LogInformation("{TokenType} MCP token revoked.", type);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            logger.LogWarning("Could not finish revoking the {TokenType} MCP credential ({FailureType}).", type, ex.GetType().Name);
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<(McpCredentialStatus Status, string? Token)> ReadCredentialAsync(McpTokenType type, CancellationToken ct)
    {
        var (secretKey, metadataKey, verifierKey) = Keys(type);
        CredentialMetadata? metadata = null;
        McpCredentialStatus Unavailable(McpCredentialIssue issue) =>
            new(McpCredentialState.Unavailable, metadata?.IssuedAt, Issue: issue);

        try
        {
            string? json = await store.TryReadAsync(metadataKey, ct);
            if (json is not null)
            {
                metadata = JsonSerializer.Deserialize<CredentialMetadata>(json, MetadataJson);
                if (metadata is null || (metadata.IssuedAt is null && metadata.RevokedAt is null && !metadata.Pending))
                    return (Unavailable(McpCredentialIssue.InconsistentData), null);
            }

            if (metadata?.RevokedAt is { } revokedAt)
                return (new(McpCredentialState.Revoked, metadata.IssuedAt, revokedAt), null);

            if (metadata?.Pending == true)
                return (Unavailable(McpCredentialIssue.IssuanceIncomplete), null);

            string? token = await store.TryReadAsync(secretKey, ct);
            string? verifier = verifierKey is null ? null : await store.TryReadAsync(verifierKey, ct);
            if (token is null && metadata is null && verifier is null)
                return (new(McpCredentialState.NotGenerated), null);

            if (string.IsNullOrWhiteSpace(token))
                return (Unavailable(McpCredentialIssue.MissingSecret), null);

            string fingerprint = Fingerprint(token);
            if ((verifierKey is not null && !Matches(fingerprint, verifier)) ||
                (metadata?.Fingerprint is { } recorded && !Matches(fingerprint, recorded)))
                return (Unavailable(McpCredentialIssue.InconsistentData), null);

            return (new(McpCredentialState.Active, metadata?.IssuedAt), token);
        }
        catch (CryptographicException)
        {
            return (Unavailable(McpCredentialIssue.DecryptionFailed), null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (Unavailable(McpCredentialIssue.StorageFailed), null);
        }
        catch (Exception ex) when (ex is JsonException or DecoderFallbackException)
        {
            return (Unavailable(McpCredentialIssue.InconsistentData), null);
        }
    }

    private Task WriteMetadataAsync(string key, CredentialMetadata metadata, CancellationToken ct) =>
        store.WriteAsync(key, JsonSerializer.Serialize(metadata, MetadataJson), ct);

    private static (string Token, string Metadata, string? Verifier) Keys(McpTokenType type) => type switch
    {
        McpTokenType.Restricted => ("mcp-restricted-token", "mcp-restricted-token-meta", "mcp-restricted-token-verifier"),
        McpTokenType.Public => ("mcp-public-token", "mcp-public-token-meta", null),
        _ => throw new ArgumentOutOfRangeException(nameof(type))
    };

    private static string Fingerprint(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    private static bool Matches(string candidate, string? stored) =>
        stored is not null && CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(candidate), Encoding.UTF8.GetBytes(stored));

    private sealed record CredentialMetadata(
        DateTimeOffset? IssuedAt, DateTimeOffset? RevokedAt = null, bool Pending = false, string? Fingerprint = null);
}
