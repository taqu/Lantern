using System.Net;
using Lantern.Core.Administration;
using Lantern.Core.DocumentAccess;
using Lantern.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Lantern.IntegrationTests;

// ── Default configuration (access disabled) ──────────────────────────────────

[Trait("Category", "Component")]
public sealed class DocumentAccessDisabledTests : IAsyncLifetime
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lantern-daccess-off-" + Guid.NewGuid().ToString("N"));
    private OfflineLanternHost _factory = null!;
    private HttpClient _client = null!;

    public Task InitializeAsync()
    {
        _factory = new OfflineLanternHost(_dir);
        _client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        OfflineLanternHost.ClearDatabasePool(_dir);
        try { Directory.Delete(_dir, true); } catch { }
    }

    [Fact]
    public async Task DocumentAccess_DisabledByDefault_OpenReturns403()
    {
        string encoded = DocumentAccessId.Encode("file:///C:/any-document.pdf");
        HttpResponseMessage response = await _client.GetAsync($"/documents/{encoded}/open");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task DocumentAccess_DisabledByDefault_DownloadReturns403()
    {
        string encoded = DocumentAccessId.Encode("file:///C:/any-document.pdf");
        HttpResponseMessage response = await _client.GetAsync($"/documents/{encoded}/download");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}

// ── Enabled configuration ─────────────────────────────────────────────────────

[Trait("Category", "Component")]
public sealed class DocumentAccessHttpTests : IAsyncLifetime
{
    private readonly string _dir;
    private readonly string _filesDir;
    private readonly Guid _crawlerId = Guid.NewGuid();
    private readonly Guid _blockedCrawlerId = Guid.NewGuid();

    private OfflineLanternHost _baseFactory = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    // Test files on disk
    private string _txtFile = null!;
    private string _pdfFile = null!;
    private string _docxFile = null!;
    private string _unicodeFile = null!;
    private string _siblingFile = null!;    // outside authorized root (sibling dir)
    private string _blockedFile = null!;    // crawler-level access disabled

    public DocumentAccessHttpTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "lantern-daccess-on-" + Guid.NewGuid().ToString("N"));
        _filesDir = Path.Combine(_dir, "files");
    }

    public async Task InitializeAsync()
    {
        string siblingDir = Path.Combine(_dir, "filesBackup"); // sibling of "files", same prefix
        string blockedDir = Path.Combine(_dir, "blocked");

        Directory.CreateDirectory(_filesDir);
        Directory.CreateDirectory(siblingDir);
        Directory.CreateDirectory(blockedDir);

        _txtFile = Path.Combine(_filesDir, "document.txt");
        _pdfFile = Path.Combine(_filesDir, "report.pdf");
        _docxFile = Path.Combine(_filesDir, "document.docx");
        _unicodeFile = Path.Combine(_filesDir, "レポート.txt");
        _siblingFile = Path.Combine(siblingDir, "secret.txt");
        _blockedFile = Path.Combine(blockedDir, "blocked.txt");

        await File.WriteAllTextAsync(_txtFile, "Hello, World!");
        await File.WriteAllBytesAsync(_pdfFile, [0x25, 0x50, 0x44, 0x46, 0x2D]); // %PDF-
        await File.WriteAllBytesAsync(_docxFile, [0x50, 0x4B, 0x03, 0x04]);      // PK..
        await File.WriteAllTextAsync(_unicodeFile, "日本語テキスト");
        await File.WriteAllTextAsync(_siblingFile, "Should not be accessible via allowed crawler");
        await File.WriteAllTextAsync(_blockedFile, "Blocked crawler content");

        _baseFactory = new OfflineLanternHost(_dir);
        _factory = _baseFactory.WithWebHostBuilder(b => b.UseSetting("DocumentAccess:Enabled", "true"));
        _client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });

        // Seed the database after the host (and its migrations) are initialized
        await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
        IDbContextFactory<LanternDbContext> dbFactory = scope.ServiceProvider
            .GetRequiredService<IDbContextFactory<LanternDbContext>>();
        await using LanternDbContext db = await dbFactory.CreateDbContextAsync();

        // Authorized crawler
        db.CrawlerDefinitions.Add(new CrawlerDefinition
        {
            Id = _crawlerId,
            Name = "Test Authorized",
            CrawlerType = "file"
        });
        db.FileCrawlerProfiles.Add(new FileCrawlerProfileRecord
        {
            CrawlerId = _crawlerId,
            RootPath = _filesDir,
            AllowDocumentAccess = true
        });

        // Blocked crawler (AllowDocumentAccess = false)
        db.CrawlerDefinitions.Add(new CrawlerDefinition
        {
            Id = _blockedCrawlerId,
            Name = "Test Blocked",
            CrawlerType = "file"
        });
        db.FileCrawlerProfiles.Add(new FileCrawlerProfileRecord
        {
            CrawlerId = _blockedCrawlerId,
            RootPath = blockedDir,
            AllowDocumentAccess = false
        });

        Guid scanId = Guid.NewGuid();
        db.CrawledFileStates.AddRange(
            MakeState(_crawlerId, scanId, _txtFile),
            MakeState(_crawlerId, scanId, _pdfFile),
            MakeState(_crawlerId, scanId, _docxFile),
            MakeState(_crawlerId, scanId, _unicodeFile),
            // Sibling file is associated with the authorized crawler but lives outside its root
            MakeState(_crawlerId, scanId, _siblingFile),
            MakeState(_blockedCrawlerId, scanId, _blockedFile)
        );

        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        _baseFactory.Dispose(); // safe no-op: never started
        OfflineLanternHost.ClearDatabasePool(_dir);
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static CrawledFileState MakeState(Guid crawlerId, Guid scanId, string filePath) => new()
    {
        CrawlerId = crawlerId,
        DocumentId = new Uri(filePath).AbsoluteUri,
        CanonicalPath = filePath,
        LastSeenScanId = scanId,
        LastWriteTimeUtc = DateTimeOffset.UtcNow,
        FileSize = File.Exists(filePath) ? new FileInfo(filePath).Length : 0
    };

    private string OpenUrl(string filePath) =>
        $"/documents/{DocumentAccessId.Encode(new Uri(filePath).AbsoluteUri)}/open";

    private string DownloadUrl(string filePath) =>
        $"/documents/{DocumentAccessId.Encode(new Uri(filePath).AbsoluteUri)}/download";

    // ── Unknown / invalid identifiers ────────────────────────────────────────

    [Fact]
    public async Task UnknownDocumentId_Returns404()
    {
        string encoded = DocumentAccessId.Encode("file:///nonexistent/document.txt");
        HttpResponseMessage response = await _client.GetAsync($"/documents/{encoded}/open");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task InvalidBase64Id_Returns404()
    {
        HttpResponseMessage response = await _client.GetAsync("/documents/!!!invalid!!!/open");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task NonFileUriId_Returns404()
    {
        // Web URLs are linked directly — they should not be resolvable via the file endpoint
        string encoded = DocumentAccessId.Encode("https://example.com/page");
        HttpResponseMessage response = await _client.GetAsync($"/documents/{encoded}/open");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ── Crawler-level access control ─────────────────────────────────────────

    [Fact]
    public async Task BlockedCrawler_Open_Returns403()
    {
        HttpResponseMessage response = await _client.GetAsync(OpenUrl(_blockedFile));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task BlockedCrawler_Download_Returns403()
    {
        HttpResponseMessage response = await _client.GetAsync(DownloadUrl(_blockedFile));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // ── Filesystem containment (security) ────────────────────────────────────

    [Fact]
    public async Task SiblingDirectory_Access_Returns403()
    {
        // The sibling file is outside _filesDir even though the name starts with the same prefix.
        // root: {_dir}/files
        // file: {_dir}/filesBackup/secret.txt  (NOT under /files)
        HttpResponseMessage response = await _client.GetAsync(OpenUrl(_siblingFile));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // ── Authorized text file ─────────────────────────────────────────────────

    [Fact]
    public async Task TextFile_Open_Returns200WithInlineDisposition()
    {
        HttpResponseMessage response = await _client.GetAsync(OpenUrl(_txtFile));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.StartsWith("text/plain", response.Content.Headers.ContentType?.ToString() ?? "");
        string? disposition = response.Content.Headers.ContentDisposition?.ToString();
        Assert.NotNull(disposition);
        Assert.Contains("inline", disposition, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TextFile_Open_ContentIsCorrect()
    {
        HttpResponseMessage response = await _client.GetAsync(OpenUrl(_txtFile));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string content = await response.Content.ReadAsStringAsync();
        Assert.Equal("Hello, World!", content);
    }

    [Fact]
    public async Task TextFile_Download_Returns200WithAttachmentDisposition()
    {
        HttpResponseMessage response = await _client.GetAsync(DownloadUrl(_txtFile));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string? disposition = response.Content.Headers.ContentDisposition?.ToString();
        Assert.NotNull(disposition);
        Assert.Contains("attachment", disposition, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("document.txt", disposition);
    }

    // ── Authorized PDF file ───────────────────────────────────────────────────

    [Fact]
    public async Task PdfFile_Open_Returns200WithInlineDispositionAndPdfContentType()
    {
        HttpResponseMessage response = await _client.GetAsync(OpenUrl(_pdfFile));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
        string? disposition = response.Content.Headers.ContentDisposition?.ToString();
        Assert.NotNull(disposition);
        Assert.Contains("inline", disposition, StringComparison.OrdinalIgnoreCase);
    }

    // ── Authorized DOCX (attachment-only format) ─────────────────────────────

    [Fact]
    public async Task DocxFile_Open_ReturnsAttachmentDisposition()
    {
        // DOCX is not in the inline list; open returns attachment
        HttpResponseMessage response = await _client.GetAsync(OpenUrl(_docxFile));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string? disposition = response.Content.Headers.ContentDisposition?.ToString();
        Assert.NotNull(disposition);
        Assert.Contains("attachment", disposition, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DocxFile_Download_ReturnsAttachment()
    {
        HttpResponseMessage response = await _client.GetAsync(DownloadUrl(_docxFile));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("attachment",
            response.Content.Headers.ContentDisposition?.ToString() ?? "",
            StringComparison.OrdinalIgnoreCase);
    }

    // ── Unicode filename ──────────────────────────────────────────────────────

    [Fact]
    public async Task UnicodeFilename_PreservedInDispositionHeader()
    {
        HttpResponseMessage response = await _client.GetAsync(OpenUrl(_unicodeFile));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        // The endpoint sets Content-Disposition via ctx.Response.Headers directly.
        // Read the raw header value because the typed ContentDispositionHeaderValue
        // parser may reject the RFC 5987 filename* form used here.
        bool found = response.Headers.TryGetValues("Content-Disposition", out IEnumerable<string>? hdrs)
            || response.Content.Headers.TryGetValues("Content-Disposition", out hdrs);
        Assert.True(found, "Content-Disposition header not found");
        string raw = hdrs!.First();
        Assert.Contains("UTF-8", raw, StringComparison.OrdinalIgnoreCase);
    }

    // ── Response headers ─────────────────────────────────────────────────────

    [Fact]
    public async Task Response_HasXContentTypeOptionsNoSniff()
    {
        HttpResponseMessage response = await _client.GetAsync(OpenUrl(_txtFile));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("nosniff",
            response.Headers.GetValues("X-Content-Type-Options").FirstOrDefault());
    }

    [Fact]
    public async Task Response_CacheControlIsNoStore()
    {
        HttpResponseMessage response = await _client.GetAsync(OpenUrl(_txtFile));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string? cacheControl = response.Headers.CacheControl?.ToString();
        Assert.NotNull(cacheControl);
        Assert.Contains("no-store", cacheControl, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Response_DoesNotExposeAbsolutePathInHeaders()
    {
        HttpResponseMessage response = await _client.GetAsync(OpenUrl(_txtFile));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        // No header should contain the raw absolute filesystem path
        foreach ((string name, IEnumerable<string> vals) in response.Headers)
            foreach (string val in vals)
                Assert.DoesNotContain(_filesDir, val, StringComparison.OrdinalIgnoreCase);
    }

    // ── Deleted file ──────────────────────────────────────────────────────────

    [Fact]
    public async Task DeletedFile_Returns404()
    {
        string tempFile = Path.Combine(_filesDir, "temp-will-be-deleted.txt");
        await File.WriteAllTextAsync(tempFile, "temporary");

        await using (AsyncServiceScope scope = _factory.Services.CreateAsyncScope())
        {
            IDbContextFactory<LanternDbContext> dbFactory = scope.ServiceProvider
                .GetRequiredService<IDbContextFactory<LanternDbContext>>();
            await using LanternDbContext db = await dbFactory.CreateDbContextAsync();
            db.CrawledFileStates.Add(MakeState(_crawlerId, Guid.NewGuid(), tempFile));
            await db.SaveChangesAsync();
        }

        File.Delete(tempFile);

        HttpResponseMessage response = await _client.GetAsync(OpenUrl(tempFile));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ── Range request ─────────────────────────────────────────────────────────

    [Fact]
    public async Task RangeRequest_ReturnsPartialContentOrOk()
    {
        // Framework handles range processing; we just verify it doesn't error
        using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, OpenUrl(_txtFile));
        request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 4);
        HttpResponseMessage response = await _client.SendAsync(request);
        Assert.True(
            response.StatusCode == HttpStatusCode.PartialContent ||
            response.StatusCode == HttpStatusCode.OK,
            $"Expected 200 or 206 but got {response.StatusCode}");
    }

    // ── Multiple chunks, same canonical document ──────────────────────────────

    [Fact]
    public async Task SameDocumentId_AccessedThroughDifferentEncodings_BothResolveToSameFile()
    {
        // The document ID is the file URI; multiple chunks share it.
        // Both open and download use the same ID and serve the same file.
        string openUrl = OpenUrl(_txtFile);
        string downloadUrl = DownloadUrl(_txtFile);

        HttpResponseMessage openResp = await _client.GetAsync(openUrl);
        HttpResponseMessage downloadResp = await _client.GetAsync(downloadUrl);

        Assert.Equal(HttpStatusCode.OK, openResp.StatusCode);
        Assert.Equal(HttpStatusCode.OK, downloadResp.StatusCode);
        Assert.Equal(await openResp.Content.ReadAsStringAsync(),
                     await downloadResp.Content.ReadAsStringAsync());
    }
}
