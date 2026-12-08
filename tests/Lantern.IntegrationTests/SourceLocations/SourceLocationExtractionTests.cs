using Lantern.Core.Extraction;
using Lantern.Core.Search;
using Lantern.Infrastructure.Extraction;
using Lantern.Infrastructure.Search;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Lantern.IntegrationTests.SourceLocations;

/// <summary>Writes the UX-6 fixtures once per test class into a temporary directory.</summary>
public sealed class SourceLocationFixtureDirectory : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lantern-ux6-" + Guid.NewGuid().ToString("N"));
    public SourceLocationFixtureDirectory() => SourceLocationFixtures.WriteAll(Path);
    public string File(string name) => System.IO.Path.Combine(Path, name);
    public void Dispose() { try { Directory.Delete(Path, recursive: true); } catch { } }
}

/// <summary>
/// Verifies source locations end to end through the real extractors and chunker against the
/// deterministic fixtures. Expected positions are the actual positions in each source document.
/// </summary>
[Trait("Category", "Component")]
public sealed class SourceLocationExtractionTests(SourceLocationFixtureDirectory fixtures) : IClassFixture<SourceLocationFixtureDirectory>
{
    private static readonly IDocumentExtractor[] Extractors =
    [
        new PlainTextExtractor(), new MarkdownExtractor(), new HtmlExtractor(), new PdfExtractor(), new DocxExtractor(),
        new DocExtractor(), new XlsxExtractor(), new XlsExtractor(), new PptxExtractor(), new PptExtractor(),
        new OdtExtractor(), new OdsExtractor(), new OdpExtractor(), new GeneralTextExtractor(),
    ];

    private static readonly DocumentExtractionDispatcher Dispatcher =
        new(Extractors, new DocumentFormatDetector(), NullLogger<DocumentExtractionDispatcher>.Instance);

    private async Task<(ExtractedDocument Doc, IReadOnlyList<SearchChunk> Chunks)> ProcessAsync(string name, string sourceType = "file")
    {
        string path = fixtures.File(name);
        ExtractedDocument doc = await Dispatcher.ExtractAsync(DocumentInput.FromFile(path));
        IOptions<ChunkingOptions> options = Options.Create(new ChunkingOptions());
        StructureAwareChunker chunker = new(new TextChunkingService(options), options);
        IReadOnlyList<SearchChunk> chunks = chunker.Chunk("doc", doc.Title, "file:///x", System.IO.Path.GetExtension(name), "src", sourceType, doc.Blocks);
        Assert.All(chunks, c => Assert.Equal(SourceLocationSchema.CurrentVersion, c.SourceLocationVersion));
        return (doc, chunks);
    }

    private static SearchChunk ChunkContaining(IReadOnlyList<SearchChunk> chunks, string text) =>
        Assert.Single(chunks, c => c.Content.Contains(text, StringComparison.Ordinal));

    /// <summary>Original line (or row) number of the content line containing <paramref name="text"/>.</summary>
    private static int? LineOf(SearchChunk chunk, string text)
    {
        string[] lines = chunk.Content.Split('\n');
        IReadOnlyList<SourceLineSpan>? spans = SourceLineSpan.Unpack(chunk.SourceSpans, lines.Length);
        Assert.NotNull(spans);
        int?[] numbers = SourceLineSpan.ToLineNumbers(spans, lines.Length);
        int index = Array.FindIndex(lines, l => l.Contains(text, StringComparison.Ordinal));
        Assert.True(index >= 0, $"'{text}' not found");
        return numbers[index];
    }

    // ── PDF ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Pdf_PhysicalPagesSurviveEmptyPagesAndKeepPrintedLabelsSeparately()
    {
        (ExtractedDocument doc, IReadOnlyList<SearchChunk> chunks) = await ProcessAsync(SourceLocationFixtures.PdfName);

        Assert.DoesNotContain(doc.Blocks, b => b.PageNumber == 3); // page 3 has no text
        Assert.Contains(doc.Blocks, b => b.PageNumber == 4 && b.Text.Contains("Physical page 4"));

        DocumentSourceLocation page9 = ChunkContaining(chunks, SourceLocationFixtures.PdfPage9Token).SourceLocation!;
        Assert.Equal(SourceLocationKind.PdfPage, page9.Kind);
        Assert.Equal((9, 9), (page9.StartPage, page9.EndPage));
        Assert.Equal("4", page9.PageLabel);
        Assert.Equal("Page 9 · Printed page 4", page9.ToLabel());

        DocumentSourceLocation page12 = ChunkContaining(chunks, "Physical page 12").SourceLocation!;
        Assert.Equal((12, "7"), (page12.StartPage!.Value, page12.PageLabel));
        Assert.Equal("ii", ChunkContaining(chunks, "Physical page 2 ").SourceLocation!.PageLabel);

        // A paragraph that continues on the next page stays split at the page boundary:
        // each part keeps its own physical page; no chunk claims a page it does not contain.
        Assert.Equal(10, ChunkContaining(chunks, "on the next page").SourceLocation!.StartPage);
        Assert.All(chunks, c => Assert.Equal(c.SourceLocation!.StartPage, c.SourceLocation.EndPage));
    }

    // ── PPTX ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task Pptx_UsesPresentationOrderNotPartNamesAndKeepsEmptyAndHiddenSlidePositions()
    {
        (ExtractedDocument doc, IReadOnlyList<SearchChunk> chunks) = await ProcessAsync(SourceLocationFixtures.PptxName);

        Assert.Equal(SourceLocationFixtures.PptxSlideCount, doc.Metadata.SlideCount);
        DocumentSourceLocation s79 = ChunkContaining(chunks, "indirectoverview").SourceLocation!;
        Assert.Equal((79, "間接光の概要"), (s79.StartSlide!.Value, s79.SlideTitle));
        Assert.Equal("Slide 79 · 間接光の概要", s79.ToLabel());

        // Slide 5 is empty: slide 6 keeps number 6 (no renumbering after empty slides).
        Assert.Equal(6, ChunkContaining(chunks, "slidetoken006").SourceLocation!.StartSlide);
        Assert.DoesNotContain(chunks, c => c.SourceLocation?.StartSlide == 5);
        // Hidden slide 7 keeps its position.
        Assert.Equal(7, ChunkContaining(chunks, "hiddenslideseven").SourceLocation!.StartSlide);
        for (int slide = 1; slide <= 80; slide++)
        {
            if (slide is 5 or 7 or 79) continue;
            Assert.Equal(slide, ChunkContaining(chunks, $"slidetoken{slide:000}").SourceLocation!.StartSlide);
        }
    }

    // ── DOCX / ODT ─────────────────────────────────────────────────────────

    [Fact]
    public async Task Docx_UsesLogicalHeadingHierarchyAndNeverInventsPages()
    {
        (ExtractedDocument doc, IReadOnlyList<SearchChunk> chunks) = await ProcessAsync(SourceLocationFixtures.DocxName);

        ExtractedBlock probe = Assert.Single(doc.Blocks, b => b.Text.Contains("lightprobedocx"));
        Assert.Equal(["Rendering", "Lighting", "Light Probe"], probe.HeadingPath!);
        ExtractedBlock table = Assert.Single(doc.Blocks, b => b.Type == BlockType.Table);
        Assert.Equal(["Rendering", "Lighting", "Light Probe"], table.HeadingPath!);
        // The repeated heading "Overview" is distinguished by its parent.
        Assert.Equal(["Rendering", "Overview"], Assert.Single(doc.Blocks, b => b.Text.Contains("overviewone")).HeadingPath!);
        Assert.Equal(["Tools", "Overview"], Assert.Single(doc.Blocks, b => b.Text.Contains("overviewtwo")).HeadingPath!);

        Assert.All(doc.Blocks, b => Assert.Null(b.PageNumber));
        Assert.All(chunks, c => Assert.Null(c.SourceLocation?.StartPage));
        Assert.Equal(SourceLocationKind.DocumentSection, chunks[0].SourceLocation!.Kind);
    }

    [Fact]
    public async Task Odt_UsesOutlineLevels()
    {
        (ExtractedDocument doc, _) = await ProcessAsync(SourceLocationFixtures.OdtName);
        Assert.Equal(["Rendering", "Lighting", "Light Probe"], Assert.Single(doc.Blocks, b => b.Text.Contains("odtprobetoken")).HeadingPath!);
        Assert.Equal(["Tools"], Assert.Single(doc.Blocks, b => b.Text.Contains("ODT tools")).HeadingPath!);
    }

    // ── Spreadsheets ───────────────────────────────────────────────────────

    [Fact]
    public async Task Xlsx_KeepsOriginalRowsAndColumnsForSparseSheets()
    {
        (ExtractedDocument doc, IReadOnlyList<SearchChunk> chunks) = await ProcessAsync(SourceLocationFixtures.XlsxName);

        Assert.Equal(["概要", "Lighting Data"], doc.Metadata.WorksheetNames!);
        SearchChunk sheet = ChunkContaining(chunks, "cellrangetoken 12");
        Assert.Equal("Lighting Data", sheet.SourceLocation!.SheetName);
        for (int row = 12; row <= 18; row++)
            Assert.Equal(row, LineOf(sheet, $"cellrangetoken {row}"));
        // Rows 2–11 and 19–99 are empty: the far row is still row 100, not row 9.
        Assert.Equal(100, LineOf(sheet, "columnAAvalue"));

        ExtractedBlock block = Assert.Single(doc.Blocks, b => b.SheetName == "Lighting Data");
        BlockLineMap map = block.LineMap!;
        int probeLine = Array.FindIndex(block.Text.Split('\n'), l => l.Contains("probe12"));
        Assert.Equal((2, 4), (map.FirstColumns![probeLine], map.LastColumns![probeLine])); // B..D
        int farLine = Array.FindIndex(block.Text.Split('\n'), l => l.Contains("columnAAvalue"));
        Assert.Equal((27, 53), (map.FirstColumns[farLine], map.LastColumns![farLine])); // AA..BA

        Assert.Equal("Lighting Data · A1:BA100", sheet.SourceLocation.ToLabel());
        Assert.Equal("概要 · A1", ChunkContaining(chunks, "overviewsheet").SourceLocation!.ToLabel());
    }

    [Fact]
    public async Task Ods_UsesLogicalRowsAndColumnsAcrossRepeatedRowsAndCells()
    {
        (ExtractedDocument doc, IReadOnlyList<SearchChunk> chunks) = await ProcessAsync(SourceLocationFixtures.OdsName);
        SearchChunk chunk = Assert.Single(chunks);
        Assert.Equal("計測 Sheet", chunk.SourceLocation!.SheetName);
        Assert.Equal(1, LineOf(chunk, "Header"));
        Assert.Equal(11, LineOf(chunk, "odsrowtoken"));
        Assert.Equal(12, LineOf(chunk, "repeated"));     // first of five repeated rows (12–16)
        Assert.Equal(17, LineOf(chunk, "odscolumntoken"));
        ExtractedBlock block = Assert.Single(doc.Blocks);
        int line = Array.FindIndex(block.Text.Split('\n'), l => l.Contains("odscolumntoken"));
        Assert.Equal(5, block.LineMap!.FirstColumns![line]); // column E after four repeated empty cells
    }

    // ── Source code ────────────────────────────────────────────────────────

    [Theory]
    [InlineData(SourceLocationFixtures.HlslLfName)]
    [InlineData(SourceLocationFixtures.HlslCrlfName)]
    public async Task SourceCode_KeepsOriginalLineNumbersForLfCrlfBomBlankLinesAndSplitLines(string name)
    {
        (_, IReadOnlyList<SearchChunk> chunks) = await ProcessAsync(name);

        SearchChunk function = ChunkContaining(chunks, "float3 EvaluateLighting(");
        Assert.Equal(SourceLocationFixtures.HlslFunctionStartLine, LineOf(function, "float3 EvaluateLighting("));
        Assert.Equal(133, LineOf(function, "EvaluateLightProbeSH(material.normal)"));
        Assert.Equal(135, LineOf(function, "EvaluateBRDF"));   // after the blank line 134
        Assert.Equal(2, LineOf(function, "間接光の計算"));      // Unicode line; BOM does not shift numbering
        // The closing brace of the function is line 146.
        string[] lines = function.Content.Split('\n');
        int?[] numbers = SourceLineSpan.ToLineNumbers(SourceLineSpan.Unpack(function.SourceSpans, lines.Length)!, lines.Length);
        Assert.Equal(SourceLocationFixtures.HlslFunctionEndLine, numbers.Max());
        Assert.Equal(SourceLocationFixtures.HlslFunctionEndLine, function.SourceLocation!.EndLine);

        // The 170th line is longer than a chunk: every piece that contains only that line says line 170.
        List<SearchChunk> longPieces = chunks.Where(c => c.Content.Contains("Longline sentence 1")).ToList();
        Assert.True(longPieces.Count >= 2);
        Assert.Contains(longPieces, c => c.SourceLocation is { StartLine: 170, EndLine: 170 });
        Assert.All(longPieces, c => Assert.InRange(c.SourceLocation!.StartLine!.Value, 149, 170));
    }

    [Fact]
    public async Task SourceCode_LfAndCrlfVariantsProduceIdenticalLocations()
    {
        (_, IReadOnlyList<SearchChunk> lf) = await ProcessAsync(SourceLocationFixtures.HlslLfName);
        (_, IReadOnlyList<SearchChunk> crlf) = await ProcessAsync(SourceLocationFixtures.HlslCrlfName);
        Assert.Equal(lf.Select(c => c.SourceLocation), crlf.Select(c => c.SourceLocation));
        Assert.Equal(lf.Select(c => string.Join(",", c.SourceSpans ?? [])), crlf.Select(c => string.Join(",", c.SourceSpans ?? [])));
    }

    // ── Plain text / Markdown / HTML ───────────────────────────────────────

    [Fact]
    public async Task PlainText_LineNumbersSurviveBlankLineCollapsingAndTrimming()
    {
        (ExtractedDocument doc, IReadOnlyList<SearchChunk> chunks) = await ProcessAsync(SourceLocationFixtures.TxtName);
        ExtractedBlock target = Assert.Single(doc.Blocks, b => b.Text.Contains("textlinetoken"));
        Assert.Equal((20, 22), (target.StartLine, target.EndLine));
        Assert.Equal((10, 10), (Assert.Single(doc.Blocks, b => b.Text.Contains("混在")).StartLine, 10));
        SearchChunk chunk = Assert.Single(chunks);
        Assert.Equal(21, LineOf(chunk, "日本語"));
        Assert.Equal(24, LineOf(chunk, "Final line."));
    }

    [Fact]
    public async Task Markdown_HeadingPathsAndOriginalLineRanges()
    {
        (ExtractedDocument doc, _) = await ProcessAsync(SourceLocationFixtures.MarkdownName);
        ExtractedBlock probe = Assert.Single(doc.Blocks, b => b.Text.Contains("mdprobetoken"));
        Assert.Equal((10, 11), (probe.StartLine, probe.EndLine));
        Assert.Equal(["Rendering", "Lighting", "Light Probe"], probe.HeadingPath!);

        // A "#" line inside a code fence does not change the heading path.
        ExtractedBlock code = Assert.Single(doc.Blocks, b => b.Text.Contains("float3 sh"));
        Assert.Equal(["Rendering", "Lighting", "Light Probe"], code.HeadingPath!);

        // The repeated heading "Lighting" starts a new section after three blank lines.
        ExtractedBlock repeat = Assert.Single(doc.Blocks, b => b.Text.Contains("mdrepeattoken"));
        Assert.Equal(["Rendering", "Lighting"], repeat.HeadingPath!);
        Assert.Equal((22, 22), (repeat.StartLine, repeat.EndLine));
        Assert.Equal(26, Assert.Single(doc.Blocks, b => b.Text == "Tools paragraph.").StartLine);
        // Explicit anchors in Markdown are not exposed: their rendering semantics are unknown.
        Assert.All(doc.Blocks, b => Assert.Null(b.Anchor));
    }

    [Fact]
    public async Task Html_UsesRealAnchorsOnlyAndRejectsUnsafeOnes()
    {
        (ExtractedDocument doc, IReadOnlyList<SearchChunk> chunks) = await ProcessAsync(SourceLocationFixtures.HtmlName, sourceType: "web");
        ExtractedBlock probe = Assert.Single(doc.Blocks, b => b.Text.Contains("htmlprobetoken"));
        Assert.Equal(["Rendering", "Lighting", "Light Probes"], probe.HeadingPath!);
        Assert.Equal("light-probes", probe.Anchor);

        // "Shadows" has no id: its text uses the enclosing section's real anchor, never a generated one.
        ExtractedBlock shadows = Assert.Single(doc.Blocks, b => b.Text.Contains("htmlshadowtoken"));
        Assert.Equal(["Rendering", "Lighting", "Shadows"], shadows.HeadingPath!);
        Assert.Equal("lighting", shadows.Anchor);

        Assert.Equal("lighting-2", Assert.Single(doc.Blocks, b => b.Text.Contains("htmlrepeattoken")).Anchor);
        ExtractedBlock unsafeBlock = Assert.Single(doc.Blocks, b => b.Text.Contains("htmlunsafetoken"));
        Assert.DoesNotContain("onmouseover", unsafeBlock.Anchor ?? "");
        Assert.All(doc.Blocks, b => Assert.True(b.Anchor == null || DocumentSourceLocation.IsValidAnchor(b.Anchor)));
        Assert.All(chunks, c => Assert.Equal(SourceLocationKind.WebSection, c.SourceLocation!.Kind));
    }

    // ── Embedding input is unchanged ───────────────────────────────────────

    [Fact]
    public async Task LocationMetadataNeverEntersEmbeddedFields()
    {
        // The embedder template is title + sectionTitle + content; location values must not be added to them.
        (_, IReadOnlyList<SearchChunk> pdf) = await ProcessAsync(SourceLocationFixtures.PdfName);
        SearchChunk page9 = ChunkContaining(pdf, SourceLocationFixtures.PdfPage9Token);
        Assert.DoesNotContain("Page 9", page9.Content);
        Assert.DoesNotContain("Printed", page9.Content);
        Assert.Null(page9.SectionTitle);

        (_, IReadOnlyList<SearchChunk> code) = await ProcessAsync(SourceLocationFixtures.HlslLfName);
        Assert.All(code, c => Assert.DoesNotContain("Lines ", c.Content));
    }
}
