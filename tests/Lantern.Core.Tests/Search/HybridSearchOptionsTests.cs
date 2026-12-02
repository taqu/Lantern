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
}
