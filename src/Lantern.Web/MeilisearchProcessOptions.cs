namespace Lantern.Web;

/// <summary>
/// Configuration for Lantern-managed Meilisearch process lifecycle.
/// When <see cref="Managed"/> is <c>false</c> (the default), Lantern connects to an
/// externally-managed Meilisearch instance and does not attempt to start one.
/// </summary>
public sealed class MeilisearchProcessOptions
{
    public const string SectionName = "MeilisearchProcess";

    /// <summary>Whether Lantern owns and manages the Meilisearch process.</summary>
    public bool Managed { get; set; } = false;

    /// <summary>
    /// Path to the Meilisearch executable. Relative paths are resolved from the
    /// application base directory (the directory containing Lantern.Web.exe / Lantern.Web).
    /// Production installations should use absolute paths written by 'Lantern.Web setup'.
    /// </summary>
    public string ExecutablePath { get; set; } = OperatingSystem.IsWindows()
        ? @"bin\meilisearch\meilisearch.exe"
        : "bin/meilisearch/meilisearch";

    /// <summary>Absolute path to the Meilisearch persistent data directory.</summary>
    public string DataDirectory { get; set; } = "";

    /// <summary>Loopback address Meilisearch binds to.</summary>
    public string BindAddress { get; set; } = "127.0.0.1";

    /// <summary>Port Meilisearch listens on. Must match the port in Meilisearch:Url.</summary>
    public int Port { get; set; } = 7700;

    /// <summary>
    /// Path to a file whose sole content is the Meilisearch master key.
    /// The key is kept out of command-line arguments in process listings via an
    /// environment variable instead of being passed directly to the process.
    /// </summary>
    public string MasterKeyFile { get; set; } = "";

    /// <summary>Deadline in seconds for each managed startup attempt, including health checks.</summary>
    public int StartupTimeoutSeconds { get; set; } = 60;

    /// <summary>Maximum retries during initial startup and the separate runtime restart budget.</summary>
    public int MaxRestartAttempts { get; set; } = 3;

    /// <summary>Seconds to wait between restart attempts.</summary>
    public int RestartDelaySeconds { get; set; } = 5;

    /// <summary>When true, failure to start Meilisearch prevents the application from starting.</summary>
    public bool FailOnStartupError { get; set; } = true;

    /// <summary>
    /// CIDR networks passed to Meilisearch's experimental IP allowlist
    /// (<c>MEILI_EXPERIMENTAL_ALLOWED_IP_NETWORKS</c>).  Defaults to loopback-only
    /// (<c>127.0.0.0/8</c>) so the REST embedder on 127.0.0.1 is reachable without
    /// disabling Meilisearch's SSRF protections globally.  Set to an empty string to
    /// omit the flag (required when connecting to an older Meilisearch that does not
    /// support it, though that version will also reject loopback REST embedders).
    /// </summary>
    public string AllowedIpNetworks { get; set; } = "127.0.0.0/8";
}
