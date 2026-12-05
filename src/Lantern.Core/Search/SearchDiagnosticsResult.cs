namespace Lantern.Core.Search;

public sealed class SearchDiagnosticsResult
{
    public required string Query { get; init; }
    public required string Mode { get; init; }
    public double SemanticRatio { get; init; }
    public double RankingScoreThreshold { get; init; }
    public required string IndexName { get; init; }
    public required string EmbedderName { get; init; }
    public int RequestedLimit { get; init; }
    public long ProcessingTimeMs { get; init; }
    public required IReadOnlyList<SearchDiagnosticsHit> Hits { get; init; }
}

public sealed class SearchDiagnosticsHit
{
    public int Rank { get; init; }
    public required string ChunkId { get; init; }
    public required string DocumentId { get; init; }
    public required string DocumentTitle { get; init; }
    public string? SourcePath { get; init; }
    public string? ChunkContent { get; init; }
    public string? DisplayedSnippet { get; init; }
    public double? RankingScore { get; init; }
    public string? SectionTitle { get; init; }
    public int? PageNumber { get; init; }
    public int? SlideNumber { get; init; }
    public string? SheetName { get; init; }
    public int? StartLine { get; init; }
    public int? EndLine { get; init; }
    public bool Included { get; init; }
    public string? ExclusionReason { get; init; }
}
