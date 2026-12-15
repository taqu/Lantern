using Lantern.Core.Search;

namespace Lantern.Core.Tests.Search;

[Trait("Category", "Unit")]
public sealed class HybridSearchOptionsTests
{
    [Theory]
    [InlineData(0.0)]
    [InlineData(0.5)]
    [InlineData(0.6)]
    [InlineData(1.0)]
    public void GetValidationError_ValidThreshold_ReturnsNull(double threshold)
    {
        var opts = new HybridSearchOptions { RankingScoreThreshold = threshold };
        Assert.Null(opts.GetValidationError());
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(-1.0)]
    public void GetValidationError_NegativeThreshold_ReturnsError(double threshold)
    {
        var opts = new HybridSearchOptions { RankingScoreThreshold = threshold };
        Assert.NotNull(opts.GetValidationError());
    }

    [Theory]
    [InlineData(1.001)]
    [InlineData(2.0)]
    public void GetValidationError_ThresholdAboveOne_ReturnsError(double threshold)
    {
        var opts = new HybridSearchOptions { RankingScoreThreshold = threshold };
        Assert.NotNull(opts.GetValidationError());
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void GetValidationError_NonFiniteThreshold_ReturnsError(double threshold)
    {
        var opts = new HybridSearchOptions { RankingScoreThreshold = threshold };
        Assert.NotNull(opts.GetValidationError());
    }

    [Fact]
    public void DefaultThreshold_Is0Point6()
    {
        var opts = new HybridSearchOptions();
        Assert.Equal(0.6, opts.RankingScoreThreshold);
    }

    [Fact]
    public void DefaultLogRankingScores_IsFalse()
    {
        var opts = new HybridSearchOptions();
        Assert.False(opts.LogRankingScores);
    }

    [Fact]
    [Trait("Category", "Embedding")]
    public void DefaultDistribution_IsNull()
    {
        var opts = new HybridSearchOptions();
        Assert.Null(opts.Distribution);
    }

    [Fact]
    [Trait("Category", "Embedding")]
    public void GetValidationError_NullDistribution_ReturnsNull()
    {
        var opts = new HybridSearchOptions { Distribution = null };
        Assert.Null(opts.GetValidationError());
    }

    [Theory]
    [InlineData(0.5, 0.1)]
    [InlineData(0.0, 0.01)]
    [InlineData(1.0, 0.5)]
    [Trait("Category", "Embedding")]
    public void GetValidationError_ValidDistribution_ReturnsNull(double mean, double sigma)
    {
        var opts = new HybridSearchOptions
        {
            Distribution = new EmbedderDistributionOptions { Mean = mean, Sigma = sigma }
        };
        Assert.Null(opts.GetValidationError());
    }

    [Theory]
    [InlineData(-0.1, 0.1)]
    [InlineData(1.1, 0.1)]
    [InlineData(double.NaN, 0.1)]
    [Trait("Category", "Embedding")]
    public void GetValidationError_InvalidDistributionMean_ReturnsError(double mean, double sigma)
    {
        var opts = new HybridSearchOptions
        {
            Distribution = new EmbedderDistributionOptions { Mean = mean, Sigma = sigma }
        };
        Assert.NotNull(opts.GetValidationError());
    }

    [Theory]
    [InlineData(0.5, 0.0)]
    [InlineData(0.5, -0.1)]
    [InlineData(0.5, 1.1)]
    [InlineData(0.5, double.NaN)]
    [Trait("Category", "Embedding")]
    public void GetValidationError_InvalidDistributionSigma_ReturnsError(double mean, double sigma)
    {
        var opts = new HybridSearchOptions
        {
            Distribution = new EmbedderDistributionOptions { Mean = mean, Sigma = sigma }
        };
        Assert.NotNull(opts.GetValidationError());
    }

    [Fact]
    public void DefaultMinChunkContentCharacters_IsZero()
    {
        var opts = new HybridSearchOptions();
        Assert.Equal(0, opts.MinChunkContentCharacters);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(100)]
    public void GetValidationError_ValidMinChunkContentCharacters_ReturnsNull(int min)
    {
        var opts = new HybridSearchOptions { MinChunkContentCharacters = min };
        Assert.Null(opts.GetValidationError());
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(-10)]
    public void GetValidationError_NegativeMinChunkContentCharacters_ReturnsError(int min)
    {
        var opts = new HybridSearchOptions { MinChunkContentCharacters = min };
        Assert.NotNull(opts.GetValidationError());
    }
}
