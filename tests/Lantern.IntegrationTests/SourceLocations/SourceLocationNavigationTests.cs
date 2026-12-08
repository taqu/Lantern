using System.Net;
using System.Text.Json;
using Lantern.Core.DocumentPreview;
using Lantern.Core.Extraction;
using Lantern.Core.Search;
using Lantern.Infrastructure.Extraction;
using Lantern.Infrastructure.Search;
using Lantern.IntegrationTests.DocumentPreview;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Lantern.IntegrationTests.SourceLocations;

/// <summary>
/// Real fixture files indexed through the real extraction and chunking pipeline into a real
/// Lantern host (SQLite authorization, Document Access and Document Preview services). Only the
/// passage store is in memory.
/// </summary>
public sealed class NavigationFixture : IAsyncLifetime
{
    public PreviewTestSite Site { get; } = new();
    public Dictionary<string, (string DocumentId, IReadOnlyList<SearchChunk> Chunks)> Docs { get; } = [];

    private static readonly DocumentExtractionDispatcher Dispatcher = new(
        [new PdfExtractor(), new PptxExtractor(), new XlsxExtractor(), new GeneralTextExtractor(), new PlainTextExtractor(), new MarkdownExtractor()],
        new DocumentFormatDetector(), NullLogger<DocumentExtractionDispatcher>.Instance);

    public async Task InitializeAsync()
    {
        await Site.SeedCrawlersAsync();
        string temp = Path.Combine(Path.GetTempPath(), "lantern-ux6-nav-" + Guid.NewGuid().ToString("N"));
        SourceLocationFixtures.WriteAll(temp);
        IOptions<ChunkingOptions> options = Options.Create(new ChunkingOptions());
        StructureAwareChunker chunker = new(new TextChunkingService(options), options);
        foreach (string name in new[] { SourceLocationFixtures.PdfName, SourceLocationFixtures.PptxName, SourceLocationFixtures.XlsxName, SourceLocationFixtures.HlslCrlfName, SourceLocationFixtures.TxtName })
        {
            string documentId = await Site.AddFileAsync(name, await File.ReadAllBytesAsync(Path.Combine(temp, name)));
            ExtractedDocument doc = await Dispatcher.ExtractAsync(DocumentInput.FromFile(Site.PathOf(name)));
            IReadOnlyList<SearchChunk> chunks = chunker.Chunk(documentId, doc.Title, new Uri(Site.PathOf(name)).AbsoluteUri,
                Path.GetExtension(name), Site.AllowedCrawler.ToString(), "file", doc.Blocks);
            foreach (SearchChunk chunk in chunks) Site.Store.Add(chunk with { ModifiedAt = File.GetLastWriteTimeUtc(Site.PathOf(name)) });
            Docs[name] = (documentId, chunks);
        }
        try { Directory.Delete(temp, true); } catch { }
    }

    public Task DisposeAsync() => Site.DisposeAsync().AsTask();

    public (string DocumentId, SearchChunk Chunk) Find(string name, string text)
    {
        (string id, IReadOnlyList<SearchChunk> chunks) = Docs[name];
        return (id, chunks.Single(c => c.Content.Contains(text, StringComparison.Ordinal)));
    }
}

[Trait("Category", "Component")]
public sealed class SourceLocationNavigationTests(NavigationFixture fixture) : IClassFixture<NavigationFixture>
{
    private PreviewTestSite Site => fixture.Site;

    private async Task<DocumentPreviewInfo> PreviewAsync(string documentId, string chunkId)
    {
        DocumentPreviewResult result = await Site.Preview.GetPreviewAsync(new DocumentPreviewRequest(documentId, chunkId));
        Assert.True(result.IsSuccess, $"Expected success but got {result.Error}");
        return result.Preview!;
    }

    private static PreviewSection Match(DocumentPreviewInfo preview) => Assert.Single(preview.Sections, s => s.IsRepresentativePassage);

    [Fact]
    public async Task Pdf_NavigatesToThePhysicalPageNotThePrintedLabel()
    {
        (string id, SearchChunk chunk) = fixture.Find(SourceLocationFixtures.PdfName, SourceLocationFixtures.PdfPage9Token);
        DocumentPreviewInfo preview = await PreviewAsync(id, chunk.Id);
        Assert.Equal(DocumentPreviewKind.Pdf, preview.Kind);
        Assert.EndsWith("/open#page=9", preview.NativePreviewUrl); // physical page 9, printed label "4"
        Assert.Equal("4", preview.SourceLocation!.PageLabel);
        Assert.Equal("Page 9 · Printed page 4", Match(preview).SourceLocation!.ToLabel());
        // Extracted text stays available beside the native view.
        Assert.True(preview.Capabilities.CanViewExtractedText);
    }

    [Fact]
    public async Task Presentation_OpensTheSlideWithTitleAndSupportsSectionNavigation()
    {
        (string id, SearchChunk chunk) = fixture.Find(SourceLocationFixtures.PptxName, "indirectoverview");
        DocumentPreviewInfo preview = await PreviewAsync(id, chunk.Id);
        Assert.Equal((79, "間接光の概要"), (preview.SourceLocation!.StartSlide!.Value, preview.SourceLocation.SlideTitle));
        Assert.Contains(preview.Sections, s => s.SourceLocation?.StartSlide == 78);

        PreviewSection first = preview.Sections[0];
        DocumentPreviewResult previous = await Site.Preview.GetPreviewAsync(new DocumentPreviewRequest(id, Before: first.Ordinal));
        Assert.True(previous.IsSuccess);
        // Slide 5 is empty, so the passages before slide 78 are the real slides 75–77.
        Assert.All(previous.Preview!.Sections, s => Assert.True(s.SourceLocation!.StartSlide < 78));
    }

    [Fact]
    public async Task SourceCode_ReturnsOriginalLineNumbersForEveryDisplayedLine()
    {
        (string id, SearchChunk chunk) = fixture.Find(SourceLocationFixtures.HlslCrlfName, "float3 EvaluateLighting(");
        PreviewSection match = Match(await PreviewAsync(id, chunk.Id));
        string text = string.Concat(match.Content.Select(c => c.Text));
        string[] lines = text.Split('\n');
        Assert.NotNull(match.LineNumbers);
        Assert.Equal(lines.Length, match.LineNumbers!.Count);
        int fn = Array.FindIndex(lines, l => l.Contains("float3 EvaluateLighting("));
        Assert.Equal(128, match.LineNumbers[fn]);
        Assert.Equal(146, match.LineNumbers.Max());
        Assert.StartsWith("    Material material,", lines[fn + 1]); // indentation preserved
    }

    [Fact]
    public async Task Spreadsheet_ShowsOriginalRowNumbersAndRange()
    {
        (string id, SearchChunk chunk) = fixture.Find(SourceLocationFixtures.XlsxName, "cellrangetoken 12");
        PreviewSection match = Match(await PreviewAsync(id, chunk.Id));
        Assert.Equal("Lighting Data", match.SourceLocation!.SheetName);
        string[] lines = string.Concat(match.Content.Select(c => c.Text)).Split('\n');
        Assert.Equal(15, match.LineNumbers![Array.FindIndex(lines, l => l.Contains("cellrangetoken 15"))]);
        Assert.Equal(100, match.LineNumbers[Array.FindIndex(lines, l => l.Contains("columnAAvalue"))]);
        Assert.Null(match.LineNumbers[0]); // "[Lighting Data]" header is not a worksheet row
    }

    [Fact]
    public async Task LegacyPassagesFallBackToFlatMetadataWithoutAGutter()
    {
        string id = await Site.AddFileAsync("legacy.hlsl", "// legacy"u8.ToArray());
        Site.AddChunks(id, Site.AllowedCrawler, ".hlsl", 1, (_, c) => c with { Content = "a\nb", StartLine = 40, EndLine = 41 });
        PreviewSection match = Match(await PreviewAsync(id, ChunkIdentity.Generate(id, 0)));
        Assert.Equal("Lines 40–41", match.SourceLocation!.ToLabel());
        Assert.Null(match.LineNumbers);
    }

    [Fact]
    public async Task TamperedStoredLocationsAndSpansAreDiscarded()
    {
        string id = await Site.AddFileAsync("tampered.txt", "x"u8.ToArray());
        Site.AddChunks(id, Site.AllowedCrawler, ".txt", 2, (i, c) => c with
        {
            Content = "one\ntwo",
            SourceLocationVersion = 1,
            SourceLocation = i == 0
                ? new DocumentSourceLocation { Kind = SourceLocationKind.PdfPage, StartPage = -5, EndPage = int.MaxValue }
                : new DocumentSourceLocation { StartLine = 1, EndLine = 2, HeadingPath = ["<script>alert(1)</script>"], Anchor = "\" onmouseover=\"x" },
            SourceSpans = i == 0 ? [0, 99, 1] : [0, 2, 1],
        });
        DocumentPreviewInfo first = await PreviewAsync(id, ChunkIdentity.Generate(id, 0));
        PreviewSection invalid = Match(first);
        Assert.Null(invalid.SourceLocation);
        Assert.Null(invalid.LineNumbers);
        // Text values stay plain strings (rendered with encoding); unsafe anchors are dropped.
        PreviewSection second = Assert.Single(first.Sections, s => s.Ordinal == 1);
        Assert.Equal("<script>alert(1)</script>", second.SourceLocation!.HeadingPath![0]);
        Assert.Null(second.SourceLocation.Anchor);
        Assert.Equal([1, 2], second.LineNumbers!.Select(n => n!.Value));
    }

    [Fact]
    public async Task CrossDocumentChunkNavigationIsRejected()
    {
        (string pdfId, _) = fixture.Docs[SourceLocationFixtures.PdfName];
        (_, SearchChunk codeChunk) = fixture.Find(SourceLocationFixtures.HlslCrlfName, "float3 EvaluateLighting(");
        DocumentPreviewResult result = await Site.Preview.GetPreviewAsync(new DocumentPreviewRequest(pdfId, codeChunk.Id));
        Assert.Equal(DocumentPreviewError.InvalidRequest, result.Error);
    }

    [Fact]
    public async Task ClientSuppliedLocationParametersAreIgnoredAndCannotWidenAccess()
    {
        (string id, SearchChunk chunk) = fixture.Find(SourceLocationFixtures.HlslCrlfName, "float3 EvaluateLighting(");
        string baseUrl = PreviewTestSite.PreviewUrl(id, $"?chunkId={chunk.Id}");
        string plain = await Site.Client.GetStringAsync(baseUrl);
        string injected = await Site.Client.GetStringAsync(baseUrl +
            "&page=999999&startLine=-1&endLine=2147483647&sheet=..%2F..%2Fsecret&path=C%3A%5CWindows%5Cwin.ini&url=https%3A%2F%2Fevil.example%2F&anchor=%22%3E%3Cscript%3E");
        Assert.Equal(plain, injected);

        using JsonDocument json = JsonDocument.Parse(plain);
        JsonElement location = json.RootElement.GetProperty("sourceLocation");
        Assert.Equal("TextLineRange", location.GetProperty("kind").GetString());
        Assert.False(location.TryGetProperty("startPage", out _)); // nulls are omitted
        JsonElement match = json.RootElement.GetProperty("sections").EnumerateArray().Single(s => s.GetProperty("isRepresentativePassage").GetBoolean());
        Assert.Equal(JsonValueKind.Array, match.GetProperty("lineNumbers").ValueKind);
    }

    [Theory]
    [InlineData("chunkId=../../keys")]
    [InlineData("after=-1")]
    [InlineData("before=2147483647")]
    [InlineData("chunkId=x&after=1")]
    public async Task InvalidNavigationParametersAreRejected(string query)
    {
        (string id, _) = fixture.Docs[SourceLocationFixtures.TxtName];
        HttpResponseMessage response = await Site.Client.GetAsync(PreviewTestSite.PreviewUrl(id, "?" + query));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task RevokedAccessBlocksLocationNavigationImmediately()
    {
        string id = await Site.AddFileAsync("revoked.txt", "x"u8.ToArray());
        Site.AddChunks(id, Site.AllowedCrawler, ".txt", 1, (_, c) => c with
        {
            SourceLocationVersion = 1,
            SourceLocation = new DocumentSourceLocation { StartLine = 3, EndLine = 4 },
        });
        string url = PreviewTestSite.PreviewUrl(id, $"?chunkId={ChunkIdentity.Generate(id, 0)}");
        Assert.Equal(HttpStatusCode.OK, (await Site.Client.GetAsync(url)).StatusCode);
        await Site.SetCrawlerAccessAsync(Site.AllowedCrawler, false);
        try
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await Site.Client.GetAsync(url)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await Site.Client.GetAsync(PreviewTestSite.OpenUrl(id))).StatusCode);
        }
        finally
        {
            await Site.SetCrawlerAccessAsync(Site.AllowedCrawler, true);
        }
    }

    [Fact]
    public async Task DeletedSourceFileMakesTheLocationUnavailable()
    {
        string id = await Site.AddFileAsync("deleted.txt", "x"u8.ToArray());
        Site.AddChunks(id, Site.AllowedCrawler, ".txt", 1, (_, c) => c with { SourceLocationVersion = 1, SourceLocation = new DocumentSourceLocation { StartLine = 1 } });
        File.Delete(Site.PathOf("deleted.txt"));
        DocumentPreviewResult result = await Site.Preview.GetPreviewAsync(new DocumentPreviewRequest(id, ChunkIdentity.Generate(id, 0)));
        Assert.False(result.IsSuccess);
    }

    [Fact]
    public async Task StaleSourceKeepsTheIndexedLocationAndSaysSo()
    {
        string id = await Site.AddFileAsync("changed.txt", "x"u8.ToArray());
        Site.AddChunks(id, Site.AllowedCrawler, ".txt", 1, (_, c) => c with
        {
            ModifiedAt = DateTimeOffset.UtcNow.AddDays(-2),
            SourceLocationVersion = 1,
            SourceLocation = new DocumentSourceLocation { StartLine = 7, EndLine = 9 },
        });
        DocumentPreviewInfo preview = await PreviewAsync(id, ChunkIdentity.Generate(id, 0));
        Assert.True(preview.ContentMayBeStale);
        Assert.Equal("Lines 7–9", preview.SourceLocation!.ToLabel());
    }
}
