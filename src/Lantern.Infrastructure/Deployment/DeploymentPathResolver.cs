using System.Text.Json;
using Lantern.Core.Deployment;

namespace Lantern.Infrastructure.Deployment;

/// <summary>
/// Resolves effective deployment paths once at startup.
///
/// Resolution precedence:
///   1. LANTERN_STORAGE_ROOT environment variable (storage root only).
///   2. config/deployment.json bootstrap configuration (installation-root relative).
///   3. Legacy platform-specific paths (%ProgramData%\Lantern or /etc/lantern) if they exist.
///   4. Portable default: installation root is the storage root.
/// </summary>
public static class DeploymentPathResolver
{
    private static readonly Lazy<ResolvedDeploymentPaths> _cached = new(Resolve);

    public static ResolvedDeploymentPaths Current => _cached.Value;

    public static ResolvedDeploymentPaths Resolve() => Resolve(installationRootOverride: null);

    public static ResolvedDeploymentPaths Resolve(string? installationRootOverride)
    {
        bool usingDefault = installationRootOverride == null;
        string installRoot = installationRootOverride != null
            ? Path.GetFullPath(installationRootOverride)
            : ResolveInstallationRoot();

        string bootstrapFile = Path.Combine(installRoot, "config", "deployment.json");
        string? envStorageRoot = Environment.GetEnvironmentVariable("LANTERN_STORAGE_ROOT");

        if (File.Exists(bootstrapFile))
        {
            try
            {
                return BuildFromBootstrap(installRoot, bootstrapFile, envStorageRoot);
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                throw new InvalidOperationException(
                    $"The deployment configuration at '{bootstrapFile}' could not be read: {ex.Message}", ex);
            }
        }

        // Legacy detection: only when using the actual runtime install root (not an explicit override),
        // not in dev/test environments, and no env var override.
        if (usingDefault && envStorageRoot == null && !IsNonProductionEnvironment() && IsLegacyInstallation(installRoot))
            return BuildLegacyPaths(installRoot, bootstrapFile);

        string storageRoot = envStorageRoot != null
            ? Path.GetFullPath(envStorageRoot)
            : installRoot;

        return BuildPortablePaths(installRoot, storageRoot, bootstrapFile, DeploymentMode.Portable);
    }

    private static string ResolveInstallationRoot()
    {
        string appBase = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        return string.Equals(Path.GetFileName(appBase), "app", StringComparison.OrdinalIgnoreCase)
            ? Path.GetDirectoryName(appBase)!
            : appBase;
    }

    private static bool IsNonProductionEnvironment()
    {
        string env = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "";
        return string.Equals(env, "Development", StringComparison.OrdinalIgnoreCase)
            || string.Equals(env, "Testing", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsLegacyInstallation(string installRoot)
    {
        // A portable installation has already been initialized if its config exists
        string portableConfig = Path.Combine(installRoot, "config", "appsettings.json");
        if (File.Exists(portableConfig)) return false;

        return OperatingSystem.IsWindows()
            ? File.Exists(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "Lantern", "config", "appsettings.json"))
            : File.Exists("/etc/lantern/appsettings.json");
    }

    private static ResolvedDeploymentPaths BuildFromBootstrap(
        string installRoot, string bootstrapFile, string? envStorageRoot)
    {
        using var stream = File.OpenRead(bootstrapFile);
        using var doc = JsonDocument.Parse(stream, new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip
        });

        JsonElement root = doc.RootElement;
        int schemaVersion = root.TryGetProperty("SchemaVersion", out var ver) ? ver.GetInt32() : 1;
        if (schemaVersion != 1)
            throw new InvalidOperationException(
                $"Unsupported deployment configuration schema version {schemaVersion}. Expected 1.");

        root.TryGetProperty("Deployment", out JsonElement deployment);

        string modeStr = deployment.ValueKind == JsonValueKind.Object
            && deployment.TryGetProperty("Mode", out var m)
            ? m.GetString() ?? "Portable"
            : "Portable";
        DeploymentMode mode = Enum.TryParse(modeStr, ignoreCase: true, out DeploymentMode parsedMode)
            ? parsedMode : DeploymentMode.Custom;

        string configuredStorageRoot = deployment.ValueKind == JsonValueKind.Object
            && deployment.TryGetProperty("StorageRoot", out var sr)
            ? sr.GetString() ?? "."
            : ".";

        string storageRoot = envStorageRoot != null
            ? Path.GetFullPath(envStorageRoot)
            : ResolveRelative(configuredStorageRoot, installRoot);

        JsonElement paths = default;
        if (deployment.ValueKind == JsonValueKind.Object)
            deployment.TryGetProperty("Paths", out paths);

        string GetPath(string key, string defaultRelative) =>
            paths.ValueKind == JsonValueKind.Object
            && paths.TryGetProperty(key, out var p)
            && !string.IsNullOrWhiteSpace(p.GetString())
                ? ResolveRelative(p.GetString()!, storageRoot)
                : Path.Combine(storageRoot, defaultRelative);

        return new ResolvedDeploymentPaths(
            InstallationRoot: installRoot,
            StorageRoot: storageRoot,
            BootstrapConfigurationFile: bootstrapFile,
            ConfigurationDirectory: GetPath("Configuration", "config"),
            SecretsDirectory: GetPath("Secrets", "secrets"),
            DataProtectionDirectory: GetPath("DataProtection", Path.Combine("secrets", "data-protection")),
            LanternDataDirectory: GetPath("LanternDatabase", Path.Combine("data", "lantern")),
            MeilisearchDataDirectory: GetPath("Meilisearch", Path.Combine("data", "meilisearch")),
            ModelsDirectory: GetPath("Models", "models"),
            LogsDirectory: GetPath("Logs", "logs"),
            TemporaryDirectory: GetPath("Temp", "temp"),
            BackupsDirectory: GetPath("Backups", "backups"),
            RuntimeDirectory: GetPath("Runtime", "runtime"),
            Mode: mode);
    }

    private static ResolvedDeploymentPaths BuildPortablePaths(
        string installRoot, string storageRoot, string bootstrapFile, DeploymentMode mode)
    {
        return new ResolvedDeploymentPaths(
            InstallationRoot: installRoot,
            StorageRoot: storageRoot,
            BootstrapConfigurationFile: bootstrapFile,
            ConfigurationDirectory: Path.Combine(storageRoot, "config"),
            SecretsDirectory: Path.Combine(storageRoot, "secrets"),
            DataProtectionDirectory: Path.Combine(storageRoot, "secrets", "data-protection"),
            LanternDataDirectory: Path.Combine(storageRoot, "data", "lantern"),
            MeilisearchDataDirectory: Path.Combine(storageRoot, "data", "meilisearch"),
            ModelsDirectory: Path.Combine(storageRoot, "models"),
            LogsDirectory: Path.Combine(storageRoot, "logs"),
            TemporaryDirectory: Path.Combine(storageRoot, "temp"),
            BackupsDirectory: Path.Combine(storageRoot, "backups"),
            RuntimeDirectory: Path.Combine(storageRoot, "runtime"),
            Mode: mode);
    }

    private static ResolvedDeploymentPaths BuildLegacyPaths(string installRoot, string bootstrapFile)
    {
        string dataRoot = OperatingSystem.IsWindows()
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Lantern")
            : "/var/lib/lantern";
        string configDir = OperatingSystem.IsWindows()
            ? Path.Combine(dataRoot, "config")
            : "/etc/lantern";
        string secretsDir = OperatingSystem.IsWindows()
            ? Path.Combine(dataRoot, "secrets")
            : "/etc/lantern/secrets";

        return new ResolvedDeploymentPaths(
            InstallationRoot: installRoot,
            StorageRoot: dataRoot,
            BootstrapConfigurationFile: bootstrapFile,
            ConfigurationDirectory: configDir,
            SecretsDirectory: secretsDir,
            DataProtectionDirectory: Path.Combine(dataRoot, "keys"),
            LanternDataDirectory: Path.Combine(dataRoot, "database"),
            MeilisearchDataDirectory: Path.Combine(dataRoot, "meilisearch"),
            ModelsDirectory: Path.Combine(installRoot, "models"),
            LogsDirectory: Path.Combine(dataRoot, "logs"),
            TemporaryDirectory: Path.GetTempPath(),
            BackupsDirectory: Path.Combine(dataRoot, "backups"),
            RuntimeDirectory: Path.Combine(dataRoot, "runtime"),
            Mode: DeploymentMode.Legacy);
    }

    private static string ResolveRelative(string path, string basePath) =>
        Path.IsPathFullyQualified(path) ? path : Path.GetFullPath(path, basePath);
}
