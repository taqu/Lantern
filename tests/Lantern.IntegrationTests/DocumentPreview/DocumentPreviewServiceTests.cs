using System.Net;
using System.Text.Json;
using Lantern.Core.DocumentPreview;
using Lantern.Core.Search;

namespace Lantern.IntegrationTests.DocumentPreview;

/// <summary>Deterministic fixtures shared by the default-configuration preview tests (UX-5 §52).</summary>
public sealed class PreviewFixture : IAsyncLifetime
{
    public PreviewTestSite Site { get; } = new();
    public string PdfId { get; private set; } = "";
    public string PptxId { get; private set; } = "";
    public string HlslId { get; private set; } = "";
    public string XlsxId { get; private set; } = "";
    public string MaliciousId { get; private set; } = "";
    public string JapaneseId { get; private set; } = "";
    public string BlockedId { get; private set; } = "";
    public string StaleId { get; private set; } = "";
    public string WebId { get; private set; } = "";

    public const string HlslSource = "float3 EvaluateLighting(\n    Material material,\n    Light light)\n{\n    return EvaluateBRDF(material, light);\n}";
    public const string MaliciousContent = "<script>alert('x')</script><svg onload=alert(1)><img src=https://evil.example/x.png> [link](javascript:alert(1))";

    public async Task InitializeAsync()
    {
        await Site.SeedCrawlersAsync();

        // Fixture A: PDF, relevant passage on page 9.
        PdfId = await Site.AddFileAsync("report.pdf", [0x25, 0x50, 0x44, 0x46, 0x2D]);
        Site.AddChunks(PdfId, Site.AllowedCrawler, ".pdf", 12, (i, c) => c with
        {
            PageNumber = i + 1,
            Content = i == 8 ? "Indirect lighting uses a Light Probe on page nine." : $"Page {i + 1} text."
        });

        // Fixture B: presentation, relevant slide 79 of 80.
        PptxId = await Site.AddFileAsync("CEDEC2012.pptx", [0x50, 0x4B, 0x03, 0x04]);
        Site.AddChunks(PptxId, Site.AllowedCrawler, ".pptx", 80, (i, c) => c with
        {
            SlideNumber = i + 1,
            SectionTitle = i == 78 ? "間接光の概要" : null,
            Content = i == 78 ? "間接光の概要\n\nそもそも間接光って何？\n\n光源から一度以上物体に反射して届く光" : $"Slide {i + 1}"
        });

        // Fixture C: Japanese technical document.
        JapaneseId = await Site.AddFileAsync("間接光.docx", [0x50, 0x4B, 0x03, 0x04]);
        Site.AddChunks(JapaneseId, Site.AllowedCrawler, ".docx", 1, (_, c) => c with
        {
            Title = "間接光",
            Content = "間接光の概要\n\n背景以外のオブジェクトには Light Probe を用いる。\n\n光源から一度以上物体に反射して届く光。"
        });

        // Fixture D: source code with original line numbers.
        HlslId = await Site.AddFileAsync("lighting.hlsl", "// shader"u8.ToArray());
        Site.AddChunks(HlslId, Site.AllowedCrawler, ".hlsl", 3, (i, c) => c with
        {
            Content = i == 1 ? HlslSource : $"// block {i}",
            StartLine = i == 1 ? 128 : i * 10 + 1,
            EndLine = i == 1 ? 133 : i * 10 + 5
        });

        // Fixture E: multi-sheet workbook.
        XlsxId = await Site.AddFileAsync("workbook.xlsx", [0x50, 0x4B, 0x03, 0x04]);
        Site.AddChunks(XlsxId, Site.AllowedCrawler, ".xlsx", 2, (i, c) => c with
        {
            SheetName = i == 0 ? "Rendering" : "Shadows",
            Content = i == 0 ? "R1: Parameter | Value\nR2: Light intensity | 1.0" : "R1: Shadow resolution | 2048"
        });

        // Fixture F: restricted (crawler without document access).
        BlockedId = await Site.AddFileAsync("restricted.txt", "secret"u8.ToArray(), Site.BlockedCrawler, Site.BlockedRoot);
        Site.AddChunks(BlockedId, Site.BlockedCrawler, ".txt", 2, (_, c) => c with { Content = "restricted content" });

        // Fixture G: malicious content.
        MaliciousId = await Site.AddFileAsync("malicious.md", "# x"u8.ToArray());
        Site.AddChunks(MaliciousId, Site.AllowedCrawler, ".md", 1, (_, c) => c with { Content = MaliciousContent });

        // Stale: indexed modification time differs from the file on disk.
        StaleId = await Site.AddFileAsync("stale.txt", "changed"u8.ToArray());
        Site.AddChunks(StaleId, Site.AllowedCrawler, ".txt", 1, (_, c) => c with { ModifiedAt = DateTimeOffset.UtcNow.AddDays(-3) });

        WebId = await Site.AddWebPageAsync("https://intranet.example/rendering");
        Site.AddChunks(WebId, Site.WebCrawler, ".html", 2, sourceType: "web", uri: "https://intranet.example/rendering");
    }

    public Task DisposeAsync() => Site.DisposeAsync().AsTask();

    public static string Chunk(string documentId, int ordinal) => ChunkIdentity.Generate(documentId, ordinal);
}

[Trait("Category", "Component")]
public sealed class DocumentPreviewServiceTests(PreviewFixture fixture) : IClassFixture<PreviewFixture>
{
    private PreviewTestSite Site => fixture.Site;

    [Fact]
    public async Task IndexTimeout_ReturnsGatewayTimeout()
    {
        await using PreviewTestSite site = new();
        await site.SeedCrawlersAsync();
        string id = await site.AddFileAsync("slow.txt", "Pending indexed content"u8.ToArray());
        site.Store.Timeout = true;

        using HttpResponseMessage response = await site.Client.GetAsync(PreviewTestSite.PreviewUrl(id));

        Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode);
    }

    private async Task<DocumentPreviewInfo> PreviewAsync(DocumentPreviewRequest request)
    {
        DocumentPreviewResult result = await Site.Preview.GetPreviewAsync(request);
        Assert.True(result.IsSuccess, $"Expected success but got {result.Error}");
        return result.Preview!;
    }

    private async Task<DocumentPreviewError?> ErrorAsync(DocumentPreviewRequest request) =>
        (await Site.Preview.GetPreviewAsync(request)).Error;

    // ── Fixture A: PDF ───────────────────────────────────────────────────────

    [Fact]
    public async Task Pdf_OpensRepresentativePageNativelyWithSurroundingText()
    {
        DocumentPreviewInfo preview = await PreviewAsync(new(fixture.PdfId, PreviewFixture.Chunk(fixture.PdfId, 8), HighlightQuery: "light probe"));

        Assert.Equal(DocumentPreviewKind.Pdf, preview.Kind);
        Assert.EndsWith("/open#page=9", preview.NativePreviewUrl);
        Assert.StartsWith("/documents/", preview.NativePreviewUrl);
        Assert.Equal(9, preview.SourceLocation?.PageNumber);
        Assert.Equal([7, 8, 9], preview.Sections.Select(s => s.Ordinal));
        PreviewSection match = Assert.Single(preview.Sections, s => s.IsRepresentativePassage);
        Assert.Equal(9, match.SourceLocation?.PageNumber);
        // "Indirect lighting uses a Light Probe…": literal, case-insensitive matches only.
        Assert.Equal(["light", "Light", "Probe"], match.Content.Where(s => s.IsHighlighted).Select(s => s.Text));
        Assert.True(preview.HasPreviousSection);
        Assert.True(preview.HasNextSection);
        Assert.True(preview.Capabilities.CanViewOriginal);
        Assert.Equal(ExtractedTextState.Available, preview.ExtractedText);
    }

    [Fact]
    public async Task Pdf_WithoutRepresentativeChunk_OpensWithoutPageFragmentAndStartsAtBeginning()
    {
        DocumentPreviewInfo preview = await PreviewAsync(new(fixture.PdfId));
        Assert.EndsWith("/open", preview.NativePreviewUrl);
        Assert.Null(preview.SourceLocation);
        Assert.Equal([0, 1, 2], preview.Sections.Select(s => s.Ordinal));
        Assert.DoesNotContain(preview.Sections, s => s.IsRepresentativePassage);
        Assert.False(preview.HasPreviousSection);
    }

    // ── Fixture B: presentation ──────────────────────────────────────────────

    [Fact]
    public async Task Presentation_PreservesSlideNumbersAndNavigatesWithinDocument()
    {
        DocumentPreviewInfo preview = await PreviewAsync(new(fixture.PptxId, PreviewFixture.Chunk(fixture.PptxId, 78), HighlightQuery: "間接光"));

        Assert.Equal(DocumentPreviewKind.ExtractedText, preview.Kind);
        Assert.Null(preview.NativePreviewUrl);
        Assert.Equal(79, preview.SourceLocation?.SlideNumber);
        Assert.Equal([78, 79, 80], preview.Sections.Select(s => s.SourceLocation?.SlideNumber));
        PreviewSection match = Assert.Single(preview.Sections, s => s.IsRepresentativePassage);
        Assert.Equal("間接光の概要", match.Heading);
        Assert.Equal(2, match.Content.Count(s => s.IsHighlighted && s.Text == "間接光"));
        Assert.True(preview.HasPreviousSection);
        Assert.False(preview.HasNextSection); // slide 80 is the last slide

        DocumentPreviewInfo previous = await PreviewAsync(new(fixture.PptxId, Before: 77));
        Assert.Equal([75, 76, 77], previous.Sections.Select(s => s.SourceLocation?.SlideNumber));
        Assert.DoesNotContain(previous.Sections, s => s.IsRepresentativePassage);
        Assert.True(previous.HasPreviousSection);
    }

    [Fact]
    public async Task Navigation_StopsAtDocumentBoundaries()
    {
        DocumentPreviewInfo first = await PreviewAsync(new(fixture.PptxId, Before: 2));
        Assert.Equal([0, 1], first.Sections.Select(s => s.Ordinal));
        Assert.False(first.HasPreviousSection);

        DocumentPreviewInfo afterLast = await PreviewAsync(new(fixture.PptxId, After: 79));
        Assert.Empty(afterLast.Sections);
        Assert.False(afterLast.HasNextSection);

        DocumentPreviewInfo next = await PreviewAsync(new(fixture.PptxId, After: 2));
        Assert.Equal([3, 4, 5], next.Sections.Select(s => s.Ordinal));
    }

    // ── Fixture C/D/E ────────────────────────────────────────────────────────

    [Fact]
    public async Task JapaneseDocument_RendersUnicodeAndHighlightsMixedLanguageTerms()
    {
        DocumentPreviewInfo preview = await PreviewAsync(new(fixture.JapaneseId, PreviewFixture.Chunk(fixture.JapaneseId, 0), HighlightQuery: "Light Probe 光源"));
        PreviewSection section = Assert.Single(preview.Sections);
        Assert.Equal("間接光の概要\n\n背景以外のオブジェクトには Light Probe を用いる。\n\n光源から一度以上物体に反射して届く光。",
            string.Concat(section.Content.Select(c => c.Text)));
        Assert.Equal(["Light", "Probe", "光源"], section.Content.Where(c => c.IsHighlighted).Select(c => c.Text));
        Assert.Equal("間接光", preview.Title);
    }

    [Fact]
    public async Task SourceCode_PreservesIndentationAndOriginalLineNumbers()
    {
        DocumentPreviewInfo preview = await PreviewAsync(new(fixture.HlslId, PreviewFixture.Chunk(fixture.HlslId, 1)));
        Assert.Equal(DocumentPreviewKind.SourceCode, preview.Kind);
        PreviewSection match = Assert.Single(preview.Sections, s => s.IsRepresentativePassage);
        Assert.Equal(PreviewFixture.HlslSource, string.Concat(match.Content.Select(c => c.Text)));
        Assert.Equal("Lines 128\u2013133", match.SourceLocation?.ToLabel());
    }

    [Fact]
    public async Task Spreadsheet_PreservesWorksheetNamesAndRowReferences()
    {
        DocumentPreviewInfo preview = await PreviewAsync(new(fixture.XlsxId));
        Assert.Equal(["Rendering", "Shadows"], preview.Sections.Select(s => s.SourceLocation?.SheetName));
        Assert.Contains("R2: Light intensity | 1.0", string.Concat(preview.Sections[0].Content.Select(c => c.Text)));
        Assert.Null(preview.NativePreviewUrl);
    }

    [Fact]
    public async Task MissingLocationMetadata_IsNotInvented()
    {
        DocumentPreviewInfo preview = await PreviewAsync(new(fixture.MaliciousId));
        Assert.All(preview.Sections, s => Assert.Null(s.SourceLocation));
        Assert.Null(preview.SourceLocation);
    }

    // ── Fixture G: malicious content ─────────────────────────────────────────

    [Fact]
    public async Task MaliciousContent_IsReturnedAsInertText()
    {
        DocumentPreviewInfo preview = await PreviewAsync(new(fixture.MaliciousId, HighlightQuery: "script"));
        PreviewSection section = Assert.Single(preview.Sections);
        Assert.Equal(PreviewFixture.MaliciousContent, string.Concat(section.Content.Select(c => c.Text)));
        Assert.Equal(DocumentPreviewKind.ExtractedText, preview.Kind);
        Assert.Null(preview.NativePreviewUrl);
    }

    // ── Identity and ownership ───────────────────────────────────────────────

    [Fact]
    public async Task ChunkOfAnotherDocument_IsRejected()
    {
        Assert.Equal(DocumentPreviewError.InvalidRequest,
            await ErrorAsync(new(fixture.PdfId, PreviewFixture.Chunk(fixture.PptxId, 78))));
        // A chunk of a restricted document cannot be read through an authorized document either.
        Assert.Equal(DocumentPreviewError.InvalidRequest,
            await ErrorAsync(new(fixture.PdfId, PreviewFixture.Chunk(fixture.BlockedId, 0))));
    }

    [Fact]
    public async Task UnknownChunk_FallsBackToDocumentStartWithoutRepresentativeMarker()
    {
        DocumentPreviewInfo preview = await PreviewAsync(new(fixture.PdfId, new string('a', 64)));
        Assert.Equal(0, preview.Sections[0].Ordinal);
        Assert.DoesNotContain(preview.Sections, s => s.IsRepresentativePassage);
    }

    [Theory]
    [InlineData("not-hex", null, null)]
    [InlineData("ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789", null, null)]
    [InlineData(null, -1, null)]
    [InlineData(null, 1_000_001, null)]
    [InlineData(null, null, 0)]
    [InlineData(null, 3, 5)]
    public async Task MalformedNavigationParameters_AreRejected(string? chunkId, int? after, int? before)
    {
        Assert.Equal(DocumentPreviewError.InvalidRequest,
            await ErrorAsync(new(fixture.PdfId, chunkId, after, before)));
    }

    [Theory]
    [InlineData("C:\\Windows\\win.ini")]
    [InlineData("../../../../etc/passwd")]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("\\\\server\\share\\secret.docx")]
    [InlineData("https://evil.example/")]
    [InlineData("0000000000000000000000000000000000000000000000000000000000000000")]
    public async Task ArbitraryPathsUrlsAndUnknownIds_AreNotFound(string documentId)
    {
        int before = Site.Store.Requests;
        Assert.Equal(DocumentPreviewError.NotFound, await ErrorAsync(new(documentId)));
        Assert.Equal(before, Site.Store.Requests);
    }

    // ── Authorization ────────────────────────────────────────────────────────

    [Fact]
    public async Task RestrictedSource_IsForbiddenBeforeAnyContentIsRead()
    {
        int before = Site.Store.Requests;
        Assert.Equal(DocumentPreviewError.Forbidden, await ErrorAsync(new(fixture.BlockedId, PreviewFixture.Chunk(fixture.BlockedId, 0))));
        Assert.Equal(DocumentPreviewError.Forbidden, await ErrorAsync(new(fixture.BlockedId, After: 0)));
        Assert.Equal(before, Site.Store.Requests);
    }

    [Fact]
    public async Task WebContent_RequiresExplicitOptIn()
    {
        int before = Site.Store.Requests;
        using HttpResponseMessage response = await Site.Client.GetAsync(PreviewTestSite.PreviewUrl(fixture.WebId));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(before, Site.Store.Requests);
    }

    [Fact]
    public async Task DeletedSourceFile_IsNotFoundEvenThoughIndexEntriesRemain()
    {
        string id = await Site.AddFileAsync("to-delete.txt", "x"u8.ToArray());
        Site.AddChunks(id, Site.AllowedCrawler, ".txt", 1);
        Assert.True((await Site.Preview.GetPreviewAsync(new(id))).IsSuccess);

        File.Delete(Site.PathOf("to-delete.txt"));
        Assert.Equal(DocumentPreviewError.NotFound, await ErrorAsync(new(id)));
    }

    [Fact]
    public async Task ModifiedSourceFile_IsFlaggedAsPossiblyStale()
    {
        Assert.True((await PreviewAsync(new(fixture.StaleId))).ContentMayBeStale);
        Assert.False((await PreviewAsync(new(fixture.PdfId))).ContentMayBeStale);
    }

    [Fact]
    public async Task ForgedOrdinalIdentity_IsShownAloneWithoutNavigation()
    {
        string id = await Site.AddFileAsync("forged.txt", "x"u8.ToArray());
        // Stored chunk claims ordinal 5 but its ID does not follow ChunkIdentity: neighbours cannot be trusted.
        string storedId = new('b', 64);
        Site.Store.Add(new SearchChunk
        {
            Id = storedId,
            DocumentId = id,
            SourceId = Site.AllowedCrawler.ToString(),
            SourceType = "file",
            Title = "forged",
            Content = "alone",
            ChunkIndex = 5,
            Extension = ".txt"
        });
        DocumentPreviewInfo preview = await PreviewAsync(new(id, storedId));
        Assert.Equal("alone", string.Concat(Assert.Single(preview.Sections).Content.Select(c => c.Text)));
        Assert.False(preview.Capabilities.CanNavigateSections);
        Assert.False(preview.HasNextSection);
        Assert.False(preview.HasPreviousSection);
    }

    [Fact]
    public async Task ResponseSize_IsBoundedByInitialSectionCount()
    {
        DocumentPreviewInfo preview = await PreviewAsync(new(fixture.PptxId, After: 10));
        Assert.Equal(3, preview.Sections.Count);
    }

    // ── HTTP endpoint ────────────────────────────────────────────────────────

    [Fact]
    public async Task Endpoint_ReturnsStructuredJsonWithPrivateCacheHeaders()
    {
        HttpResponseMessage response = await Site.Client.GetAsync(
            PreviewTestSite.PreviewUrl(fixture.PdfId, $"?chunkId={PreviewFixture.Chunk(fixture.PdfId, 8)}&q=light"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString());
        Assert.Contains("private", response.Headers.CacheControl?.ToString());
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());

        using JsonDocument json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Pdf", json.RootElement.GetProperty("kind").GetString());
        Assert.EndsWith("#page=9", json.RootElement.GetProperty("nativePreviewUrl").GetString());
        Assert.Equal(3, json.RootElement.GetProperty("sections").GetArrayLength());
        Assert.DoesNotContain(Site.FilesRoot, json.RootElement.GetProperty("nativePreviewUrl").GetString());
    }

    [Fact]
    public async Task Endpoint_MapsErrorsToStatusCodes()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await Site.Client.GetAsync(PreviewTestSite.PreviewUrl(fixture.BlockedId))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Site.Client.GetAsync(PreviewTestSite.PreviewUrl("C:\\Windows\\win.ini"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Site.Client.GetAsync("/documents/!!!/preview")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Site.Client.GetAsync(
            PreviewTestSite.PreviewUrl(fixture.PdfId, $"?chunkId={PreviewFixture.Chunk(fixture.PptxId, 0)}"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Site.Client.GetAsync(
            PreviewTestSite.PreviewUrl(fixture.PdfId, "?after=1&before=5"))).StatusCode);
    }

    [Fact]
    public async Task Endpoint_ErrorResponsesDoNotLeakContentOrPaths()
    {
        HttpResponseMessage response = await Site.Client.GetAsync(PreviewTestSite.PreviewUrl(fixture.BlockedId));
        string body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("restricted content", body);
        Assert.DoesNotContain(Site.BlockedRoot, body);
    }

    // ── Document Access compatibility (UX-4) ─────────────────────────────────

    [Fact]
    public async Task OpenEndpoint_ResolvesRealHashedDocumentIdentifiers()
    {
        // Crawled documents are identified by SHA-256 hex IDs, not file:// URIs.
        HttpResponseMessage response = await Site.Client.GetAsync(PreviewTestSite.OpenUrl(fixture.PdfId));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task OpenEndpoint_AllowsSameOriginFramingOnlyForInlinePdf()
    {
        HttpResponseMessage pdf = await Site.Client.GetAsync(PreviewTestSite.OpenUrl(fixture.PdfId));
        Assert.Equal("SAMEORIGIN", pdf.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("frame-ancestors 'self'", pdf.Headers.GetValues("Content-Security-Policy").Single());

        HttpResponseMessage text = await Site.Client.GetAsync(PreviewTestSite.OpenUrl(fixture.StaleId));
        Assert.Equal(HttpStatusCode.OK, text.StatusCode);
        Assert.Equal("DENY", text.Headers.GetValues("X-Frame-Options").Single());

        HttpResponseMessage blocked = await Site.Client.GetAsync(PreviewTestSite.OpenUrl(fixture.BlockedId));
        Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);
    }

    [Fact]
    public async Task OpenEndpoint_RangeRequestsOnRestrictedDocumentsAreRejected()
    {
        using HttpRequestMessage request = new(HttpMethod.Get, PreviewTestSite.OpenUrl(fixture.BlockedId));
        request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 1);
        Assert.Equal(HttpStatusCode.Forbidden, (await Site.Client.SendAsync(request)).StatusCode);

        using HttpRequestMessage allowed = new(HttpMethod.Get, PreviewTestSite.OpenUrl(fixture.PdfId));
        allowed.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 1);
        HttpResponseMessage response = await Site.Client.SendAsync(allowed);
        Assert.Equal(HttpStatusCode.PartialContent, response.StatusCode);
        Assert.Equal(2, (await response.Content.ReadAsByteArrayAsync()).Length);
    }

    // ── Search result hints ──────────────────────────────────────────────────

    [Fact]
    public void PreviewCandidate_RequiresApprovedSourceAndSupportedPreview()
    {
        var access = new Lantern.Core.DocumentAccess.DocumentAccessInfo(true, true, "/documents/x/open", "/documents/x/download");
        SearchPageItem file = new("id", "t", null, "C:\\a.docx", null, "DOCX", SourceType: "file", Extension: ".docx", DocumentAccess: access);
        SearchPageItem unapproved = file with { DocumentAccess = null };
        SearchPageItem web = new("id", "t", "https://intranet.example/", null, null, "HTML", SourceType: "web", Extension: ".html", DocumentAccess: access);

        Assert.True(Site.Preview.IsPreviewCandidate(file));
        Assert.False(Site.Preview.IsPreviewCandidate(unapproved));
        Assert.False(Site.Preview.IsPreviewCandidate(web)); // web content preview is opt-in
    }
}
