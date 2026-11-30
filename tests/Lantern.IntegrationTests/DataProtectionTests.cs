using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Lantern.IntegrationTests;

/// <summary>
/// Verifies that ASP.NET Core Data Protection is configured correctly in Lantern:
/// keys are stored to the filesystem, persist across host restarts, and operate
/// independently of Meilisearch credential files.
/// </summary>
[Trait("Category", "Component")]
public sealed class DataProtectionTests : IDisposable
{
    private readonly string _dir =
        Path.Combine(Path.GetTempPath(), "lantern-dp-test-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void DataProtection_ConfiguresPlatformKeyEncryption()
    {
        using OfflineLanternHost factory = new(_dir, usePlatformKeyProtection: true);
        IXmlEncryptor? encryptor = factory.Services.GetRequiredService<IOptions<KeyManagementOptions>>().Value.XmlEncryptor;
        if (OperatingSystem.IsWindows())
            Assert.IsType<DpapiXmlEncryptor>(encryptor);
        else
            Assert.Null(encryptor);
    }

    [Fact]
    public void DataProtection_ProtectAndUnprotect_RoundTrip()
    {
        using OfflineLanternHost factory = new OfflineLanternHost(_dir);
        IDataProtector dp = factory.Services
            .GetRequiredService<IDataProtectionProvider>()
            .CreateProtector("Lantern.Test.Credential");

        const string plaintext = "test-meilisearch-api-key";
        string ciphertext = dp.Protect(plaintext);

        Assert.NotEqual(plaintext, ciphertext);
        Assert.Equal(plaintext, dp.Unprotect(ciphertext));
    }

    [Fact]
    public void DataProtection_PersistedKey_SurvivesHostRestart()
    {
        // Encrypt with the first host instance.
        string ciphertext;
        using (OfflineLanternHost factory = new OfflineLanternHost(_dir))
        {
            ciphertext = factory.Services
                .GetRequiredService<IDataProtectionProvider>()
                .CreateProtector("Lantern.Test.Credential")
                .Protect("persisted-secret");
        }

        // Start a second host pointing at the same key directory — must decrypt.
        using (OfflineLanternHost factory = new OfflineLanternHost(_dir))
        {
            string recovered = factory.Services
                .GetRequiredService<IDataProtectionProvider>()
                .CreateProtector("Lantern.Test.Credential")
                .Unprotect(ciphertext);
            Assert.Equal("persisted-secret", recovered);
        }
    }

    [Fact]
    public void DataProtection_PurposeIsolation_PreventsCrossRead()
    {
        using OfflineLanternHost factory = new OfflineLanternHost(_dir);
        IDataProtectionProvider provider = factory.Services
            .GetRequiredService<IDataProtectionProvider>();

        string ciphertext = provider.CreateProtector("Lantern.Purpose.A").Protect("secret");
        Assert.Throws<System.Security.Cryptography.CryptographicException>(() =>
            provider.CreateProtector("Lantern.Purpose.B").Unprotect(ciphertext));
    }

    [Fact]
    public void DataProtection_KeyRingDirectory_ContainsXmlKeyFiles()
    {
        using OfflineLanternHost factory = new OfflineLanternHost(_dir);
        // Force key material to be written by using the protector.
        factory.Services
            .GetRequiredService<IDataProtectionProvider>()
            .CreateProtector("Lantern.Test.Init")
            .Protect("warmup");

        string keyDir = Path.Combine(_dir, "keys");
        Assert.True(Directory.Exists(keyDir), "Data Protection key directory was not created.");
        Assert.NotEmpty(Directory.GetFiles(keyDir, "key-*.xml"));
    }

    [Fact]
    public void DataProtection_KeyRingXmlContent_IsNotAMeilisearchApiKey()
    {
        // Persisted key-ring documents use the Data Protection XML format.
        using OfflineLanternHost factory = new OfflineLanternHost(_dir);
        factory.Services
            .GetRequiredService<IDataProtectionProvider>()
            .CreateProtector("Lantern.Test.Init")
            .Protect("warmup");

        string keyDir = Path.Combine(_dir, "keys");
        string xmlFile = Directory.GetFiles(keyDir, "key-*.xml").First();
        string content = File.ReadAllText(xmlFile).Trim();

        // Key-ring files are XML documents containing AES/HMAC descriptors.
        Assert.StartsWith("<?xml", content, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("<key ", content);

        // A valid Meilisearch API key is a plain printable token, not multi-line XML.
        Assert.False(
            System.Text.RegularExpressions.Regex.IsMatch(content, @"^[\w\-]{16,}$"),
            "Data Protection key-ring XML must not resemble a valid Meilisearch API key token.");
    }

    public void Dispose()
    {
        OfflineLanternHost.ClearDatabasePool(_dir);
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, true);
    }
}
