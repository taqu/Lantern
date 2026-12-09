using Lantern.Core.Search;

namespace Lantern.Core.Tests.Search;

[Trait("Category", "Unit")]
public sealed class SimilarDocumentOptionsTests
{
    [Fact]
    public void DefaultOptions_PassValidation()
    {
        var opts = new SimilarDocumentOptions();
        Assert.Null(opts.GetValidationError());
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.5)]
    [InlineData(0.75)]
    [InlineData(1.0)]
    public void GetValidationError_ValidThreshold_ReturnsNull(double threshold)
    {
        var opts = new SimilarDocumentOptions { RankingScoreThreshold = threshold };
        Assert.Null(opts.GetValidationError());
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(1.001)]
    public void GetValidationError_ThresholdOutOfRange_ReturnsError(double threshold)
    {
        var opts = new SimilarDocumentOptions { RankingScoreThreshold = threshold };
        Assert.NotNull(opts.GetValidationError());
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void GetValidationError_NonFiniteThreshold_ReturnsError(double threshold)
    {
        var opts = new SimilarDocumentOptions { RankingScoreThreshold = threshold };
        Assert.NotNull(opts.GetValidationError());
    }

    // Regression: SimilarDocumentService assigns (decimal)RankingScoreThreshold to
    // SimilarDocumentsQuery.RankingScoreThreshold (decimal?). The validation guard
    // guarantees all reachable values are finite and in [0, 1], which are
    // exactly representable as decimal.
    [Theory]
    [InlineData(0.0)]
    [InlineData(0.5)]
    [InlineData(0.75)]
    [InlineData(1.0)]
    public void RankingScoreThreshold_ExplicitCastToDecimal_PreservesFiniteValue(double threshold)
    {
        var opts = new SimilarDocumentOptions { RankingScoreThreshold = threshold };
        decimal asDecimal = (decimal)opts.RankingScoreThreshold;
        Assert.Equal((decimal)threshold, asDecimal);
    }
}
