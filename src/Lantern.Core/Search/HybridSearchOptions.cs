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
    public EmbedderDistributionOptions? Distribution { get; set; }

    /// <summary>
    /// Minimum number of non-whitespace characters a chunk must contain to be indexed.
    /// Chunks below this threshold are skipped at indexing time and logged as warnings.
    /// Set to 0 (default) to index all chunks regardless of length.
    /// Configure based on measured score distributions from the search diagnostics endpoint.
    /// Must be non-negative.
    /// </summary>
    public int MinChunkContentCharacters { get; set; } = 0;

    public string? GetValidationError()
    {
        if (!double.IsFinite(RankingScoreThreshold) || RankingScoreThreshold < 0.0 || RankingScoreThreshold > 1.0)
            return $"HybridSearch:RankingScoreThreshold must be a finite value between 0.0 and 1.0 (got {RankingScoreThreshold}).";
        if (MinChunkContentCharacters < 0)
            return $"HybridSearch:MinChunkContentCharacters must be non-negative (got {MinChunkContentCharacters}).";
        if (Distribution != null)
        {
            string? distErr = Distribution.GetValidationError();
            if (distErr != null) return distErr;
        }
        return null;
    }
}

/// <summary>
/// Meilisearch embedder score distribution calibration.
/// When set, Meilisearch rescales raw cosine similarities using a normal distribution
/// to improve score separation between relevant and irrelevant results.
/// Changing these values does NOT require re-embedding existing documents.
/// Values must be derived from measured score distributions for the loaded model.
/// </summary>
public sealed class EmbedderDistributionOptions
{
    /// <summary>
    /// Expected mean cosine similarity for unrelated document pairs (0.0–1.0).
    /// </summary>
    public double Mean { get; set; }

    /// <summary>
    /// Expected standard deviation of cosine similarity for unrelated document pairs (0.0–1.0).
    /// </summary>
    public double Sigma { get; set; }

    public string? GetValidationError()
    {
        if (!double.IsFinite(Mean) || Mean < 0.0 || Mean > 1.0)
            return $"HybridSearch:Distribution:Mean must be a finite value between 0.0 and 1.0 (got {Mean}).";
        if (!double.IsFinite(Sigma) || Sigma <= 0.0 || Sigma > 1.0)
            return $"HybridSearch:Distribution:Sigma must be a finite value greater than 0.0 and at most 1.0 (got {Sigma}).";
        return null;
    }
}
