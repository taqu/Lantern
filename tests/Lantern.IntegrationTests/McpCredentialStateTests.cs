using System.Security.Cryptography;
using System.Text;
using Lantern.Core.Mcp;
using Lantern.Infrastructure.Mcp;
using Lantern.Infrastructure.Secrets;
using Microsoft.Extensions.Logging.Abstractions;

namespace Lantern.IntegrationTests;

[Trait("Category", "Component")]
public sealed class McpCredentialStateTests
{
    [Theory]
    [InlineData(McpTokenType.Public)]
    [InlineData(McpTokenType.Restricted)]
    public async Task LifecyclePersistsAcrossServiceRestart(McpTokenType type)
    {
        var store = new TestStore();
        McpTokenService service = Open(store);
        Assert.Equal(new McpCredentialStatus(McpCredentialState.NotGenerated), await service.GetCredentialStatusAsync(type, default));

        DateTimeOffset before = DateTimeOffset.UtcNow;
        string token = await GenerateAsync(service, type);
        service = Open(store);
        var (active, stored) = await service.GetCredentialAsync(type, default);
        Assert.Equal(McpCredentialState.Active, active.State);
        Assert.InRange(Assert.IsType<DateTimeOffset>(active.IssuedAt), before, DateTimeOffset.UtcNow);
        Assert.True(stored == token);
        Assert.Equal(type, await service.ValidateTokenAsync(token, McpAccessMode.Public, default));
        Assert.Null(await service.ValidateTokenAsync(token, McpAccessMode.Disabled, default));
        Assert.Equal(type == McpTokenType.Restricted ? type : (McpTokenType?)null,
            await service.ValidateTokenAsync(token, McpAccessMode.Restricted, default));

        string replacement = await GenerateAsync(service, type);
        McpCredentialStatus rotated = await service.GetCredentialStatusAsync(type, default);
        Assert.True(replacement != token);
        Assert.True(rotated.IssuedAt >= active.IssuedAt);
        Assert.Null(await service.ValidateTokenAsync(token, McpAccessMode.Public, default));

        await RevokeAsync(service, type);
        service = Open(store);
        var (revoked, value) = await service.GetCredentialAsync(type, default);
        Assert.Equal(McpCredentialState.Revoked, revoked.State);
        Assert.Equal(rotated.IssuedAt, revoked.IssuedAt);
        Assert.InRange(Assert.IsType<DateTimeOffset>(revoked.RevokedAt), rotated.IssuedAt!.Value, DateTimeOffset.UtcNow);
        Assert.Null(value);
        Assert.Null(await service.ValidateTokenAsync(replacement, McpAccessMode.Public, default));
    }

    [Theory]
    [InlineData(McpTokenType.Public)]
    [InlineData(McpTokenType.Restricted)]
    public async Task MissingUnreadableAndMismatchedSecretsAreUnavailable(McpTokenType type)
    {
        var store = new TestStore();
        McpTokenService service = Open(store);
        string token = await GenerateAsync(service, type);
        DateTimeOffset? issued = (await service.GetCredentialStatusAsync(type, default)).IssuedAt;
        string key = SecretKey(type);
        store.ReadFailure = name => name == key ? new CryptographicException("Synthetic decryption error.") : null;
        await AssertProblemAsync(McpCredentialIssue.DecryptionFailed);
        store.ReadFailure = name => name == key ? new IOException("Synthetic I/O error.") : null;
        await AssertProblemAsync(McpCredentialIssue.StorageFailed);
        store.ReadFailure = null;
        store.Values[key] = new string('c', 64);
        await AssertProblemAsync(McpCredentialIssue.InconsistentData);
        store.Values.Remove(key);
        await AssertProblemAsync(McpCredentialIssue.MissingSecret);

        async Task AssertProblemAsync(McpCredentialIssue issue)
        {
            var (status, value) = await service.GetCredentialAsync(type, default);
            Assert.Equal(new McpCredentialStatus(McpCredentialState.Unavailable, issued, Issue: issue), status);
            Assert.Null(value);
            Assert.Null(await service.ValidateTokenAsync(token, McpAccessMode.Public, default));
        }
    }

    [Theory]
    [InlineData(McpTokenType.Public, false)]
    [InlineData(McpTokenType.Public, true)]
    [InlineData(McpTokenType.Restricted, false)]
    [InlineData(McpTokenType.Restricted, true)]
    public async Task FailedSecretOrMetadataWriteCannotPublishAnActiveCredential(McpTokenType type, bool failFinalMetadata)
    {
        var store = new TestStore();
        string key = SecretKey(type);
        int metadataWrites = 0;
        store.FailWrite = name => failFinalMetadata ? name == key + "-meta" && ++metadataWrites == 2 : name == key;
        await Assert.ThrowsAsync<IOException>(() => GenerateAsync(Open(store), type));

        var service = Open(store);
        var (status, value) = await service.GetCredentialAsync(type, default);
        Assert.Equal(new McpCredentialStatus(McpCredentialState.Unavailable, Issue: McpCredentialIssue.IssuanceIncomplete), status);
        Assert.Null(value);
        if (store.Values.TryGetValue(key, out string? partial))
            Assert.Null(await service.ValidateTokenAsync(partial, McpAccessMode.Public, default));

        store.FailWrite = null;
        await GenerateAsync(service, type);
        Assert.Equal(McpCredentialState.Active, (await service.GetCredentialStatusAsync(type, default)).State);
    }

    [Theory]
    [InlineData(McpTokenType.Public)]
    [InlineData(McpTokenType.Restricted)]
    public async Task FailedRevocationCleanupCannotReactivateTheToken(McpTokenType type)
    {
        var store = new TestStore();
        McpTokenService service = Open(store);
        string token = await GenerateAsync(service, type);
        store.FailDelete = name => name == SecretKey(type);
        await Assert.ThrowsAsync<IOException>(() => RevokeAsync(service, type));

        Assert.True(store.Values.ContainsKey(SecretKey(type)));
        service = Open(store);
        Assert.Equal(McpCredentialState.Revoked, (await service.GetCredentialStatusAsync(type, default)).State);
        Assert.Null(await service.ValidateTokenAsync(token, McpAccessMode.Public, default));
    }

    [Theory]
    [InlineData(McpTokenType.Public)]
    [InlineData(McpTokenType.Restricted)]
    public async Task ExistingCredentialWithoutFingerprintOrMetadataRemainsAvailable(McpTokenType type)
    {
        var store = new TestStore();
        string token = new('b', 64);
        store.Values[SecretKey(type)] = token;
        if (type == McpTokenType.Restricted)
            store.Values["mcp-restricted-token-verifier"] = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

        McpTokenService service = Open(store);
        Assert.Equal(new McpCredentialStatus(McpCredentialState.Active), await service.GetCredentialStatusAsync(type, default));
        var issued = DateTimeOffset.Parse("2025-07-01T12:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        store.Values[SecretKey(type) + "-meta"] = $$"""{"issuedAt":"{{issued:O}}"}""";
        Assert.Equal(new McpCredentialStatus(McpCredentialState.Active, issued), await service.GetCredentialStatusAsync(type, default));
    }

    [Fact]
    public async Task ConcurrentInitialGenerationCannotReplaceTheCredential()
    {
        var store = new TestStore();
        McpTokenService service = Open(store);
        async Task<string?> GenerateOnceAsync()
        {
            try { return await service.GeneratePublicTokenAsync(default, replaceExisting: false); }
            catch (InvalidOperationException) { return null; }
        }

        var results = await Task.WhenAll(GenerateOnceAsync(), GenerateOnceAsync());
        Assert.True(Assert.Single(results, token => token is not null) == await service.TryGetPublicTokenAsync(default));
    }

    private static string SecretKey(McpTokenType type) => $"mcp-{type.ToString().ToLowerInvariant()}-token";

    private static McpTokenService Open(TestStore store) => new(store, NullLogger<McpTokenService>.Instance);

    private static Task<string> GenerateAsync(IMcpTokenService service, McpTokenType type) =>
        type == McpTokenType.Public ? service.GeneratePublicTokenAsync(default) : service.GenerateRestrictedTokenAsync(default);

    private static Task RevokeAsync(IMcpTokenService service, McpTokenType type) =>
        type == McpTokenType.Public ? service.RevokePublicTokenAsync(default) : service.RevokeRestrictedTokenAsync(default);

    private sealed class TestStore : ISecretStore
    {
        public Dictionary<string, string> Values { get; } = new();
        public Func<string, Exception?>? ReadFailure { get; set; }
        public Func<string, bool>? FailWrite { get; set; }
        public Func<string, bool>? FailDelete { get; set; }

        public Task<string?> TryReadAsync(string name, CancellationToken cancellationToken)
        {
            if (ReadFailure?.Invoke(name) is { } failure) throw failure;
            return Task.FromResult(Values.GetValueOrDefault(name));
        }

        public async Task WriteAsync(string name, string value, CancellationToken cancellationToken)
        {
            await Task.Yield();
            if (FailWrite?.Invoke(name) == true) throw new IOException("Synthetic write error.");
            Values[name] = value;
        }

        public Task DeleteAsync(string name, CancellationToken cancellationToken)
        {
            if (FailDelete?.Invoke(name) == true) throw new IOException("Synthetic cleanup error.");
            Values.Remove(name);
            return Task.CompletedTask;
        }
    }
}
