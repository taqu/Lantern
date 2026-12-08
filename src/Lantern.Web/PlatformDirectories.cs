using Lantern.Core.Deployment;
using Lantern.Infrastructure.Deployment;

namespace Lantern.Web;

/// <summary>
/// Effective deployment paths for Lantern, resolved once at startup.
///
/// Portable (default): paths are beneath the installation root.
/// Legacy: paths use the previous platform-specific convention
///         (%ProgramData%\Lantern on Windows, /var/lib/lantern on Linux).
/// Custom: storage root or individual paths are explicitly configured
///         via config/deployment.json.
/// </summary>
public static class PlatformDirectories
{
    private static readonly ResolvedDeploymentPaths _paths = DeploymentPathResolver.Current;

    /// <summary>Fully resolved deployment paths for the current installation.</summary>
    public static ResolvedDeploymentPaths Resolved => _paths;

    /// <summary>
    /// Production configuration file (appsettings.json).
    ///   Portable  : &lt;install-root&gt;/config/appsettings.json
    ///   Legacy    : %ProgramData%\Lantern\config\appsettings.json  (Windows)
    ///               /etc/lantern/appsettings.json  (Linux)
    /// </summary>
    public static string ProductionConfigFile => _paths.ConfigurationFile;

    /// <summary>
    /// Default persistent storage root.
    ///   Portable  : &lt;install-root&gt;
    ///   Legacy    : %ProgramData%\Lantern  (Windows)
    ///               /var/lib/lantern  (Linux)
    /// </summary>
    public static string DefaultDataRoot => _paths.StorageRoot;

    /// <summary>
    /// Default secrets directory for protected credentials.
    ///   Portable  : &lt;install-root&gt;/secrets
    ///   Legacy    : %ProgramData%\Lantern\secrets  (Windows)
    ///               /etc/lantern/secrets  (Linux)
    /// </summary>
    public static string DefaultSecretsDir => _paths.SecretsDirectory;
}
