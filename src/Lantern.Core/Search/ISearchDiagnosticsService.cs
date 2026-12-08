namespace Lantern.Core.Search;

public interface ISearchDiagnosticsService
{
    /// <summary>
    /// Runs a diagnostic search with optional parameter overrides.
    /// Returns raw per-chunk results including ranking scores and inclusion decisions.
    /// </summary>
    Task<SearchDiagnosticsResult> DiagnoseAsync(
        string query,
        SearchMode mode,
        double? semanticRatioOverride,
        double? rankingScoreThresholdOverride,
        int limit,
        CancellationToken cancellationToken = default);
}
