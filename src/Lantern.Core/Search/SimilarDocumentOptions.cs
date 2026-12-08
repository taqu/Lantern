namespace Lantern.Core.Search;

public sealed class SimilarDocumentOptions
{
    public const string SectionName = "SimilarDocuments";

    public bool Enabled { get; set; } = true;
    public bool PassageSimilarityEnabled { get; set; } = true;
    public bool DocumentSimilarityEnabled { get; set; } = true;
    public double RankingScoreThreshold { get; set; } = 0.75;
    public int CandidateLimitPerSource { get; set; } = 50;
    public int InitialResultCount { get; set; } = 5;
    public int MaxResults { get; set; } = 10;
    public int MaxSourceChunks { get; set; } = 3;
    public int MaxConcurrentSourceQueries { get; set; } = 2;
    public bool AllowCrossCategoryDiscovery { get; set; } = true;
    public int RequestTimeoutMilliseconds { get; set; } = 5000;
    public int MaxSnippetCharacters { get; set; } = 600;
    public SimilarDocumentAggregationOptions Aggregation { get; set; } = new();

    public string? GetValidationError()
    {
        if (!double.IsFinite(RankingScoreThreshold) || RankingScoreThreshold < 0.0 || RankingScoreThreshold > 1.0)
            return "SimilarDocuments:RankingScoreThreshold must be between 0.0 and 1.0.";
        if (CandidateLimitPerSource is < 5 or > 200)
            return "SimilarDocuments:CandidateLimitPerSource must be between 5 and 200.";
        if (InitialResultCount < 1 || InitialResultCount > MaxResults)
            return "SimilarDocuments:InitialResultCount must be between 1 and MaxResults.";
        if (MaxResults is < 1 or > 50)
            return "SimilarDocuments:MaxResults must be between 1 and 50.";
        if (MaxSourceChunks is < 1 or > 10)
            return "SimilarDocuments:MaxSourceChunks must be between 1 and 10.";
        if (MaxConcurrentSourceQueries is < 1 or > 5)
            return "SimilarDocuments:MaxConcurrentSourceQueries must be between 1 and 5.";
        if (RequestTimeoutMilliseconds is < 500 or > 30_000)
            return "SimilarDocuments:RequestTimeoutMilliseconds must be between 500 and 30000.";
        if (MaxSnippetCharacters is < 100 or > 5_000)
            return "SimilarDocuments:MaxSnippetCharacters must be between 100 and 5000.";
        return Aggregation.GetValidationError();
    }
}

public sealed class SimilarDocumentAggregationOptions
{
    public string Method { get; set; } = "ReciprocalRankFusion";
    public int RrfK { get; set; } = 60;

    public string? GetValidationError()
    {
        if (Method != "ReciprocalRankFusion" && Method != "MaxScore")
            return "SimilarDocuments:Aggregation:Method must be 'ReciprocalRankFusion' or 'MaxScore'.";
        if (RrfK is < 1 or > 1000)
            return "SimilarDocuments:Aggregation:RrfK must be between 1 and 1000.";
        return null;
    }
}
