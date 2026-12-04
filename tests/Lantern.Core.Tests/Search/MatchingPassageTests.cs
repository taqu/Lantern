using Lantern.Core.Search;

namespace Lantern.Core.Tests.Search;

[Trait("Category", "Unit")]
public sealed class MatchingPassageOptionsTests
{
    [Fact]
    public void DefaultsAreValid() => Assert.Null(new MatchingPassageOptions().GetValidationError());

    [Theory]
    [InlineData(0, 10, 30, null, 0.7, 600, 10000)]
    [InlineData(11, 10, 30, null, 0.7, 600, 10000)]
    [InlineData(3, 51, 60, null, 0.7, 600, 10000)]
    [InlineData(3, 10, 5, null, 0.7, 600, 10000)]
    [InlineData(3, 10, 201, null, 0.7, 600, 10000)]
    [InlineData(3, 10, 30, -0.1, 0.7, 600, 10000)]
    [InlineData(3, 10, 30, 1.5, 0.7, 600, 10000)]
    [InlineData(3, 10, 30, double.NaN, 0.7, 600, 10000)]
    [InlineData(3, 10, 30, null, 0.0, 600, 10000)]
    [InlineData(3, 10, 30, null, double.PositiveInfinity, 600, 10000)]
    [InlineData(3, 10, 30, null, 0.7, 50, 10000)]
    [InlineData(3, 10, 30, null, 0.7, 600, 500)]
    public void InvalidRangesAreRejected(int initial, int max, int candidates, double? threshold, double overlap, int snippet, int response)
    {
        MatchingPassageOptions options = new()
        {
            InitialPassageCount = initial,
            MaxPassagesPerDocument = max,
            CandidateLimit = candidates,
            RankingScoreThreshold = threshold,
            OverlapThreshold = overlap,
            MaxSnippetCharacters = snippet,
            MaxResponseCharacters = response,
        };
        Assert.NotNull(options.GetValidationError());
    }
}

[Trait("Category", "Unit")]
public sealed class SearchContextTests
{
    [Fact]
    public void QueryVectorIsCapturedOnceAndInvalidVectorsAreIgnored()
    {
        SearchContext context = new("light probe", SearchMode.Hybrid, null, "lantern-granite", 0.5, 0.6);
        context.CaptureQueryVector([float.NaN, 1f]);
        Assert.Null(context.QueryVector);
        context.CaptureQueryVector([]);
        Assert.Null(context.QueryVector);
        context.CaptureQueryVector([1f, 2f]);
        context.CaptureQueryVector([3f, 4f]);
        Assert.Equal([1f, 2f], context.QueryVector!);
    }

    [Fact]
    public void ContextsAreDistinct() =>
        Assert.NotEqual(new SearchContext("q", SearchMode.Keyword, null, null, 0, 0).Id, new SearchContext("q", SearchMode.Keyword, null, null, 0, 0).Id);
}

[Trait("Category", "Unit")]
public sealed class PassageDeduplicatorTests
{
    /// <summary>A passage whose text verifiably reproduces original lines start..end (as recorded spans).</summary>
    private static PassageCandidate Lines(string id, int start, int end) => WithSpans(id, (0, end - start + 1, start));

    private static PassageCandidate WithSpans(string id, params (int Line, int Count, int Source)[] spans)
    {
        int lines = spans.Max(s => s.Line + s.Count);
        string content = string.Join("\n", Enumerable.Repeat("x", lines));
        int[] packed = spans.SelectMany(s => new[] { s.Line, s.Count, s.Source }).ToArray();
        int start = spans.Min(s => s.Source), end = spans.Max(s => s.Source + s.Count - 1);
        return new(id, "doc", 0, content, [new(id, false)], new DocumentSourceLocation { StartLine = start, EndLine = end }, packed, 0.9, null);
    }

    private static PassageCandidate Located(string id, DocumentSourceLocation? location, string content) =>
        new(id, "doc", 0, content, [new(content, false)], location, null, 0.9, null);

    private static List<string> Kept(double threshold, params PassageCandidate[] ranked) =>
        PassageDeduplicator.Select(ranked, threshold).Kept.Select(c => c.ChunkId).ToList();

    [Fact]
    public void SpecExampleOverlapRatioUsesInclusiveLineRanges()
    {
        // Lines 100–150 vs 125–175: 26 shared of 51 lines.
        double ratio = PassageDeduplicator.OverlapRatio(PassageDeduplicator.Coordinates(Lines("a", 100, 150))!, PassageDeduplicator.Coordinates(Lines("b", 125, 175))!);
        Assert.Equal(26.0 / 51.0, ratio, 6);
    }

    [Fact]
    public void ControlledFixtureKeepsDistinctContentAndRemovesContainedDuplicates()
    {
        // A 100–150, B 105–145 (contained), C 140–190 (11/51 partial), D 250–280 (separate).
        List<string> kept = Kept(0.7, Lines("A", 100, 150), Lines("B", 105, 145), Lines("C", 140, 190), Lines("D", 250, 280));
        Assert.Equal(["A", "C", "D"], kept);
    }

    [Fact]
    public void IdenticalChunkAndIdenticalRangesAreRemoved()
    {
        Assert.Equal(["A"], Kept(0.7, Lines("A", 10, 20), Lines("A", 10, 20)));
        Assert.Equal(["A"], Kept(0.7, Lines("A", 10, 20), Lines("B", 10, 20)));
    }

    [Fact]
    public void AdjacentRangesAreDistinct() => Assert.Equal(["A", "B"], Kept(0.7, Lines("A", 10, 20), Lines("B", 21, 30)));

    [Fact]
    public void ChainsDoNotCollapseTransitively()
    {
        // Each neighbour overlaps the next by 11 of 51 lines: none is a duplicate of a kept passage.
        Assert.Equal(["A", "B", "C"], Kept(0.7, Lines("A", 100, 150), Lines("B", 140, 190), Lines("C", 180, 230)));
        // With a permissive threshold B is removed against A, but C is compared with A only (no chain).
        Assert.Equal(["A", "C"], Kept(0.2, Lines("A", 100, 150), Lines("B", 140, 190), Lines("C", 180, 230)));
    }

    [Fact]
    public void DiscontinuousSpansAreComparedLineByLineNotByTheirBoundingRange()
    {
        PassageCandidate split = WithSpans("S", (0, 11, 100), (12, 11, 200)); // lines 100–110 and 200–210
        PassageCandidate middle = Lines("M", 150, 160);                       // inside the bounding range only
        Assert.Equal(["S", "M"], Kept(0.7, split, middle));
        Assert.Equal(["S"], Kept(0.7, split, Lines("T", 202, 208)));
    }

    [Fact]
    public void SamePageOrSlideIsNeverProofOfDuplication()
    {
        DocumentSourceLocation page12 = new() { StartPage = 12 };
        Assert.Equal(["A", "B"], Kept(0.7, Located("A", page12, "Light Probe placement strategy."), Located("B", page12, "Light Probe interpolation algorithm.")));
        DocumentSourceLocation slide = new() { StartSlide = 9 };
        Assert.Equal(["A", "B"], Kept(0.7, Located("A", slide, "one"), Located("B", slide, "two")));
    }

    [Fact]
    public void IdenticalTextAtDifferentLocationsIsKept()
    {
        Assert.Equal(["A", "B"], Kept(0.7, Located("A", new() { StartPage = 3 }, "Note"), Located("B", new() { StartPage = 9 }, "Note")));
        // Same text at the same recorded location (for example a duplicated legacy record) is one passage.
        Assert.Equal(["A"], Kept(0.7, Located("A", new() { StartPage = 3 }, "Note"), Located("B", new() { StartPage = 3 }, "Note")));
    }

    [Fact]
    public void MissingLocationsAreKeptUnlessTheTextIsIdentical()
    {
        Assert.Equal(["A", "B"], Kept(0.7, Located("A", null, "one"), Located("B", null, "two")));
        Assert.Equal(["A"], Kept(0.7, Located("A", null, "same"), Located("B", null, "same")));
    }

    private static PassageCandidate Rows(string id, string sheet, int start, int end) =>
        WithSpans(id, (0, end - start + 1, start)) with { Location = new DocumentSourceLocation { SheetName = sheet, StartRow = start, EndRow = end } };

    [Fact]
    public void DifferentWorksheetsAreDifferentCoordinateSpaces()
    {
        Assert.Equal(["A", "B"], Kept(0.7, Rows("A", "One", 1, 10), Rows("B", "Two", 1, 10), Rows("C", "One", 2, 9)));
        // A worksheet without rows has no coordinates.
        Assert.Null(PassageDeduplicator.Coordinates(Located("D", new() { SheetName = "One" }, "d")));
    }

    [Fact]
    public void BoundingRangesWithoutVerifiedSpansAreNotProofOfDuplication()
    {
        // Pieces of one very long source line all report line 170 but hold different text.
        PassageCandidate first = Located("A", new() { StartLine = 149, EndLine = 170 }, "first sentences of the long line");
        PassageCandidate second = Located("B", new() { StartLine = 170, EndLine = 170 }, "middle sentences of the long line");
        Assert.Null(PassageDeduplicator.Coordinates(first));
        Assert.Equal(["A", "B"], Kept(0.7, first, second));
    }

    [Fact]
    public void ThresholdIsInclusive()
    {
        // B shares 7 of its 10 lines with A: exactly 0.7.
        Assert.Equal(["A"], Kept(0.7, Lines("A", 1, 20), Lines("B", 14, 23)));
        Assert.Equal(["A", "B"], Kept(0.71, Lines("A", 1, 20), Lines("B", 14, 23)));
    }
}

[Trait("Category", "Unit")]
public sealed class MatchingPassageOrderTests
{
    private static MatchingPassage P(string id, int rank, int order, DocumentSourceLocation? location = null) =>
        new(id, "doc", [new(id, false)], location, rank, order, false);

    [Fact]
    public void RelevanceOrderFollowsEngineRank()
    {
        Assert.Equal(["b", "c", "a"], MatchingPassageOrder.ByRelevance([P("a", 3, 1), P("b", 1, 9), P("c", 2, 5)]).Select(p => p.ChunkId));
    }

    [Fact]
    public void SourceOrderIsNumericNotLexical()
    {
        // Page 100 (extracted later) must not precede page 20.
        MatchingPassage page100 = P("p100", 1, 99, new() { StartPage = 100 });
        MatchingPassage page20 = P("p20", 2, 19, new() { StartPage = 20 });
        MatchingPassage slide3 = P("s3", 3, 2, new() { StartSlide = 3 });
        Assert.Equal(["s3", "p20", "p100"], MatchingPassageOrder.BySource([page100, page20, slide3]).Select(p => p.ChunkId));
    }

    [Fact]
    public void TiesAreStable()
    {
        Assert.Equal(["a", "b"], MatchingPassageOrder.BySource([P("b", 2, 4), P("a", 1, 4)]).Select(p => p.ChunkId));
        Assert.Equal(["a", "b"], MatchingPassageOrder.ByRelevance([P("b", 1, 4), P("a", 1, 4)]).Select(p => p.ChunkId));
    }

    [Fact]
    public void ResultSeparatesRepresentativeFromAdditionalPassages()
    {
        MatchingPassageResult result = new(MatchingPassageStatus.Success, "doc",
            [P("rep", 1, 3) with { IsRepresentative = true }, P("x", 2, 1)], 5, 1, false, false, true);
        Assert.Equal(["x"], result.Additional.Select(p => p.ChunkId));
        Assert.Empty(MatchingPassageResult.Fail(MatchingPassageStatus.Forbidden, "doc").Passages);
    }
}
