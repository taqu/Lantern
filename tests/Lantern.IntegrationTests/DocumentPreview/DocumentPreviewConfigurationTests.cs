using System.Net;
using Lantern.Core.DocumentPreview;
using Lantern.Core.Search;

namespace Lantern.IntegrationTests.DocumentPreview;

/// <summary>UX-5 §43 configuration combinations. Each test uses its own host.</summary>
[Trait("Category", "Component")]
public sealed class DocumentPreviewConfigurationTests
{
    private static async Task<(PreviewTestSite Site, string Pdf, string Docx)> CreateAsync(
        Dictionary<string, string?> settings, bool storeAvailable = true)
    {
        PreviewTestSite site = new(settings, storeAvailable);
        await site.SeedCrawlersAsync();
        string pdf = await site.AddFileAsync("report.pdf", [0x25, 0x50, 0x44, 0x46, 0x2D]);
        site.AddChunks(pdf, site.AllowedCrawler, ".pdf", 4, (i, c) => c with { PageNumber = i + 1 });
        string docx = await site.AddFileAsync("notes.docx", [0x50, 0x4B, 0x03, 0x04]);
        site.AddChunks(docx, site.AllowedCrawler, ".docx", 4);
        return (site, pdf, docx);
    }

    [Fact]
    public async Task PreviewDisabled_RejectsAllPreviewRequests()
    {
        var (site, pdf, docx) = await CreateAsync(new() { ["DocumentPreview:Enabled"] = "false" });
        await using var _ = site;
        Assert.Equal(DocumentPreviewError.Disabled, (await site.Preview.GetPreviewAsync(new(pdf))).Error);
        Assert.Equal(DocumentPreviewError.Disabled, (await site.Preview.GetPreviewAsync(new(docx, After: 0))).Error);
        HttpResponseMessage response = await site.Client.GetAsync(PreviewTestSite.PreviewUrl(pdf));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(0, site.Store.Requests);
        // Original document access is unaffected by the preview switch.
        Assert.Equal(HttpStatusCode.OK, (await site.Client.GetAsync(PreviewTestSite.OpenUrl(pdf))).StatusCode);
    }

    [Fact]
    public async Task DocumentAccessDisabled_DeniesNativeAndExtendedText()
    {
        var (site, pdf, docx) = await CreateAsync(new() { ["DocumentAccess:Enabled"] = "false" });
        await using var _ = site;
        Assert.Equal(DocumentPreviewError.Forbidden, (await site.Preview.GetPreviewAsync(new(pdf))).Error);
        Assert.Equal(DocumentPreviewError.Forbidden, (await site.Preview.GetPreviewAsync(new(docx))).Error);
        Assert.Equal(HttpStatusCode.Forbidden, (await site.Client.GetAsync(PreviewTestSite.OpenUrl(pdf))).StatusCode);
        Assert.Equal(0, site.Store.Requests);
        Assert.False(site.Preview.IsEnabled);
    }

    [Fact]
    public async Task NativePreviewDisabled_FallsBackToExtractedText()
    {
        var (site, pdf, _) = await CreateAsync(new() { ["DocumentPreview:AllowNativePreview"] = "false" });
        await using var __ = site;
        DocumentPreviewInfo preview = (await site.Preview.GetPreviewAsync(new(pdf))).Preview!;
        Assert.Null(preview.NativePreviewUrl);
        Assert.Equal(DocumentPreviewKind.ExtractedText, preview.Kind);
        Assert.False(preview.Capabilities.CanViewOriginal);
    }

    [Fact]
    public async Task InlineDeliveryDisabled_NoNativePreviewAndOpenIsAttachment()
    {
        var (site, pdf, _) = await CreateAsync(new() { ["DocumentAccess:AllowInlinePreview"] = "false" });
        await using var __ = site;
        DocumentPreviewInfo preview = (await site.Preview.GetPreviewAsync(new(pdf))).Preview!;
        Assert.Null(preview.NativePreviewUrl);

        HttpResponseMessage open = await site.Client.GetAsync(PreviewTestSite.OpenUrl(pdf));
        Assert.Equal(HttpStatusCode.OK, open.StatusCode);
        Assert.StartsWith("attachment", open.Content.Headers.ContentDisposition?.DispositionType ?? "");
        Assert.Equal("DENY", open.Headers.GetValues("X-Frame-Options").Single());
    }

    [Fact]
    public async Task DownloadDisabled_NoDownloadUrlAndNoAttachmentFallback()
    {
        var (site, pdf, docx) = await CreateAsync(new() { ["DocumentAccess:AllowDownload"] = "false" });
        await using var _ = site;
        DocumentPreviewInfo preview = (await site.Preview.GetPreviewAsync(new(pdf))).Preview!;
        Assert.Null(preview.DownloadUrl);
        Assert.False(preview.Capabilities.CanDownload);
        Assert.NotNull(preview.NativePreviewUrl);
        Assert.Equal(HttpStatusCode.Forbidden, (await site.Client.GetAsync($"/documents/{Lantern.Core.DocumentAccess.DocumentAccessId.Encode(pdf)}/download")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await site.Client.GetAsync(PreviewTestSite.OpenUrl(docx))).StatusCode);
    }

    [Fact]
    public async Task ExtractedTextDisabled_OnlyNativePreviewRemains()
    {
        var (site, pdf, docx) = await CreateAsync(new() { ["DocumentPreview:AllowExtractedTextPreview"] = "false" });
        await using var _ = site;
        DocumentPreviewInfo preview = (await site.Preview.GetPreviewAsync(new(pdf))).Preview!;
        Assert.Equal(DocumentPreviewKind.Pdf, preview.Kind);
        Assert.Empty(preview.Sections);
        Assert.Equal(ExtractedTextState.NotPermitted, preview.ExtractedText);
        Assert.Equal(DocumentPreviewError.Forbidden, (await site.Preview.GetPreviewAsync(new(pdf, After: 0))).Error);
        Assert.Equal(DocumentPreviewError.Forbidden, (await site.Preview.GetPreviewAsync(new(docx))).Error);
        Assert.Equal(0, site.Store.Requests);
    }

    [Fact]
    public async Task WebContentPreview_WhenApproved_ShowsIndexedTextOnly()
    {
        var (site, _, _) = await CreateAsync(new() { ["DocumentPreview:AllowWebContentPreview"] = "true" });
        await using var __ = site;
        string web = await site.AddWebPageAsync("https://intranet.example/guide");
        site.AddChunks(web, site.WebCrawler, ".html", 2, sourceType: "web", uri: "https://intranet.example/guide");
        string gone = await site.AddWebPageAsync("https://intranet.example/removed", syncStatus: "NotFound");

        DocumentPreviewInfo preview = (await site.Preview.GetPreviewAsync(new(web))).Preview!;
        Assert.Equal(DocumentPreviewKind.ExtractedText, preview.Kind);
        Assert.Null(preview.NativePreviewUrl);
        Assert.Null(preview.DownloadUrl);
        Assert.Equal("https://intranet.example/guide", preview.OpenUrl);
        Assert.Equal("https://intranet.example/guide", preview.Metadata.SourceUrl);
        Assert.True(preview.Capabilities.CanOpenSourceUrl);
        Assert.Equal(DocumentPreviewError.NotFound, (await site.Preview.GetPreviewAsync(new(gone))).Error);
    }

    [Fact]
    public async Task CharacterBudget_TruncatesButKeepsRepresentativePassage()
    {
        var (site, _, _) = await CreateAsync(new() { ["DocumentPreview:MaxCharactersPerResponse"] = "1000" });
        await using var __ = site;
        string big = await site.AddFileAsync("big.txt", "x"u8.ToArray());
        site.AddChunks(big, site.AllowedCrawler, ".txt", 5, (i, c) => c with { Content = new string((char)('a' + i), 800) });

        DocumentPreviewInfo preview = (await site.Preview.GetPreviewAsync(new(big, ChunkIdentity.Generate(big, 2)))).Preview!;
        Assert.True(preview.IsTruncated);
        Assert.True(preview.Sections.Sum(s => s.Content.Sum(c => c.Text.Length)) <= 1000);
        // Neighbours that do not fit whole are dropped, never cut, and stay reachable.
        PreviewSection only = Assert.Single(preview.Sections);
        Assert.True(only.IsRepresentativePassage);
        Assert.False(only.IsTruncated);
        Assert.Equal(800, only.Content.Sum(c => c.Text.Length));
        Assert.True(preview.HasPreviousSection);
        Assert.True(preview.HasNextSection);

        // A representative passage larger than the budget is cut, and flagged as such.
        string huge = await site.AddFileAsync("huge.txt", "x"u8.ToArray());
        site.AddChunks(huge, site.AllowedCrawler, ".txt", 1, (_, c) => c with { Content = new string('z', 5000) });
        PreviewSection cut = Assert.Single((await site.Preview.GetPreviewAsync(new(huge, ChunkIdentity.Generate(huge, 0)))).Preview!.Sections);
        Assert.True(cut.IsTruncated);
        Assert.Equal(1000, cut.Content.Sum(c => c.Text.Length));
    }

    [Fact]
    public async Task PassageIndexUnavailable_NativePreviewStillWorks()
    {
        var (site, pdf, docx) = await CreateAsync([], storeAvailable: false);
        await using var _ = site;
        DocumentPreviewInfo preview = (await site.Preview.GetPreviewAsync(new(pdf))).Preview!;
        Assert.Equal(DocumentPreviewKind.Pdf, preview.Kind);
        Assert.Equal(ExtractedTextState.NotIndexed, preview.ExtractedText);

        DocumentPreviewInfo docxPreview = (await site.Preview.GetPreviewAsync(new(docx))).Preview!;
        Assert.Equal(DocumentPreviewKind.Unavailable, docxPreview.Kind);
        Assert.Equal(0, site.Store.Requests);
    }

    [Fact]
    public async Task PassageIndexOutage_IsReportedWithoutBreakingNativePreview()
    {
        var (site, pdf, docx) = await CreateAsync([]);
        await using var _ = site;
        site.Store.Fail = true;
        Assert.Equal(DocumentPreviewError.Unavailable, (await site.Preview.GetPreviewAsync(new(docx))).Error);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await site.Client.GetAsync(PreviewTestSite.PreviewUrl(docx))).StatusCode);
        DocumentPreviewInfo preview = (await site.Preview.GetPreviewAsync(new(pdf))).Preview!;
        Assert.Equal(DocumentPreviewKind.Pdf, preview.Kind);
        Assert.NotNull(preview.NativePreviewUrl);
    }

    [Fact]
    public async Task RevokingCrawlerAccess_AffectsTheNextRequest()
    {
        var (site, pdf, docx) = await CreateAsync([]);
        await using var _ = site;
        Assert.True((await site.Preview.GetPreviewAsync(new(docx))).IsSuccess);
        Assert.Equal(HttpStatusCode.OK, (await site.Client.GetAsync(PreviewTestSite.PreviewUrl(docx))).StatusCode);

        await site.SetCrawlerAccessAsync(site.AllowedCrawler, false);

        Assert.Equal(DocumentPreviewError.Forbidden, (await site.Preview.GetPreviewAsync(new(docx))).Error);
        Assert.Equal(DocumentPreviewError.Forbidden, (await site.Preview.GetPreviewAsync(new(docx, After: 0))).Error);
        Assert.Equal(HttpStatusCode.Forbidden, (await site.Client.GetAsync(PreviewTestSite.PreviewUrl(docx))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await site.Client.GetAsync(PreviewTestSite.OpenUrl(pdf))).StatusCode);
    }

    [Fact]
    public void InvalidConfiguration_FailsAtStartup()
    {
        Exception? error = Record.Exception(() =>
            new PreviewTestSite(new Dictionary<string, string?> { ["DocumentPreview:InitialSectionCount"] = "0" }));
        Assert.IsType<Microsoft.Extensions.Options.OptionsValidationException>(error);
    }
}
