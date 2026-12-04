using Lantern.Core.Search;

namespace Lantern.Core.Tests.Search;

[Trait("Category", "Unit")]
public sealed class SearchAssistanceOptionsTests
{
    [Fact]
    public void DefaultOptions_PassValidation()
    {
        var opts = new SearchAssistanceOptions();
        Assert.Null(opts.GetValidationError());
    }

    [Theory]
    [InlineData(49)]
    [InlineData(2001)]
    public void DebounceMilliseconds_OutOfRange_FailsValidation(int value)
    {
        var opts = new SearchAssistanceOptions();
        opts.Autocomplete.DebounceMilliseconds = value;
        Assert.NotNull(opts.GetValidationError());
    }

    [Theory]
    [InlineData(50)]
    [InlineData(200)]
    [InlineData(2000)]
    public void DebounceMilliseconds_InRange_PassesValidation(int value)
    {
        var opts = new SearchAssistanceOptions();
        opts.Autocomplete.DebounceMilliseconds = value;
        Assert.Null(opts.GetValidationError());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(21)]
    public void MinimumQueryLength_OutOfRange_FailsValidation(int value)
    {
        var opts = new SearchAssistanceOptions();
        opts.Autocomplete.MinimumQueryLength = value;
        Assert.NotNull(opts.GetValidationError());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(20)]
    public void MinimumQueryLength_InRange_PassesValidation(int value)
    {
        var opts = new SearchAssistanceOptions();
        opts.Autocomplete.MinimumQueryLength = value;
        Assert.Null(opts.GetValidationError());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public void CandidateLimit_OutOfRange_FailsValidation(int value)
    {
        var opts = new SearchAssistanceOptions();
        opts.Autocomplete.CandidateLimit = value;
        Assert.NotNull(opts.GetValidationError());
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(501)]
    public void HistoryMaxEntries_OutOfRange_FailsValidation(int value)
    {
        var opts = new SearchAssistanceOptions();
        opts.History.MaxEntries = value;
        Assert.NotNull(opts.GetValidationError());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(500)]
    public void HistoryMaxEntries_InRange_PassesValidation(int value)
    {
        var opts = new SearchAssistanceOptions();
        opts.History.MaxEntries = value;
        Assert.Null(opts.GetValidationError());
    }

    [Fact]
    public void SectionName_IsExpected()
    {
        Assert.Equal("Search:Assistance", SearchAssistanceOptions.SectionName);
    }

    [Fact]
    public void DefaultEnabled_IsTrue()
    {
        var opts = new SearchAssistanceOptions();
        Assert.True(opts.Enabled);
    }

    [Fact]
    public void DefaultHistoryDefaultEnabled_IsFalse()
    {
        var opts = new SearchAssistanceOptions();
        Assert.False(opts.History.DefaultEnabled);
    }

    [Fact]
    public void DefaultHistoryAllowed_IsTrue()
    {
        var opts = new SearchAssistanceOptions();
        Assert.True(opts.History.Allowed);
    }

    [Fact]
    public void DefaultSpellingSuggestionsEnabled_IsFalse()
    {
        var opts = new SearchAssistanceOptions();
        Assert.False(opts.SpellingSuggestions.Enabled);
    }

    [Fact]
    public void DefaultZeroResultAssistanceEnabled_IsTrue()
    {
        var opts = new SearchAssistanceOptions();
        Assert.True(opts.ZeroResultAssistance.Enabled);
    }
}
