namespace Lantern.Core.Search;

public sealed class HybridSearchOptions
{
    public const string SectionName = "HybridSearch";
    public bool Enabled { get; set; } = false;
    public string EmbedderName { get; set; } = "lantern-granite";
    public string ChunkIndexName { get; set; } = "lantern-chunks";
    public double SemanticRatio { get; set; } = 0.5;
    public double RankingScoreThreshold { get; set; } = 0.6;
    public bool LogRankingScores { get; set; } = false;

    public string? GetValidationError()
    {
        if (!double.IsFinite(RankingScoreThreshold) || RankingScoreThreshold < 0.0 || RankingScoreThreshold > 1.0)
            return $"HybridSearch:RankingScoreThreshold must be a finite value between 0.0 and 1.0 (got {RankingScoreThreshold}).";
        return null;
    }
}
