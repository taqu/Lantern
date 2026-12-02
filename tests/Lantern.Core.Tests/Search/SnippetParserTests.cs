using Lantern.Core.Search;

namespace Lantern.Core.Tests.Search;

[Trait("Category", "Unit")]
public sealed class SnippetParserTests
{
    private const string Start = "\u0001";
    private const string End = "\u0002";

    // -------------------------------------------------------------------------
    // SnippetSegment record
    // -------------------------------------------------------------------------

    [Fact]
    public void SnippetSegment_Properties_AreSet()
    {
        var seg = new SnippetSegment("hello", true);
        Assert.Equal("hello", seg.Text);
        Assert.True(seg.IsHighlighted);
    }

    [Fact]
    public void SnippetSegment_Equality_UsesValueSemantics()
    {
        Assert.Equal(new SnippetSegment("a", false), new SnippetSegment("a", false));
        Assert.NotEqual(new SnippetSegment("a", false), new SnippetSegment("a", true));
    }

    // -------------------------------------------------------------------------
    // SnippetParser.Parse
    // -------------------------------------------------------------------------

    [Fact]
    public void Parse_NullInput_ReturnsNull() =>
        Assert.Null(SnippetParser.Parse(null, Start, End));

    [Fact]
    public void Parse_EmptyInput_ReturnsNull() =>
        Assert.Null(SnippetParser.Parse("", Start, End));

    [Fact]
    public void Parse_NoMarkers_ReturnsSinglePlainSegment()
    {
        var result = SnippetParser.Parse("plain text", Start, End);
        var seg = Assert.Single(result!);
        Assert.Equal("plain text", seg.Text);
        Assert.False(seg.IsHighlighted);
    }

    [Fact]
    public void Parse_SingleHighlight_ReturnsThreeSegments()
    {
        string text = $"before {Start}match{End} after";
        var result = SnippetParser.Parse(text, Start, End)!;
        Assert.Equal(3, result.Count);
        Assert.Equal("before ", result[0].Text); Assert.False(result[0].IsHighlighted);
        Assert.Equal("match", result[1].Text);   Assert.True(result[1].IsHighlighted);
        Assert.Equal(" after", result[2].Text);  Assert.False(result[2].IsHighlighted);
    }

    [Fact]
    public void Parse_HighlightAtStart_Works()
    {
        string text = $"{Start}match{End} after";
        var result = SnippetParser.Parse(text, Start, End)!;
        Assert.Equal(2, result.Count);
        Assert.Equal("match", result[0].Text); Assert.True(result[0].IsHighlighted);
        Assert.Equal(" after", result[1].Text); Assert.False(result[1].IsHighlighted);
    }

    [Fact]
    public void Parse_HighlightAtEnd_Works()
    {
        string text = $"before {Start}match{End}";
        var result = SnippetParser.Parse(text, Start, End)!;
        Assert.Equal(2, result.Count);
        Assert.Equal("before ", result[0].Text); Assert.False(result[0].IsHighlighted);
        Assert.Equal("match", result[1].Text);   Assert.True(result[1].IsHighlighted);
    }

    [Fact]
    public void Parse_MultipleHighlights_AllMarked()
    {
        string text = $"a {Start}one{End} b {Start}two{End} c";
        var result = SnippetParser.Parse(text, Start, End)!;
        Assert.Equal(5, result.Count);
        Assert.Equal("a ", result[0].Text);  Assert.False(result[0].IsHighlighted);
        Assert.Equal("one", result[1].Text); Assert.True(result[1].IsHighlighted);
        Assert.Equal(" b ", result[2].Text); Assert.False(result[2].IsHighlighted);
        Assert.Equal("two", result[3].Text); Assert.True(result[3].IsHighlighted);
        Assert.Equal(" c", result[4].Text);  Assert.False(result[4].IsHighlighted);
    }

    [Fact]
    public void Parse_MalformedUnclosedMarker_TreatsRemainderAsPlain()
    {
        string text = $"before {Start}unclosed";
        var result = SnippetParser.Parse(text, Start, End)!;
        Assert.Equal(2, result.Count);
        Assert.Equal("before ", result[0].Text); Assert.False(result[0].IsHighlighted);
        Assert.Equal("unclosed", result[1].Text); Assert.False(result[1].IsHighlighted);
    }

    [Fact]
    public void Parse_EmptyHighlight_SkipsEmptySegment()
    {
        string text = $"before {Start}{End} after";
        var result = SnippetParser.Parse(text, Start, End)!;
        // Empty highlighted segment is skipped; "before " and " after" remain
        Assert.Equal(2, result.Count);
        Assert.All(result, s => Assert.False(s.IsHighlighted));
    }

    [Fact]
    public void Parse_JapaneseText_HighlightsCorrectly()
    {
        string text = $"背景以外のオブジェクトには {Start}Light{End} Probe を用いる";
        var result = SnippetParser.Parse(text, Start, End)!;
        Assert.Equal(3, result.Count);
        Assert.Equal("背景以外のオブジェクトには ", result[0].Text); Assert.False(result[0].IsHighlighted);
        Assert.Equal("Light", result[1].Text);                      Assert.True(result[1].IsHighlighted);
        Assert.Equal(" Probe を用いる", result[2].Text);             Assert.False(result[2].IsHighlighted);
    }

    [Fact]
    public void Parse_HtmlInText_IsPreservedAsLiteral()
    {
        // Source text containing HTML should be treated as plain text, not executed
        string text = $"click {Start}<script>alert(1)</script>{End} here";
        var result = SnippetParser.Parse(text, Start, End)!;
        var highlight = result.Single(s => s.IsHighlighted);
        Assert.Equal("<script>alert(1)</script>", highlight.Text);
    }

    [Fact]
    public void Parse_EllipsisMarker_IsPreservedInPlainSegment()
    {
        string text = $"\u2026{Start}match{End}\u2026";
        var result = SnippetParser.Parse(text, Start, End)!;
        Assert.Equal(3, result.Count);
        Assert.Equal("\u2026", result[0].Text); Assert.False(result[0].IsHighlighted);
        Assert.Equal("match", result[1].Text);  Assert.True(result[1].IsHighlighted);
        Assert.Equal("\u2026", result[2].Text); Assert.False(result[2].IsHighlighted);
    }
}
