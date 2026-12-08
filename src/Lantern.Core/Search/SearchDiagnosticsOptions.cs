namespace Lantern.Core.Search;

/// <summary>
/// Controls the developer-facing search diagnostics endpoint.
/// Disabled by default; must be explicitly enabled in configuration.
/// </summary>
public sealed class SearchDiagnosticsOptions
{
    public const string SectionName = "SearchDiagnostics";

    /// <summary>
    /// When false (default), the diagnostics endpoint returns 404.
    /// Enable only in development or trusted administrative environments.
    /// </summary>
    public bool Enabled { get; set; } = false;
}
