namespace Lantern.Core.Deployment;

public sealed record ResolvedDeploymentPaths(
    string InstallationRoot,
    string StorageRoot,
    string BootstrapConfigurationFile,
    string ConfigurationDirectory,
    string SecretsDirectory,
    string DataProtectionDirectory,
    string LanternDataDirectory,
    string MeilisearchDataDirectory,
    string ModelsDirectory,
    string LogsDirectory,
    string TemporaryDirectory,
    string BackupsDirectory,
    string RuntimeDirectory,
    DeploymentMode Mode)
{
    public string ConfigurationFile => Path.Combine(ConfigurationDirectory, "appsettings.json");
    public string DatabaseFile => Path.Combine(LanternDataDirectory, "lantern.db");
}
