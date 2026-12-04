using System.Text.Json;
using Lantern.Core.Search;

namespace Lantern.Core.Tests.Search;

[Trait("Category", "Unit")]
public sealed class SourceLocationModelTests
{
    [Fact]
    public void ValidPageSlideLineSheetAndSectionLocationsKeepTheirKind()
    {
        Assert.Equal(SourceLocationKind.PdfPage, new DocumentSourceLocation { StartPage = 9, EndPage = 10 }.Validate()!.Kind);
        Assert.Equal(SourceLocationKind.PresentationSlide, new DocumentSourceLocation { StartSlide = 79 }.Validate()!.Kind);
        Assert.Equal(SourceLocationKind.TextLineRange, new DocumentSourceLocation { StartLine = 128, EndLine = 146 }.Validate()!.Kind);
        Assert.Equal(SourceLocationKind.SpreadsheetRange, new DocumentSourceLocation { SheetName = "Lighting", StartRow = 12, EndRow = 18, StartColumn = 2, EndColumn = 4 }.Validate()!.Kind);
        Assert.Equal(SourceLocationKind.DocumentSection, new DocumentSourceLocation { HeadingPath = ["Rendering", "Lighting"] }.Validate()!.Kind);
        Assert.Equal(SourceLocationKind.WebSection, new DocumentSourceLocation { HeadingPath = ["Lighting"], Anchor = "lighting" }.Validate()!.Kind);
        Assert.Equal(SourceLocationKind.WebSection, new DocumentSourceLocation { Kind = SourceLocationKind.WebSection, HeadingPath = ["Lighting"] }.Validate()!.Kind);
    }

    [Fact]
    public void SinglePositionsBecomeRangesOfOne()
    {
        DocumentSourceLocation loc = new DocumentSourceLocation { StartPage = 9 }.Validate()!;
        Assert.Equal((9, 9), (loc.StartPage, loc.EndPage));
    }

    [Fact]
    public void MissingLocationIsNull()
    {
        Assert.Null(new DocumentSourceLocation().Validate());
        Assert.Null(new DocumentSourceLocation { Kind = SourceLocationKind.PdfPage }.Validate());
        Assert.Null(new DocumentSourceLocation { HeadingPath = ["  ", ""] }.Validate());
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(-1, 5)]
    [InlineData(10, 9)]
    [InlineData(1, DocumentSourceLocation.MaxPosition + 1)]
    [InlineData(int.MaxValue, int.MaxValue)]
    public void InvalidRangesAreRejected(int start, int? end)
    {
        Assert.Null(new DocumentSourceLocation { StartPage = start, EndPage = end }.Validate());
        Assert.Null(new DocumentSourceLocation { StartSlide = start, EndSlide = end }.Validate());
        Assert.Null(new DocumentSourceLocation { StartLine = start, EndLine = end }.Validate());
        DocumentSourceLocation sheet = new DocumentSourceLocation { SheetName = "S", StartRow = start, EndRow = end }.Validate()!;
        Assert.Null(sheet.StartRow);
        Assert.Equal("S", sheet.SheetName);
    }

    [Fact]
    public void ColumnsBeyondTheSpreadsheetLimitOrWithoutRowsAreDropped()
    {
        DocumentSourceLocation loc = new DocumentSourceLocation { SheetName = "S", StartRow = 1, EndRow = 2, StartColumn = 1, EndColumn = DocumentSourceLocation.MaxColumn + 1 }.Validate()!;
        Assert.Null(loc.StartColumn);
        Assert.Null(new DocumentSourceLocation { SheetName = "S", StartColumn = 1, EndColumn = 2 }.Validate()!.StartColumn);
    }

    [Theory]
    [InlineData("light-probes", true)]
    [InlineData("間接光", true)]
    [InlineData("a b", false)]
    [InlineData("x\" onmouseover=\"alert(1)", false)]
    [InlineData("a#b", false)]
    [InlineData("<script>", false)]
    [InlineData("", false)]
    public void AnchorsMustBeSafeFragments(string anchor, bool valid)
    {
        Assert.Equal(valid, DocumentSourceLocation.IsValidAnchor(anchor));
        Assert.Equal(valid, new DocumentSourceLocation { HeadingPath = ["H"], Anchor = anchor }.Validate()!.Anchor != null);
        Assert.False(DocumentSourceLocation.IsValidAnchor(new string('a', DocumentSourceLocation.MaxAnchorLength + 1)));
    }

    [Fact]
    public void TextValuesAreTrimmedBoundedAndStrippedOfControlCharacters()
    {
        DocumentSourceLocation loc = new DocumentSourceLocation
        {
            SheetName = "  Sheet\u0001One ",
            HeadingPath = [new string('h', 1000), "\tTabbed\n"],
        }.Validate()!;
        Assert.Equal("Sheet One", loc.SheetName);
        Assert.Equal(DocumentSourceLocation.MaxTextLength, loc.HeadingPath![0].Length);
        Assert.Equal("Tabbed", loc.HeadingPath[1]);
    }

    [Fact]
    public void PageLabelEqualToThePhysicalNumberIsDropped()
    {
        Assert.Null(new DocumentSourceLocation { StartPage = 7, PageLabel = "7" }.Validate()!.PageLabel);
        Assert.Equal("vii", new DocumentSourceLocation { StartPage = 7, PageLabel = "vii" }.Validate()!.PageLabel);
    }

    [Fact]
    public void SerializationUsesStructuredCamelCaseFieldsAndOmitsNulls()
    {
        DocumentSourceLocation loc = new DocumentSourceLocation { StartPage = 9, EndPage = 9, PageLabel = "4" }.Validate()!;
        string json = JsonSerializer.Serialize(loc);
        Assert.Equal("""{"kind":"PdfPage","startPage":9,"endPage":9,"pageLabel":"4"}""", json);
        Assert.Equal(loc, JsonSerializer.Deserialize<DocumentSourceLocation>(json));
    }

    [Fact]
    public void DeserializationToleratesUnknownKinds()
    {
        DocumentSourceLocation? loc = JsonSerializer.Deserialize<DocumentSourceLocation>("""{"kind":"Teleport","startSlide":3}""");
        Assert.Equal(SourceLocationKind.Unknown, loc!.Kind);
        Assert.Equal(SourceLocationKind.PresentationSlide, loc.Validate()!.Kind);
        Assert.Equal(SourceLocationKind.Unknown, JsonSerializer.Deserialize<DocumentSourceLocation>("""{"kind":7}""")!.Kind);
    }

    [Fact]
    public void LegacyFlatMetadataIsConvertedOnlyWhereReliable()
    {
        Assert.Equal(9, DocumentSourceLocation.FromLegacy(9, null, null, null, null)!.StartPage);
        Assert.Equal(79, DocumentSourceLocation.FromLegacy(null, 79, null, null, null)!.StartSlide);
        DocumentSourceLocation rows = DocumentSourceLocation.FromLegacy(null, null, "Data", 2, 11)!;
        Assert.Equal((2, 11), (rows.StartRow, rows.EndRow));
        Assert.Null(rows.StartLine);
        Assert.Equal((128, 146), (DocumentSourceLocation.FromLegacy(null, null, null, 128, 146)!.StartLine, 146));
        Assert.Null(DocumentSourceLocation.FromLegacy(0, null, null, null, null));
        Assert.Null(DocumentSourceLocation.FromLegacy(null, null, null, 10, null));
    }

    [Fact]
    public void ResolveUsesStructuredLocationForCurrentRecordsAndFlatFieldsOnlyForLegacyRecords()
    {
        DocumentSourceLocation stored = new() { StartSlide = 5 };
        Assert.Equal(5, DocumentSourceLocation.Resolve(stored, 1, 99, null, null, null, null)!.StartSlide);
        // A current record without a location stays unknown; flat fields are not used to fill it.
        Assert.Null(DocumentSourceLocation.Resolve(null, 1, 99, null, null, null, null));
        Assert.Equal(99, DocumentSourceLocation.Resolve(null, null, 99, null, null, null, null)!.StartPage);
    }
}

[Trait("Category", "Unit")]
public sealed class SourceLocationFormatterTests
{
    public static TheoryData<DocumentSourceLocation, string, string> Cases => new()
    {
        { new() { StartPage = 9 }, "Page 9", "9 ページ" },
        { new() { StartPage = 9, EndPage = 10 }, "Pages 9\u201310", "9\u201310 ページ" },
        { new() { StartPage = 12, PageLabel = "7" }, "Page 12 \u00b7 Printed page 7", "12 ページ \u00b7 印刷ページ 7" },
        { new() { StartSlide = 79 }, "Slide 79", "スライド 79" },
        { new() { StartSlide = 24, EndSlide = 25 }, "Slides 24\u201325", "スライド 24\u201325" },
        { new() { StartSlide = 9, SlideTitle = "間接光の概要" }, "Slide 9 \u00b7 間接光の概要", "スライド 9 \u00b7 間接光の概要" },
        { new() { StartSlide = 12, SlideTitle = "T", SpeakerNotes = true }, "Slide 12 \u00b7 Speaker notes", "スライド 12 \u00b7 発表者ノート" },
        { new() { StartLine = 12 }, "Line 12", "12 行目" },
        { new() { StartLine = 128, EndLine = 146 }, "Lines 128\u2013146", "128\u2013146 行" },
        { new() { SheetName = "Lighting" }, "Sheet: Lighting", "シート: Lighting" },
        { new() { SheetName = "Rendering", StartRow = 12, EndRow = 24 }, "Rendering \u00b7 Rows 12\u201324", "Rendering \u00b7 12\u201324 行" },
        { new() { SheetName = "Lighting", StartRow = 12, EndRow = 18, StartColumn = 2, EndColumn = 4 }, "Lighting \u00b7 B12:D18", "Lighting \u00b7 B12:D18" },
        { new() { SheetName = "計測 Sheet", StartRow = 17, StartColumn = 5 }, "計測 Sheet \u00b7 E17", "計測 Sheet \u00b7 E17" },
        { new() { HeadingPath = ["Rendering", "Lighting", "Light Probe"] }, "Rendering / Lighting / Light Probe", "Rendering / Lighting / Light Probe" },
        { new() { HeadingPath = ["Rendering", "Lighting"], StartLine = 72, EndLine = 94 }, "Rendering / Lighting \u00b7 Lines 72\u201394", "Rendering / Lighting \u00b7 72\u201394 行" },
        { new() { HeadingPath = ["Light Probes"], Anchor = "light-probes" }, "Light Probes", "Light Probes" },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void FormatsEnglishAndJapanese(DocumentSourceLocation location, string english, string japanese)
    {
        Assert.Equal(english, SourceLocationFormatter.Format(location, SourceLocationFormatter.English));
        Assert.Equal(japanese, SourceLocationFormatter.Format(location, SourceLocationFormatter.Japanese));
        Assert.Equal(english, location.ToLabel());
    }

    [Fact]
    public void UnknownOrInvalidLocationsHaveNoLabel()
    {
        Assert.Null(SourceLocationFormatter.Format(null));
        Assert.Null(SourceLocationFormatter.Format(new DocumentSourceLocation { StartPage = 0 }));
    }

    [Fact]
    public void LocalizedUiStrings()
    {
        Assert.Equal("Jump to location", SourceLocationFormatter.Text("JumpToLocation", SourceLocationFormatter.English));
        Assert.Equal("該当箇所へ移動", SourceLocationFormatter.Text("JumpToLocation", SourceLocationFormatter.Japanese));
        Assert.Equal("一致箇所に戻る", SourceLocationFormatter.Text("ReturnToMatchingLocation", SourceLocationFormatter.Japanese));
        Assert.Equal("位置情報を利用できません", SourceLocationFormatter.Text("LocationUnavailable", SourceLocationFormatter.Japanese));
        Assert.Equal("インデックス時の位置", SourceLocationFormatter.Text("IndexedLocation", SourceLocationFormatter.Japanese));
        Assert.Equal("スライド", SourceLocationFormatter.KindName(SourceLocationKind.PresentationSlide, SourceLocationFormatter.Japanese));
        // Other cultures fall back to English.
        Assert.Equal("Page 3", SourceLocationFormatter.Format(new DocumentSourceLocation { StartPage = 3 }, System.Globalization.CultureInfo.GetCultureInfo("fr")));
    }
}

[Trait("Category", "Unit")]
public sealed class SpreadsheetColumnTests
{
    [Theory]
    [InlineData(1, "A")]
    [InlineData(26, "Z")]
    [InlineData(27, "AA")]
    [InlineData(28, "AB")]
    [InlineData(52, "AZ")]
    [InlineData(53, "BA")]
    [InlineData(702, "ZZ")]
    [InlineData(703, "AAA")]
    [InlineData(16384, "XFD")]
    public void ConvertsBothWays(int column, string name)
    {
        Assert.Equal(name, SpreadsheetColumn.ToName(column));
        Assert.True(SpreadsheetColumn.TryParse(name, out int parsed));
        Assert.Equal(column, parsed);
        Assert.True(SpreadsheetColumn.TryParse(name.ToLowerInvariant(), out _));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    [InlineData(16385)]
    public void RejectsInvalidColumns(int column) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => SpreadsheetColumn.ToName(column));

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("A1")]
    [InlineData("XFE")]
    [InlineData("ABCD")]
    public void RejectsInvalidNames(string? name) => Assert.False(SpreadsheetColumn.TryParse(name, out _));
}

[Trait("Category", "Unit")]
public sealed class SourceLineSpanTests
{
    [Fact]
    public void PackAndUnpackRoundTrip()
    {
        SourceLineSpan[] spans = [new(0, 4, 1), new(5, 19, 128)];
        int[] packed = SourceLineSpan.Pack(spans)!;
        Assert.Equal([0, 4, 1, 5, 19, 128], packed);
        Assert.Equal(spans, SourceLineSpan.Unpack(packed, 24));
    }

    [Theory]
    [InlineData(new[] { 0, 4 })]                 // not a multiple of three
    [InlineData(new[] { 0, 0, 1 })]              // empty span
    [InlineData(new[] { 0, 2, 0 })]              // source position 0
    [InlineData(new[] { 0, 30, 1 })]             // beyond the passage
    [InlineData(new[] { 2, 2, 5, 1, 1, 9 })]     // out of order / overlapping
    [InlineData(new[] { 0, 2, int.MaxValue })]   // overflow
    public void TamperedSpansAreRejected(int[] packed) => Assert.Null(SourceLineSpan.Unpack(packed, 24));

    [Fact]
    public void TooManySpansAreNotStored()
    {
        SourceLineSpan[] spans = Enumerable.Range(0, SourceLineSpan.MaxSpans + 1).Select(i => new SourceLineSpan(i, 1, i + 1)).ToArray();
        Assert.Null(SourceLineSpan.Pack(spans));
    }

    [Fact]
    public void LineNumbersLeaveSeparatorLinesBlank()
    {
        int?[] numbers = SourceLineSpan.ToLineNumbers([new(0, 2, 10), new(3, 1, 20)], 4);
        Assert.Equal([10, 11, null, 20], numbers);
    }
}

[Trait("Category", "Unit")]
public sealed class SourceLocationLinkTests
{
    private static readonly DocumentSourceLocation Section = new() { HeadingPath = ["Light Probes"], Anchor = "light-probes" };

    [Theory]
    [InlineData("https://example.org/documentation", "https://example.org/documentation#light-probes")]
    [InlineData("https://example.org/doc?lang=en", "https://example.org/doc?lang=en#light-probes")]
    [InlineData("https://example.org/doc#old", "https://example.org/doc#light-probes")]
    [InlineData("http://example.org/a", "http://example.org/a#light-probes")]
    public void BuildsFragmentLinksForHttpPages(string url, string expected) =>
        Assert.Equal(expected, SourceLocationLinks.WebFragmentUrl(url, Section));

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///C:/secret.txt")]
    [InlineData("ftp://example.org/x")]
    [InlineData("/relative")]
    [InlineData(null)]
    public void RejectsUnsupportedSchemes(string? url) => Assert.Null(SourceLocationLinks.WebFragmentUrl(url, Section));

    [Fact]
    public void NoAnchorMeansNoLink()
    {
        Assert.Null(SourceLocationLinks.WebFragmentUrl("https://example.org/", new DocumentSourceLocation { HeadingPath = ["H"] }));
        Assert.Null(SourceLocationLinks.WebFragmentUrl("https://example.org/", new DocumentSourceLocation { HeadingPath = ["H"], Anchor = "a\"b" }));
    }

    [Fact]
    public void NonAsciiAnchorsArePercentEncoded() =>
        Assert.Equal("https://example.org/#%E9%96%93%E6%8E%A5%E5%85%89",
            SourceLocationLinks.WebFragmentUrl("https://example.org/", new DocumentSourceLocation { HeadingPath = ["H"], Anchor = "間接光" }));
}
