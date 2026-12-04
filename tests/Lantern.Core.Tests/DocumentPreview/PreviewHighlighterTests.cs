using Lantern.Core.DocumentPreview;
using Lantern.Core.Search;

namespace Lantern.Core.Tests.DocumentPreview;

[Trait("Category", "Unit")]
public sealed class PreviewHighlighterTests
{
    private static string Marked(IReadOnlyList<SnippetSegment> segments) =>
        string.Concat(segments.Select(s => s.IsHighlighted ? $"[{s.Text}]" : s.Text));

    [Fact]
    public void HighlightsCaseInsensitiveLiteralMatchesAndPreservesOriginalText()
    {
        var segments = PreviewHighlighter.Highlight("Light probes: light, LIGHT.", "light");
        Assert.Equal("[Light] probes: [light], [LIGHT].", Marked(segments));
        Assert.Equal("Light probes: light, LIGHT.", string.Concat(segments.Select(s => s.Text)));
    }

    [Fact]
    public void HighlightsJapaneseTerms()
    {
        const string text = "間接光の概要\n\n背景以外のオブジェクトには Light Probe を用いる。";
        var segments = PreviewHighlighter.Highlight(text, "間接光 probe");
        Assert.Equal("[間接光]の概要\n\n背景以外のオブジェクトには Light [Probe] を用いる。", Marked(segments));
    }

    [Fact]
    public void MergesOverlappingMatches()
    {
        var segments = PreviewHighlighter.Highlight("EvaluateBRDF", "Evaluate BRDF EvaluateB");
        Assert.Equal("[EvaluateBRDF]", Marked(segments));
    }

    [Fact]
    public void NoMatchReturnsSinglePlainSegment()
    {
        var segments = PreviewHighlighter.Highlight("光源から一度以上物体に反射して届く光", "indirect lighting");
        SnippetSegment only = Assert.Single(segments);
        Assert.False(only.IsHighlighted);
    }

    [Fact]
    public void IgnoresSingleCharacterTermsInMultiTermQueries()
    {
        Assert.Equal(["light"], PreviewHighlighter.ExtractTerms("a light"));
        Assert.Equal(["光"], PreviewHighlighter.ExtractTerms("光"));
    }

    [Fact]
    public void BoundsTermCount()
    {
        string query = string.Join(' ', Enumerable.Range(0, 50).Select(i => $"term{i}"));
        Assert.Equal(PreviewHighlighter.MaxTerms, PreviewHighlighter.ExtractTerms(query).Count);
    }

    [Fact]
    public void MarkupInContentStaysPlainText()
    {
        const string text = "<script>alert('x')</script> <img src=x onerror=alert(1)>";
        var segments = PreviewHighlighter.Highlight(text, "script");
        Assert.Equal(text, string.Concat(segments.Select(s => s.Text)));
        Assert.Equal(2, segments.Count(s => s.IsHighlighted));
    }

    [Fact]
    public void EmptyQueryReturnsUnhighlightedText()
    {
        Assert.False(Assert.Single(PreviewHighlighter.Highlight("text", (string?)null)).IsHighlighted);
        Assert.Empty(PreviewHighlighter.Highlight("", "x"));
    }
}

[Trait("Category", "Unit")]
public sealed class DocumentSourceLocationTests
{
    [Theory]
    [InlineData(9, null, null, null, null, "Page 9")]
    [InlineData(null, 79, null, null, null, "Slide 79")]
    [InlineData(null, null, "Rendering", null, null, "Sheet: Rendering")]
    [InlineData(null, null, null, 128, 146, "Lines 128–146")]
    [InlineData(null, null, null, 12, 12, "Line 12")]
    public void FormatsReliableLocations(int? page, int? slide, string? sheet, int? start, int? end, string expected)
    {
        Assert.Equal(expected, DocumentSourceLocation.From(page, slide, sheet, start, end)!.ToLabel());
    }

    [Theory]
    [InlineData(0, null, null, null, null)]
    [InlineData(null, -1, null, null, null)]
    [InlineData(null, null, "  ", null, null)]
    [InlineData(null, null, null, 10, null)]
    [InlineData(null, null, null, 20, 10)]
    [InlineData(null, null, null, 0, 5)]
    public void DiscardsUnreliableValuesInsteadOfInventingLocations(int? page, int? slide, string? sheet, int? start, int? end)
    {
        Assert.Null(DocumentSourceLocation.From(page, slide, sheet, start, end));
    }
}

[Trait("Category", "Unit")]
public sealed class DocumentPreviewOptionsTests
{
    [Fact]
    public void DefaultsAreValidAndConservative()
    {
        var options = new DocumentPreviewOptions();
        Assert.Null(options.GetValidationError());
        Assert.True(options.Enabled);
        Assert.False(options.AllowWebContentPreview);
        Assert.Equal(3, options.InitialSectionCount);
        Assert.Equal(10, options.MaxSectionsPerRequest);
        Assert.Equal(50_000, options.MaxCharactersPerResponse);
    }

    [Theory]
    [InlineData(0, 10, 50000)]
    [InlineData(11, 10, 50000)]
    [InlineData(3, 0, 50000)]
    [InlineData(3, 51, 50000)]
    [InlineData(3, 10, 999)]
    [InlineData(3, 10, 1_000_001)]
    public void RejectsOutOfRangeValues(int initial, int maxSections, int maxChars)
    {
        var options = new DocumentPreviewOptions
        {
            InitialSectionCount = initial,
            MaxSectionsPerRequest = maxSections,
            MaxCharactersPerResponse = maxChars
        };
        Assert.NotNull(options.GetValidationError());
    }
}

[Trait("Category", "Unit")]
public sealed class PreviewFormatsTests
{
    [Theory]
    [InlineData(".pdf", true)]
    [InlineData(".PNG", true)]
    [InlineData(".jpeg", true)]
    [InlineData(".gif", true)]
    [InlineData(".webp", true)]
    [InlineData(".svg", false)]
    [InlineData(".html", false)]
    [InlineData(".docx", false)]
    [InlineData(null, false)]
    public void OnlyRasterImagesAndPdfAreNativeCandidates(string? extension, bool expected)
    {
        Assert.Equal(expected, PreviewFormats.IsNativeCandidate(extension));
    }

    [Theory]
    [InlineData(".hlsl")]
    [InlineData(".glsl")]
    [InlineData(".cs")]
    [InlineData(".rs")]
    [InlineData(".ts")]
    public void SourceCodeUsesMonospace(string extension)
    {
        Assert.True(PreviewFormats.IsSourceCode(extension));
        Assert.True(PreviewFormats.UsesMonospace(extension));
    }

    [Fact]
    public void SpreadsheetsUseMonospaceButAreNotSourceCode()
    {
        Assert.False(PreviewFormats.IsSourceCode(".xlsx"));
        Assert.True(PreviewFormats.UsesMonospace(".xlsx"));
        Assert.False(PreviewFormats.UsesMonospace(".docx"));
    }
}
