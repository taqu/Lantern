using Lantern.Core.Search;

namespace Lantern.Core.Tests.Search;

[Trait("Category", "Unit")]
public sealed class SearchSuggestionTests
{
    // ── SearchSuggestion record ───────────────────────────────────────────────

    [Fact]
    public void Suggestion_StoresTextAndKind()
    {
        var s = new SearchSuggestion("Light Probe", SearchSuggestionKind.DocumentTitle);
        Assert.Equal("Light Probe", s.Text);
        Assert.Equal(SearchSuggestionKind.DocumentTitle, s.Kind);
        Assert.Null(s.Category);
    }

    [Fact]
    public void Suggestion_WithCategory_StoresCategory()
    {
        var s = new SearchSuggestion("Lighting.hlsl", SearchSuggestionKind.FileName, "source-code");
        Assert.Equal("source-code", s.Category);
    }

    [Fact]
    public void Suggestion_EqualityByValue()
    {
        var a = new SearchSuggestion("SV_Position", SearchSuggestionKind.DocumentTitle);
        var b = new SearchSuggestion("SV_Position", SearchSuggestionKind.DocumentTitle);
        Assert.Equal(a, b);
    }

    [Fact]
    public void Suggestion_CaseSensitive_AreDistinct()
    {
        var a = new SearchSuggestion("Texture2D", SearchSuggestionKind.DocumentTitle);
        var b = new SearchSuggestion("texture2D", SearchSuggestionKind.DocumentTitle);
        Assert.NotEqual(a, b);
    }

    // ── SearchHistoryEntry record ─────────────────────────────────────────────

    [Fact]
    public void HistoryEntry_StoresFields()
    {
        var t = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        var e = new SearchHistoryEntry("Light Probe", "hybrid", "Documents", t);
        Assert.Equal("Light Probe", e.Query);
        Assert.Equal("hybrid", e.SearchMode);
        Assert.Equal("Documents", e.Category);
        Assert.Equal(t, e.LastUsedAt);
    }

    [Fact]
    public void HistoryEntry_NullCategory_IsAllowed()
    {
        var e = new SearchHistoryEntry("test", "keyword", null, DateTimeOffset.UtcNow);
        Assert.Null(e.Category);
    }

    // ── SearchSuggestionKind enum values ──────────────────────────────────────

    [Fact]
    public void SuggestionKind_HasExpectedValues()
    {
        Assert.True(Enum.IsDefined(typeof(SearchSuggestionKind), SearchSuggestionKind.RecentSearch));
        Assert.True(Enum.IsDefined(typeof(SearchSuggestionKind), SearchSuggestionKind.DocumentTitle));
        Assert.True(Enum.IsDefined(typeof(SearchSuggestionKind), SearchSuggestionKind.FileName));
        Assert.True(Enum.IsDefined(typeof(SearchSuggestionKind), SearchSuggestionKind.SectionHeading));
        Assert.True(Enum.IsDefined(typeof(SearchSuggestionKind), SearchSuggestionKind.SpellingSuggestion));
    }
}
