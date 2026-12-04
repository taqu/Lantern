using Lantern.Core.Deployment;
using Lantern.Infrastructure.Deployment;

namespace Lantern.IntegrationTests.Deployment;

public class DeploymentPathResolverTests : IDisposable
{
    private readonly string _tempRoot;

    public DeploymentPathResolverTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"LanternTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempRoot, recursive: true); } catch { }
    }

    // ── Portable default ──────────────────────────────────────────────────────

    [Fact]
    public void Resolve_NoConfig_ReturnsPortableMode()
    {
        var paths = DeploymentPathResolver.Resolve(_tempRoot);

        Assert.Equal(DeploymentMode.Portable, paths.Mode);
        Assert.Equal(_tempRoot, paths.InstallationRoot);
        Assert.Equal(_tempRoot, paths.StorageRoot);
    }

    [Fact]
    public void Resolve_NoConfig_AllPathsBeneathStorageRoot()
    {
        var paths = DeploymentPathResolver.Resolve(_tempRoot);

        Assert.StartsWith(_tempRoot, paths.ConfigurationDirectory);
        Assert.StartsWith(_tempRoot, paths.SecretsDirectory);
        Assert.StartsWith(_tempRoot, paths.DataProtectionDirectory);
        Assert.StartsWith(_tempRoot, paths.LanternDataDirectory);
        Assert.StartsWith(_tempRoot, paths.MeilisearchDataDirectory);
        Assert.StartsWith(_tempRoot, paths.LogsDirectory);
        Assert.StartsWith(_tempRoot, paths.BackupsDirectory);
    }

    [Fact]
    public void Resolve_NoConfig_DefaultSubdirectories()
    {
        var paths = DeploymentPathResolver.Resolve(_tempRoot);

        Assert.Equal(Path.Combine(_tempRoot, "config"), paths.ConfigurationDirectory);
        Assert.Equal(Path.Combine(_tempRoot, "secrets"), paths.SecretsDirectory);
        Assert.Equal(Path.Combine(_tempRoot, "secrets", "data-protection"), paths.DataProtectionDirectory);
        Assert.Equal(Path.Combine(_tempRoot, "data", "lantern"), paths.LanternDataDirectory);
        Assert.Equal(Path.Combine(_tempRoot, "data", "meilisearch"), paths.MeilisearchDataDirectory);
        Assert.Equal(Path.Combine(_tempRoot, "logs"), paths.LogsDirectory);
        Assert.Equal(Path.Combine(_tempRoot, "temp"), paths.TemporaryDirectory);
        Assert.Equal(Path.Combine(_tempRoot, "backups"), paths.BackupsDirectory);
        Assert.Equal(Path.Combine(_tempRoot, "runtime"), paths.RuntimeDirectory);
    }

    [Fact]
    public void Resolve_NoConfig_ConfigurationFileIsAppsettings()
    {
        var paths = DeploymentPathResolver.Resolve(_tempRoot);

        Assert.Equal(
            Path.Combine(_tempRoot, "config", "appsettings.json"),
            paths.ConfigurationFile);
    }

    [Fact]
    public void Resolve_NoConfig_DatabaseFileInLanternData()
    {
        var paths = DeploymentPathResolver.Resolve(_tempRoot);

        Assert.Equal(
            Path.Combine(_tempRoot, "data", "lantern", "lantern.db"),
            paths.DatabaseFile);
    }

    // ── Bootstrap config ──────────────────────────────────────────────────────

    [Fact]
    public void Resolve_BootstrapDefault_PortableMode()
    {
        WriteDeploymentJson(_tempRoot, """
            {
              "SchemaVersion": 1,
              "Deployment": {
                "Mode": "Portable",
                "StorageRoot": "."
              }
            }
            """);

        var paths = DeploymentPathResolver.Resolve(_tempRoot);

        Assert.Equal(DeploymentMode.Portable, paths.Mode);
        Assert.Equal(_tempRoot, paths.StorageRoot);
    }

    [Fact]
    public void Resolve_BootstrapAbsoluteStorageRoot_CustomMode()
    {
        string externalRoot = Path.Combine(_tempRoot, "external");
        WriteDeploymentJson(_tempRoot, $$"""
            {
              "SchemaVersion": 1,
              "Deployment": {
                "Mode": "Custom",
                "StorageRoot": "{{externalRoot.Replace("\\", "\\\\")}}"
              }
            }
            """);

        var paths = DeploymentPathResolver.Resolve(_tempRoot);

        Assert.Equal(DeploymentMode.Custom, paths.Mode);
        Assert.Equal(externalRoot, paths.StorageRoot);
        Assert.StartsWith(externalRoot, paths.LanternDataDirectory);
    }

    [Fact]
    public void Resolve_BootstrapRelativeStorageRoot_ResolvedFromInstallRoot()
    {
        WriteDeploymentJson(_tempRoot, """
            {
              "SchemaVersion": 1,
              "Deployment": {
                "Mode": "Custom",
                "StorageRoot": "storage"
              }
            }
            """);

        var paths = DeploymentPathResolver.Resolve(_tempRoot);

        Assert.Equal(Path.Combine(_tempRoot, "storage"), paths.StorageRoot);
    }

    [Fact]
    public void Resolve_BootstrapIndividualPathOverride_UsesOverride()
    {
        string meiliPath = Path.Combine(_tempRoot, "fast-ssd", "meili");
        WriteDeploymentJson(_tempRoot, $$"""
            {
              "SchemaVersion": 1,
              "Deployment": {
                "Mode": "Custom",
                "StorageRoot": ".",
                "Paths": {
                  "Meilisearch": "{{meiliPath.Replace("\\", "\\\\")}}"
                }
              }
            }
            """);

        var paths = DeploymentPathResolver.Resolve(_tempRoot);

        Assert.Equal(meiliPath, paths.MeilisearchDataDirectory);
        Assert.Equal(Path.Combine(_tempRoot, "data", "lantern"), paths.LanternDataDirectory);
    }

    [Fact]
    public void Resolve_BootstrapUnsupportedSchemaVersion_Throws()
    {
        WriteDeploymentJson(_tempRoot, """
            {
              "SchemaVersion": 99,
              "Deployment": { "Mode": "Portable" }
            }
            """);

        Assert.Throws<InvalidOperationException>(() => DeploymentPathResolver.Resolve(_tempRoot));
    }

    [Fact]
    public void Resolve_BootstrapMalformedJson_Throws()
    {
        string configDir = Path.Combine(_tempRoot, "config");
        Directory.CreateDirectory(configDir);
        File.WriteAllText(Path.Combine(configDir, "deployment.json"), "{ not valid json");

        Assert.Throws<InvalidOperationException>(() => DeploymentPathResolver.Resolve(_tempRoot));
    }

    // ── Path helpers ──────────────────────────────────────────────────────────

    [Fact]
    public void Resolve_PathsWithSpaces_ResolvedCorrectly()
    {
        string spaceRoot = Path.Combine(_tempRoot, "my lantern data");
        Directory.CreateDirectory(spaceRoot);

        var paths = DeploymentPathResolver.Resolve(spaceRoot);

        Assert.Equal(Path.Combine(spaceRoot, "config"), paths.ConfigurationDirectory);
        Assert.Equal(Path.Combine(spaceRoot, "data", "lantern"), paths.LanternDataDirectory);
    }

    // ── Helper ────────────────────────────────────────────────────────────────

    private static void WriteDeploymentJson(string installRoot, string json)
    {
        string dir = Path.Combine(installRoot, "config");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "deployment.json"), json);
    }
}
