using Lantern.Core.DocumentAccess;
using Lantern.Core.DocumentPreview;
using Lantern.Core.Search;
using Lantern.Infrastructure.Search;
using Lantern.Web.Components.Search;
using Lantern.Web.DocumentPreview;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;

namespace Lantern.IntegrationTests.DocumentPreview;

[Trait("Category", "Component")]
public sealed class PreviewRequestGateTests
{
    [Fact]
    public async Task LateResponseFromPreviousSelection_IsDiscarded()
    {
        using PreviewRequestGate gate = new();
        TaskCompletionSource<string> slow = new();
        Task<string?> first = gate.RunAsync(_ => slow.Task);
        Task<string?> second = gate.RunAsync(_ => Task.FromResult("second document"));

        Assert.Equal("second document", await second);
        slow.SetResult("first document");
        Assert.Null(await first);
    }

    [Fact]
    public async Task StartingANewLoad_CancelsThePreviousOne()
    {
        using PreviewRequestGate gate = new();
        CancellationToken observed = default;
        Task<string?> first = gate.RunAsync(async ct =>
        {
            observed = ct;
            await Task.Delay(Timeout.Infinite, ct);
            return "never";
        });
        await gate.RunAsync(_ => Task.FromResult("next"));
        Assert.True(observed.IsCancellationRequested);
        Assert.Null(await first);
    }

    [Fact]
    public async Task Invalidate_DiscardsInFlightResponse()
    {
        using PreviewRequestGate gate = new();
        TaskCompletionSource<string> pending = new();
        Task<string?> load = gate.RunAsync(_ => pending.Task);
        gate.Invalidate();
        pending.SetResult("stale");
        Assert.Null(await load);
    }

    [Fact]
    public async Task RapidSwitching_OnlyLatestSelectionWins()
    {
        using PreviewRequestGate gate = new();
        List<TaskCompletionSource<string>> sources = Enumerable.Range(0, 5).Select(_ => new TaskCompletionSource<string>()).ToList();
        List<Task<string?>> loads = sources.Select(s => gate.RunAsync(_ => s.Task)).ToList();
        for (int i = sources.Count - 1; i >= 0; i--) sources[i].SetResult($"doc{i}");
        string?[] results = await Task.WhenAll(loads);
        Assert.Equal([null, null, null, null, "doc4"], results);
    }
}

/// <summary>Static rendering of the preview panel with a stubbed preview service.</summary>
[Trait("Category", "Component")]
public sealed class DocumentPreviewPanelRenderingTests
{
    private static readonly SearchPageItem FileItem = new(
        "doc", "Report <b>2024</b>", null, "C:\\Docs\\report.docx", "snippet text", "DOCX",
        SourceType: "file", Extension: ".docx",
        SnippetSegments: [new("snippet ", false), new("text", true)],
        LocationLabel: "Page 3",
        DocumentAccess: new DocumentAccessInfo(true, true, "/documents/ZG9j/open", "/documents/ZG9j/download"),
        RepresentativeChunkId: new string('a', 64));

    private static DocumentPreviewInfo TextPreview(params PreviewSection[] sections) => new(
        "doc", "Report", DocumentPreviewKind.ExtractedText, null, "/documents/ZG9j/open", null,
        sections.FirstOrDefault(s => s.IsRepresentativePassage)?.SourceLocation, sections,
        new DocumentPreviewCapabilities(true, false, false, false, true),
        new DocumentPreviewMetadata("report.docx", ".docx", "file", "C:\\Docs\\report.docx", null, 2048, null, null),
        ExtractedTextState.Available, true, true, false, false);

    private static async Task<string> RenderAsync(DocumentPreviewResult result, SearchPageItem? item = null)
    {
        ServiceCollection services = new();
        services.AddSingleton<IDocumentPreviewService>(new StubPreviewService(result));
        services.AddSingleton<IJSRuntime, UnavailableJsRuntime>();
        services.AddLogging();
        await using ServiceProvider provider = services.BuildServiceProvider();
        await using HtmlRenderer renderer = new(provider, NullLoggerFactory.Instance);
        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var output = await renderer.RenderComponentAsync<DocumentPreviewPanel>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(DocumentPreviewPanel.Item)] = item ?? FileItem,
                [nameof(DocumentPreviewPanel.Query)] = "light",
            }));
            // The static renderer escapes non-ASCII text as character references; decode
            // entities other than markup-significant ones so assertions can read Unicode text.
            return DecodeNonMarkupEntities(output.ToHtmlString());
        });
    }

    private static string DecodeNonMarkupEntities(string html) =>
        System.Text.RegularExpressions.Regex.Replace(html, "&#x([0-9A-Fa-f]+);", m =>
        {
            int code = Convert.ToInt32(m.Groups[1].Value, 16);
            return code is '<' or '>' or '&' or '"' or '\'' ? m.Value : char.ConvertFromUtf32(code);
        });

    [Fact]
    public async Task UntrustedContent_IsHtmlEncoded()
    {
        PreviewSection section = new(new string('a', 64), 0, "<h1 onclick=x>", null,
            [new("<script>alert(1)</script><img src=x onerror=alert(2)>", false), new("light", true)], true, false);
        string html = await RenderAsync(DocumentPreviewResult.Success(TextPreview(section)));

        Assert.DoesNotContain("<script>", html);
        Assert.DoesNotContain("<img src=x", html);
        Assert.DoesNotContain("<h1 onclick", html);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", html);
        Assert.Contains("<strong class=\"search-highlight\"", html);
    }

    [Fact]
    public async Task RepresentativePassage_IsMarkedWithTextAndLocation()
    {
        PreviewSection before = new(new string('b', 64), 0, null, DocumentSourceLocation.From(null, 78, null, null, null), [new("prev", false)], false, false);
        PreviewSection match = new(new string('a', 64), 1, "間接光の概要", DocumentSourceLocation.From(null, 79, null, null, null), [new("光源から", false)], true, false);
        string html = await RenderAsync(DocumentPreviewResult.Success(TextPreview(before, match)));

        Assert.Contains("preview-section--match", html);
        Assert.Contains("Related passage", html);
        Assert.Contains("Slide 79", html);
        Assert.Contains("間接光の概要", html);
        Assert.Contains("Extracted text</strong> from the search index", html);
        Assert.Contains("Previous section", html);
        Assert.Contains("Next section", html);
        Assert.Contains("Return to matching passage", html);
        Assert.Contains("role=\"tablist\"", html);
        Assert.Contains("aria-selected=\"true\"", html);
    }

    [Fact]
    public async Task PdfPreview_EmbedsOnlyTheDocumentAccessUrl()
    {
        DocumentPreviewInfo pdf = TextPreview(new PreviewSection(new string('a', 64), 8, null,
            DocumentSourceLocation.From(9, null, null, null, null), [new("x", false)], true, false)) with
        {
            Kind = DocumentPreviewKind.Pdf,
            NativePreviewUrl = "/documents/ZG9j/open#page=9",
            SourceLocation = DocumentSourceLocation.From(9, null, null, null, null),
        };
        string html = await RenderAsync(DocumentPreviewResult.Success(pdf));
        Assert.Contains("<iframe class=\"preview-frame\" src=\"/documents/ZG9j/open#page=9\"", html);
        Assert.Contains("opened at page 9 where supported", html);
        Assert.Contains("Open in new tab", html);
    }

    [Theory]
    [InlineData(DocumentPreviewError.Forbidden, "Preview not permitted")]
    [InlineData(DocumentPreviewError.NotFound, "Source document unavailable")]
    [InlineData(DocumentPreviewError.Unavailable, "Retry")]
    public async Task Errors_ShowMessageAndAuthorizedSnippetOnly(DocumentPreviewError error, string expected)
    {
        string html = await RenderAsync(DocumentPreviewResult.Fail(error));
        Assert.Contains(expected, html);
        Assert.Contains("role=\"alert\"", html);
        Assert.Contains("Search snippet", html);
        Assert.DoesNotContain("Exception", html);
    }

    [Fact]
    public async Task Actions_ReuseSearchResultAccessLinksAndEncodeTitle()
    {
        string html = await RenderAsync(DocumentPreviewResult.Fail(DocumentPreviewError.Forbidden));
        Assert.Contains("href=\"/documents/ZG9j/open\"", html);
        Assert.Contains("href=\"/documents/ZG9j/download\"", html);
        Assert.Contains("Copy Path", html);
        Assert.Contains("Copy Dir", html);
        Assert.Contains("Report &lt;b&gt;2024&lt;/b&gt;", html);
        Assert.Contains("aria-label=\"Close preview\"", html);
    }

    [Fact]
    public async Task NoOriginalAccess_HidesOpenAndDownload()
    {
        SearchPageItem item = FileItem with { DocumentAccess = null };
        string html = await RenderAsync(DocumentPreviewResult.Fail(DocumentPreviewError.Forbidden), item);
        Assert.DoesNotContain("Open in new tab", html);
        Assert.DoesNotContain("Download", html);
    }

    [Fact]
    public async Task StaleAndWebContent_AreLabelled()
    {
        DocumentPreviewInfo stale = TextPreview(new PreviewSection(new string('a', 64), 0, null, null, [new("x", false)], false, false))
            with
        { ContentMayBeStale = true };
        Assert.Contains("may be out of date", await RenderAsync(DocumentPreviewResult.Success(stale)));

        DocumentPreviewInfo web = stale with
        {
            ContentMayBeStale = false,
            Metadata = new DocumentPreviewMetadata(null, ".html", "web", null, "https://intranet.example/", null, null, DateTimeOffset.Parse("2026-12-01T00:00:00Z"))
        };
        string html = await RenderAsync(DocumentPreviewResult.Success(web));
        Assert.Contains("Indexed copy captured 2026-12-01 00:00 UTC", html);
        Assert.Contains("live page may have changed", html);
    }

    [Fact]
    public async Task SourceLines_ShowOriginalLineNumbersOnePerSourceLine()
    {
        DocumentSourceLocation lines = new DocumentSourceLocation { StartLine = 128, EndLine = 131 }.Validate()!;
        PreviewSection section = new(new string('a', 64), 1, null, lines,
            [new("float3 EvaluateLighting(\r\n    Material material,\r\n\r\n    ", false), new("Light", true), new(" light)", false)],
            true, false, LineNumbers: [128, 129, null, 131]);
        string html = StripScope(await RenderAsync(DocumentPreviewResult.Success(TextPreview(section))));

        Assert.Contains("role=\"table\"", html);
        Assert.Equal(4, System.Text.RegularExpressions.Regex.Matches(html, "class=\"preview-line\"").Count);
        Assert.Matches(@"visually-hidden"">Line\s*</span>\s*128\s*</span>", html);
        Assert.Matches(@"visually-hidden"">Line\s*</span>\s*131\s*</span>", html);
        // The separator line has no number, and highlighting survives the line split.
        Assert.Matches(@"role=""rowheader"">\s*</span>", html);
        Assert.Contains("<strong class=\"search-highlight\">Light</strong>", html);
        Assert.Contains("    Material material,", html);
        // No carriage return from the document text reaches a line cell. (Template whitespace between
        // elements follows the checkout's line endings and is not rendered.)
        System.Text.RegularExpressions.MatchCollection cells = System.Text.RegularExpressions.Regex.Matches(html, "role=\"cell\">(.*?)</span>\\s*</div>", System.Text.RegularExpressions.RegexOptions.Singleline);
        Assert.Equal(4, cells.Count);
        foreach (System.Text.RegularExpressions.Match cell in cells)
            Assert.DoesNotContain("\r", System.Text.RegularExpressions.Regex.Replace(cell.Groups[1].Value, ">\\s+<", "><"));
    }

    [Fact]
    public async Task SpreadsheetRows_AreLabelledAsRows()
    {
        DocumentSourceLocation sheet = new DocumentSourceLocation { SheetName = "Lighting", StartRow = 12, EndRow = 13 }.Validate()!;
        PreviewSection section = new(new string('a', 64), 0, null, sheet, [new("[Lighting]\nprobe12\nprobe13", false)], true, false, LineNumbers: [null, 12, 13]);
        string html = StripScope(await RenderAsync(DocumentPreviewResult.Success(TextPreview(section))));
        Assert.Matches(@"visually-hidden"">Row\s*</span>\s*12\s*</span>", html);
        Assert.Contains("Lighting · Rows 12–13", html);
    }

    [Fact]
    public async Task InfoTab_ShowsStructuredLocationOrAnExplicitUnavailableState()
    {
        DocumentSourceLocation web = new DocumentSourceLocation { HeadingPath = ["Lighting", "Light Probes"], Anchor = "light-probes" }.Validate()!;
        DocumentPreviewInfo info = TextPreview(new PreviewSection(new string('a', 64), 0, null, web, [new("x", false)], true, false)) with
        {
            Metadata = new DocumentPreviewMetadata("page", ".html", "web", null, "https://docs.example/lighting?v=2", null, null, null),
        };
        string html = await RenderInfoAsync(info);
        Assert.Contains("Lighting / Light Probes", html);
        Assert.Contains("href=\"https://docs.example/lighting?v=2#light-probes\"", html);
        Assert.Contains("rel=\"noopener noreferrer\"", html);

        string none = await RenderInfoAsync(TextPreview(new PreviewSection(new string('a', 64), 0, null, null, [new("x", false)], true, false)));
        Assert.Contains("Location unavailable", none);
    }

    // Scoped CSS adds b-xxxxxxxxxx attributes to elements; remove them for exact markup assertions.
    private static string StripScope(string html) => System.Text.RegularExpressions.Regex.Replace(html, " b-[a-z0-9]{10}", "");

    private static async Task<string> RenderInfoAsync(DocumentPreviewInfo info)
    {
        // The Info tab is rendered on demand; render the panel and switch tabs through its public API is
        // not possible statically, so render the info fragment through a tiny host component.
        ServiceCollection services = new();
        services.AddSingleton<IDocumentPreviewService>(new StubPreviewService(DocumentPreviewResult.Success(info)));
        services.AddSingleton<IJSRuntime, UnavailableJsRuntime>();
        services.AddLogging();
        await using ServiceProvider provider = services.BuildServiceProvider();
        await using HtmlRenderer renderer = new(provider, NullLoggerFactory.Instance);
        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var output = await renderer.RenderComponentAsync<DocumentPreviewPanel>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(DocumentPreviewPanel.Item)] = FileItem,
                [nameof(DocumentPreviewPanel.PreferredTab)] = "info",
            }));
            return DecodeNonMarkupEntities(output.ToHtmlString());
        });
    }

    private sealed class StubPreviewService(DocumentPreviewResult result) : IDocumentPreviewService
    {
        public bool IsEnabled => true;
        public bool IsPreviewCandidate(SearchPageItem item) => true;
        public Task<DocumentPreviewResult> GetPreviewAsync(DocumentPreviewRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(result);
    }

    private sealed class UnavailableJsRuntime : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            throw new InvalidOperationException("JavaScript is unavailable during static rendering.");
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            throw new InvalidOperationException("JavaScript is unavailable during static rendering.");
    }
}

/// <summary>Search page integration: Preview actions are rendered without loading any preview content.</summary>
[Trait("Category", "Component")]
public sealed class SearchPagePreviewTests
{
    [Fact]
    public async Task SearchResults_RenderPreviewActionsLazily()
    {
        string dir = Path.Combine(Path.GetTempPath(), "lantern-preview-ui-" + Guid.NewGuid().ToString("N"));
        OfflineLanternHost host = new(dir);
        FakeContentStore store = new();
        CountingPreviewService? counting = null;
        WebApplicationFactory<Program> app = host.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("DocumentAccess:Enabled", "true");
            builder.ConfigureServices(services =>
            {
                services.PostConfigure<HybridSearchOptions>(o => o.Enabled = true);
                services.AddSingleton<IDocumentContentStore>(store);
                services.AddSingleton<ISearchService>(new ItemsSearch());
                services.AddSingleton<IDocumentPreviewService>(sp =>
                {
                    var inner = ActivatorUtilities.CreateInstance<Lantern.Infrastructure.DocumentPreview.DocumentPreviewService>(sp, store);
                    return counting = new CountingPreviewService(inner);
                });
            });
        });
        try
        {
            using HttpClient client = app.CreateClient();
            string html = await client.GetStringAsync("/search?q=lighting&mode=keyword");

            Assert.Contains("Approved document", html);
            Assert.Contains("Unapproved document", html);
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "class=\"copy-btn preview-btn"));
            Assert.Contains("aria-controls=\"document-preview\"", html);
            Assert.Contains("aria-label=\"Preview Approved document\"", html);
            Assert.DoesNotContain("id=\"document-preview\"", html); // panel not open by default
            // Rendering results never fetches preview content.
            Assert.Equal(0, store.Requests);
            Assert.Equal(0, counting!.Requests);
            // Existing actions are preserved.
            Assert.Contains("Copy Path", html);
            Assert.Contains("href=\"/documents/YXBwcm92ZWQ/open\"", html);
        }
        finally
        {
            await app.DisposeAsync();
            await host.DisposeAsync();
            OfflineLanternHost.ClearDatabasePool(dir);
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    private sealed class CountingPreviewService(IDocumentPreviewService inner) : IDocumentPreviewService
    {
        public int Requests { get; private set; }
        public bool IsEnabled => inner.IsEnabled;
        public bool IsPreviewCandidate(SearchPageItem item) => inner.IsPreviewCandidate(item);
        public Task<DocumentPreviewResult> GetPreviewAsync(DocumentPreviewRequest request, CancellationToken cancellationToken = default)
        {
            Requests++;
            return inner.GetPreviewAsync(request, cancellationToken);
        }
    }

    private sealed class ItemsSearch : ISearchService
    {
        private static SearchPageResponse Response(string query, int page) => new(
        [
            new SearchPageItem("approved", "Approved document", null, "C:\\Docs\\a.docx", "snippet", "DOCX",
                SourceId: Guid.NewGuid().ToString(), SourceType: "file", Extension: ".docx",
                DocumentAccess: new DocumentAccessInfo(true, false, "/documents/YXBwcm92ZWQ/open", "/documents/YXBwcm92ZWQ/download"),
                RepresentativeChunkId: new string('a', 64)),
            new SearchPageItem("unapproved", "Unapproved document", null, "C:\\Docs\\b.docx", "snippet", "DOCX",
                SourceType: "file", Extension: ".docx"),
        ], 2, page, 10, query);

        public Task<SearchPageResponse> SearchPageAsync(string query, int page, CancellationToken ct = default) => Task.FromResult(Response(query, page));
        public Task<SearchPageResponse> SearchPageAsync(string query, int page, SearchFilters? filters, CancellationToken ct) => Task.FromResult(Response(query, page));
        public Task<SearchPageResponse> SearchChunksPageAsync(string query, int page, SearchMode mode, CancellationToken ct = default) => Task.FromResult(Response(query, page));
        public Task<SearchPageResponse> SearchChunksPageAsync(string query, int page, SearchMode mode, SearchFilters? filters, CancellationToken ct = default) => Task.FromResult(Response(query, page));
        public Task<SearchResult> SearchAsync(string indexUid, string query, CancellationToken ct = default) => throw new NotSupportedException();
        public Task IndexDocumentAsync(string indexUid, SearchDocument document, CancellationToken ct = default) => throw new NotSupportedException();
        public Task DeleteIndexAsync(string indexUid, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
