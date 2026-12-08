using Lantern.Core.Search;

namespace Lantern.Core.Tests.Search;

[Trait("Category", "Unit")]
public sealed class SearchDiagnosticsOptionsTests
{
    [Fact]
    public void DefaultEnabled_IsFalse()
    {
        var opts = new SearchDiagnosticsOptions();
        Assert.False(opts.Enabled);
    }

    [Fact]
    public void SectionName_IsSearchDiagnostics()
    {
        Assert.Equal("SearchDiagnostics", SearchDiagnosticsOptions.SectionName);
    }
}
