using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Lantern.Core.Administration;
using Lantern.Core.Crawling;
using Lantern.Core.DocumentAccess;
using Lantern.Core.DocumentPreview;
using Lantern.Core.Extraction;
using Lantern.Core.Jobs;
using Lantern.Core.Search;
using Lantern.Crawling.Jobs;
using Lantern.Infrastructure.DocumentPreview;
using Lantern.Infrastructure.Search;
using Lantern.Infrastructure.Secrets;
using Lantern.IntegrationTests.SourceLocations;
using Lantern.Web.Administration;
using Meilisearch;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Playwright;

namespace Lantern.IntegrationTests.DocumentPreview;

[Trait("Category", "Browser")]
[Trait("Feature", "UX5")]
[Collection(nameof(RealEmbeddingTests))]
public sealed class DocumentPreviewBrowserTests
{
    [Fact]
    public async Task CrawlerIndexedPowerPointCanBePreviewedWithoutFileDelivery()
    {
        await using MeilisearchTestSession indexes = new();
        string documents = indexes.NewIndexUid("preview-crawled");
        Dictionary<string, string?> configuration = new()
        {
            ["Meilisearch:Url"] = indexes.Settings.Endpoint.AbsoluteUri,
            ["Meilisearch:IndexName"] = documents,
            ["HybridSearch:Enabled"] = "false",
            ["DocumentAccess:AllowInlinePreview"] = "false",
            ["DocumentAccess:AllowDownload"] = "false"
        };
        await using PreviewTestSite site = new(configuration, liveClient: indexes.Client);
        await site.SeedCrawlersAsync();
        const string name = "preview-crawler-deck.ppt";
        File.Copy(Path.Combine(AppContext.BaseDirectory, "data", "テスト.ppt"), site.PathOf(name));
        var crawler = site.Services.GetRequiredService<IFileCrawler>();
        FileCrawlResult crawl = await crawler.CrawlAsync(new FileCrawlerConfiguration
        {
            CrawlerId = site.AllowedCrawler,
            RootPath = site.FilesRoot,
            IncludedExtensions = [".ppt"]
        });
        Assert.Equal(CrawlStatus.Completed, crawl.Status);
        Assert.Equal(1, crawl.IndexedFiles);
        await indexes.WaitForSuccessAsync(await indexes.Client.Index(documents).UpdateSettingsAsync(new Settings()));

        using Process? package = await StartPackageAsync(site, indexes, configuration);
        try
        {
            using IPlaywright playwright = await Playwright.CreateAsync();
            await using IBrowser browser = await playwright.Chromium.LaunchAsync(new() { Channel = "chromium" });
            IPage page = await browser.NewPageAsync(new() { BaseURL = configuration.GetValueOrDefault("Urls") ?? site.Client.BaseAddress!.AbsoluteUri });
            ILocator result = await SearchForFileAsync(page, "keyword", "preview-crawler-deck", name);
            await Assertions.Expect(result.GetByRole(AriaRole.Link, new() { Name = "Download file" })).ToHaveCountAsync(0);
            ILocator preview = result.Locator("button.preview-btn");
            await Assertions.Expect(preview).ToBeVisibleAsync();
            await preview.ClickAsync();
            await Assertions.Expect(page.Locator("#document-preview .preview-section").First).ToContainTextAsync("4567 Main Street");
            await CaptureAsync(page, "crawler-keyword-ppt-without-file-delivery");
        }
        finally
        {
            if (package is { HasExited: false })
            {
                package.Kill(entireProcessTree: true);
                await package.WaitForExitAsync();
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProductionCrawlerFilesOpenPreviews(bool hybrid)
    {
        await using MeilisearchTestSession indexes = new();
        string documents = indexes.NewIndexUid("crawler-docs");
        string passages = indexes.NewIndexUid("crawler-passages");
        Dictionary<string, string?> configuration = new()
        {
            ["Meilisearch:Url"] = indexes.Settings.Endpoint.AbsoluteUri,
            ["Meilisearch:IndexName"] = documents,
            ["HybridSearch:Enabled"] = hybrid.ToString(),
            ["HybridSearch:ChunkIndexName"] = passages,
            ["HybridSearch:EmbedderName"] = "preview-test",
            ["HybridSearch:RankingScoreThreshold"] = "0",
            ["DocumentAccess:AllowDownload"] = "false"
        };
        await using PreviewTestSite site = new(configuration, liveClient: indexes.Client);
        if (Environment.GetEnvironmentVariable("LANTERN_PREVIEW_TEST_PACKAGE") is not null)
        {
            // The packaged app owns the jobs in the shared test database.
            await site.Services.GetRequiredService<JobDispatcherService>().StopAsync(CancellationToken.None);
            await site.Services.GetRequiredService<CrawlerSchedulerService>().StopAsync(CancellationToken.None);
        }
        await site.SeedCrawlersAsync(enabled: true);
        string fixtureSources = Path.Combine(Path.GetDirectoryName(site.FilesRoot)!, "fixture-sources");
        SourceLocationFixtures.WriteAll(fixtureSources);
        foreach (string name in new[] { SourceLocationFixtures.PdfName, SourceLocationFixtures.DocxName,
            SourceLocationFixtures.OdtName, SourceLocationFixtures.TxtName, SourceLocationFixtures.HlslLfName })
            File.Copy(Path.Combine(fixtureSources, name), site.PathOf(name));
        await File.WriteAllBytesAsync(site.PathOf(SourceLocationFixtures.PptxName),
            SourceLocationFixtures.BuildPptx(3, slide => $"Slide {slide}", slide => $"indirectoverview{slide}", original: false));
        File.Copy(Path.Combine(AppContext.BaseDirectory, "data", "テスト.ppt"), site.PathOf("crawlerlegacy.ppt"));
        await WritePreviewImageAsync(site.PathOf("crawlerdiagram.png"));
        await File.WriteAllTextAsync(Path.Combine(site.BlockedRoot, "crawlerblocked.txt"), "crawlerblocked content");
        string? actualPpt = hybrid ? null : Environment.GetEnvironmentVariable("LANTERN_UX5_ACTUAL_PPT");
        if (actualPpt != null)
            File.Copy(actualPpt, site.PathOf(Path.GetFileName(actualPpt)));

        using IHost? embedder = hybrid ? EmbeddingTestHost.Create() : null;
        using CancellationTokenSource deadline = new(TimeSpan.FromMinutes(3));
        await indexes.WaitForSuccessAsync(await indexes.Client.CreateIndexAsync(documents, "id"), deadline.Token);
        if (embedder != null)
        {
            await EmbeddingTestHost.StartAsync(embedder, deadline.Token);
            await indexes.WaitForSuccessAsync(await indexes.Client.CreateIndexAsync(passages, "id"), deadline.Token);
            var configurator = site.Services.GetRequiredService<EmbedderConfigurationService>();
            await configurator.ConfigureEmbedderAsync(EmbeddingTestHost.Endpoint.AbsoluteUri, deadline.Token);
            await configurator.VerifyConnectionAsync(deadline.Token);
        }
        const string user = "crawler-preview-admin";
        string password = Guid.NewGuid().ToString("N");
        await site.Services.GetRequiredService<AdministratorAuthentication>().ProvisionAsync(user, password, deadline.Token);
        using Process? package = await StartPackageAsync(site, indexes, configuration);
        try
        {
            using IPlaywright playwright = await Playwright.CreateAsync();
            await using IBrowser browser = await playwright.Chromium.LaunchAsync(new() { Channel = "chromium" });
            IPage page = await browser.NewPageAsync(new()
            {
                BaseURL = configuration.GetValueOrDefault("Urls") ?? site.Client.BaseAddress!.AbsoluteUri,
                ViewportSize = new ViewportSize { Width = 1440, Height = 960 }
            });
            await page.GotoAsync("/account/login");
            await page.Locator("#username").FillAsync(user);
            await page.Locator("#password").FillAsync(password);
            await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/admin/?$"));
            await RunCrawlerAsync(page, site, site.AllowedCrawler, actualPpt == null ? 8 : 9, deadline.Token);
            await RunCrawlerAsync(page, site, site.BlockedCrawler, 1, deadline.Token);
            // Meilisearch completes tasks in index order. Wait behind the production upserts.
            await indexes.WaitForSuccessAsync(await indexes.Client.Index(documents).UpdateSettingsAsync(new Settings()), deadline.Token);
            if (hybrid)
                await indexes.WaitForSuccessAsync(await indexes.Client.Index(passages).UpdateSettingsAsync(new Settings()), deadline.Token);
            await page.Context.ClearCookiesAsync();
            string mode = hybrid ? "hybrid" : "keyword";
            foreach ((string query, string file, string? expected, string evidence) in new[]
            {
                ("4567 Main Street", "crawlerlegacy.ppt", "4567 Main Street", "ppt"),
                ("indirectoverview2", SourceLocationFixtures.PptxName, "indirectoverview2", "pptx"),
                ("Lightprobe sampling", SourceLocationFixtures.PdfName, SourceLocationFixtures.PdfPage9Token, "pdf"),
                ("tabletoken", SourceLocationFixtures.DocxName, "tabletoken", "docx"),
                ("odtprobetoken", SourceLocationFixtures.OdtName, "odtprobetoken", "odt"),
                ("textlinetoken", SourceLocationFixtures.TxtName, "textlinetoken", "txt"),
                ("EvaluateLighting", SourceLocationFixtures.HlslLfName, "EvaluateLighting", "source"),
                ("crawlerdiagram", "crawlerdiagram.png", null, "png")
            })
            {
                ILocator result = await SearchForFileAsync(page, mode, query, file);
                await result.Locator("button.preview-btn").ClickAsync();
                ILocator panel = page.Locator("#document-preview");
                if (file.EndsWith(".png", StringComparison.Ordinal))
                {
                    await page.WaitForFunctionAsync("() => document.querySelector('img.preview-image')?.naturalWidth === 480");
                }
                else
                {
                    if (file.EndsWith(".pdf", StringComparison.Ordinal))
                    {
                        await Assertions.Expect(panel.Locator("iframe.preview-frame")).ToBeVisibleAsync();
                        await panel.GetByRole(AriaRole.Tab, new() { Name = "Extracted text" }).ClickAsync();
                    }
                    await Assertions.Expect(panel.Locator(".preview-section").First).ToBeVisibleAsync();
                    if (expected != null)
                        await Assertions.Expect(panel.Locator(".preview-body")).ToContainTextAsync(expected);
                    if (hybrid && file.EndsWith(".pptx", StringComparison.Ordinal))
                        await Assertions.Expect(panel.Locator(".preview-body")).ToContainTextAsync("Slide 2");
                }
                await CaptureAsync(page, $"crawler-{mode}-{evidence}");
            }
            ILocator denied = await SearchForFileAsync(page, mode, "crawlerblocked", "crawlerblocked.txt");
            await Assertions.Expect(denied.Locator("button.preview-btn")).ToHaveCountAsync(0);
            await Assertions.Expect(denied.GetByText("Preview requires crawler access")).ToBeVisibleAsync();
            if (actualPpt != null)
            {
                string file = Path.GetFileName(actualPpt);
                ILocator result = await SearchForFileAsync(page, mode, Path.GetFileNameWithoutExtension(file), file);
                await result.Locator("button.preview-btn").ClickAsync();
                await Assertions.Expect(page.Locator("#document-preview .preview-section").First).ToBeVisibleAsync();
                // Only capture the user's document when an explicit screenshot path is provided.
                if (Environment.GetEnvironmentVariable("LANTERN_UX5_CAPTURE_ACTUAL_PPT") == "1")
                    await CaptureAsync(page, $"crawler-{mode}-actual-ppt");
            }
        }
        finally
        {
            if (package is { HasExited: false })
            {
                package.Kill(entireProcessTree: true);
                await package.WaitForExitAsync();
            }
        }
    }

    private static async Task RunCrawlerAsync(IPage page, PreviewTestSite site, Guid crawlerId, int files, CancellationToken ct)
    {
        await page.GotoAsync($"/admin/crawlers/{crawlerId}", new() { WaitUntil = WaitUntilState.NetworkIdle });
        await page.GetByRole(AriaRole.Button, new() { Name = "Run Now" }).ClickAsync();
        var jobs = site.Services.GetRequiredService<ICrawlerJobRepository>();
        while (true)
        {
            var (items, _) = await jobs.GetJobsPagedAsync(1, 1, crawlerId, ct: ct);
            CrawlerJob? job = items.SingleOrDefault();
            if (job is not null && job.Status is not (JobStatus.Pending or JobStatus.Running))
            {
                Assert.True(job.Status == JobStatus.Completed && job.Progress.FailedFiles == 0, job.ErrorMessage);
                Assert.Equal(files, job.Progress.IndexedFiles);
                return;
            }
            await Task.Delay(200, ct);
        }
    }

    private static async Task<ILocator> SearchForFileAsync(IPage page, string mode, string query, string file)
    {
        await page.GotoAsync($"/search?q={Uri.EscapeDataString(query)}&mode={mode}",
            new() { WaitUntil = WaitUntilState.NetworkIdle, Timeout = 45000 });
        ILocator result = page.Locator(".result-item").Filter(new() { HasText = file });
        await Assertions.Expect(result).ToHaveCountAsync(1);
        return result;
    }

    [Fact]
    public async Task ExistingIndexSupportsPreviewWithLegacyMetadata()
    {
        await using MeilisearchTestSession indexes = new();
        string documents = indexes.NewIndexUid("legacy-preview-docs");
        await indexes.WaitForSuccessAsync(await indexes.Client.CreateIndexAsync(documents, "id"));
        Dictionary<string, string?> configuration = new()
        {
            ["Meilisearch:Url"] = indexes.Settings.Endpoint.AbsoluteUri,
            ["Meilisearch:IndexName"] = documents,
            ["HybridSearch:Enabled"] = "false",
            ["DocumentPreview:AllowExtractedTextPreview"] = "false"
        };
        await using PreviewTestSite site = new(configuration, liveClient: indexes.Client);
        await site.SeedCrawlersAsync();
        const string name = "existingpreview.pdf";
        string id = await site.AddFileAsync(name, SourceLocationFixtures.BuildPdf());
        // The historical row has a canonical ID and source grant, but no MIME type or extension.
        await indexes.WaitForSuccessAsync(await indexes.Client.Index(documents).AddDocumentsAsync(new[]
        {
            new
            {
                id,
                title = "existingpreview",
                sourceId = site.AllowedCrawler.ToString(),
                sourceType = "file",
                path = site.PathOf(name),
                content = "Text in the existing index"
            }
        }, "id"));

        using Process? package = await StartPackageAsync(site, indexes, configuration);
        try
        {
            using IPlaywright playwright = await Playwright.CreateAsync();
            await using IBrowser browser = await playwright.Chromium.LaunchAsync(new() { Channel = "chromium" });
            IPage page = await browser.NewPageAsync(new() { BaseURL = configuration.GetValueOrDefault("Urls") ?? site.Client.BaseAddress!.AbsoluteUri });
            ILocator result = await SearchForFileAsync(page, "keyword", "existingpreview", name);
            await result.Locator("button.preview-btn").ClickAsync();
            await Assertions.Expect(page.Locator("#document-preview iframe.preview-frame")).ToBeVisibleAsync();
        }
        finally
        {
            if (package is { HasExited: false })
            {
                package.Kill(entireProcessTree: true);
                await package.WaitForExitAsync();
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SearchResultsOpenAuthorizedPreviews(bool hybrid)
    {
        await using MeilisearchTestSession indexes = new();
        string documents = indexes.NewIndexUid("preview-docs");
        string passages = indexes.NewIndexUid("preview-passages");
        HybridSearchOptions hybridOptions = new()
        {
            Enabled = hybrid,
            ChunkIndexName = passages,
            EmbedderName = "preview-test",
            RankingScoreThreshold = 0,
        };
        Dictionary<string, string?> configuration = new()
        {
            ["Meilisearch:Url"] = indexes.Settings.Endpoint.AbsoluteUri,
            ["Meilisearch:IndexName"] = documents,
            ["HybridSearch:Enabled"] = hybrid.ToString(),
            ["HybridSearch:ChunkIndexName"] = passages,
            ["HybridSearch:EmbedderName"] = hybridOptions.EmbedderName,
            ["HybridSearch:RankingScoreThreshold"] = "0"
        };
        PreviewLoadPause? loadPause = Environment.GetEnvironmentVariable("LANTERN_PREVIEW_TEST_PACKAGE") is null ? new() : null;
        await using PreviewTestSite site = new(configuration, liveClient: indexes.Client, configureServices: services =>
        {
            if (loadPause is null) return;
            services.AddSingleton<DocumentPreviewService>();
            services.AddSingleton<IDocumentPreviewService>(provider =>
                new PausablePreviewService(provider.GetRequiredService<DocumentPreviewService>(), loadPause));
        });
        await site.SeedCrawlersAsync();
        string webDocument = await site.AddWebPageAsync("https://intranet.example/preview-fixture");
        await using (var scope = site.Services.CreateAsyncScope())
        {
            var categories = scope.ServiceProvider.GetRequiredService<ISearchCategoryRepository>();
            await categories.CreateAsync(new SearchCategory { Key = "fixtures", Name = "Preview fixtures" });
            await categories.CreateAsync(new SearchCategory { Key = "pagination", Name = "Pagination fixtures" });
        }
        await SeedAsync(site, indexes, documents, passages);
        using IHost? embedder = hybrid ? EmbeddingTestHost.Create() : null;
        if (embedder is not null)
        {
            using CancellationTokenSource timeout = new(TimeSpan.FromMinutes(3));
            await EmbeddingTestHost.StartAsync(embedder, timeout.Token);
            var configurator = new EmbedderConfigurationService(new TestMeilisearchClientFactory(indexes.Client),
                Options.Create(hybridOptions), Options.Create(new MeilisearchOptions { IndexName = documents }),
                NullLogger<EmbedderConfigurationService>.Instance);
            await configurator.ConfigureEmbedderAsync(EmbeddingTestHost.Endpoint.AbsoluteUri, timeout.Token);
            await configurator.VerifyConnectionAsync(timeout.Token);
        }

        using Process? package = await StartPackageAsync(site, indexes, configuration);
        string origin = configuration.GetValueOrDefault("Urls") ?? site.Client.BaseAddress!.AbsoluteUri;
        try
        {
            using IPlaywright playwright = await Playwright.CreateAsync();
            await using IBrowser browser = await playwright.Chromium.LaunchAsync(new() { Channel = "chromium" });
            await using IBrowserContext context = await browser.NewContextAsync(new()
            {
                BaseURL = origin,
                ViewportSize = new() { Width = 1600, Height = 1000 },
                ReducedMotion = ReducedMotion.Reduce,
                Permissions = ["clipboard-read", "clipboard-write"],
            });
            IAPIResponse webPreview = await context.APIRequest.GetAsync(PreviewTestSite.PreviewUrl(webDocument));
            Assert.Equal((int)HttpStatusCode.Forbidden, webPreview.Status);
            IPage page = await context.NewPageAsync();
            page.SetDefaultTimeout(10000);
            await page.GotoAsync("/search", new() { WaitUntil = WaitUntilState.NetworkIdle, Timeout = 45000 });
            if (hybrid) await page.Locator("input[name=search-mode][value=Hybrid]").CheckAsync();
            await page.Locator("#search-input").FillAsync("previewcase");
            await page.GetByRole(AriaRole.Button, new() { Name = "Search", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Tab, new() { Name = "Preview fixtures", Exact = true }).ClickAsync();
            await page.WaitForURLAsync(url => url.Contains("category=fixtures", StringComparison.Ordinal));
            ILocator result = page.Locator(".result-item").Filter(new() { HasText = "previewcase notes.txt" });
            await Assertions.Expect(result.GetByRole(AriaRole.Button, new() { Name = "Preview previewcase notes.txt" })).ToBeVisibleAsync();
            await Assertions.Expect(result.GetByText("Copy Path", new() { Exact = true })).ToBeVisibleAsync();
            await Assertions.Expect(result.GetByText("Copy Dir", new() { Exact = true })).ToBeVisibleAsync();
            await Assertions.Expect(result).Not.ToContainTextAsync("Longer context for the synthetic preview fixture");
            string searchUrl = page.Url;
            string mode = hybrid ? "hybrid" : "keyword";
            string[] titles = [.. await page.Locator(".result-title").AllTextContentsAsync()];
            await CaptureAsync(page, $"{mode}-results");

            ILocator panel = page.Locator("#document-preview");
            try
            {
                if (loadPause is not null) loadPause.Enabled = true;
                await OpenAsync(page, "notes.txt");
                if (loadPause is not null)
                    await Assertions.Expect(panel.GetByRole(AriaRole.Status)).ToContainTextAsync("Loading preview");
            }
            finally
            {
                loadPause?.Release.TrySetResult();
            }
            await Assertions.Expect(panel.Locator(".preview-body")).ToContainTextAsync("Longer context for the synthetic preview fixture");
            await OpenAsync(page, SourceLocationFixtures.DocxName);
            await Assertions.Expect(panel.Locator(".preview-section").First).ToBeVisibleAsync();
            await CaptureAsync(page, $"{mode}-office");
            await OpenAsync(page, SourceLocationFixtures.OdtName);
            await Assertions.Expect(panel.Locator(".preview-section").First).ToBeVisibleAsync();
            await CaptureAsync(page, $"{mode}-opendocument");
            await OpenAsync(page, SourceLocationFixtures.HlslLfName);
            await Assertions.Expect(panel.Locator(".preview-text--mono, .preview-lines--mono").First).ToBeVisibleAsync();
            await CaptureAsync(page, $"{mode}-source");

            Task<IResponse> pdfResponse = page.WaitForResponseAsync(response =>
                new Uri(response.Url).AbsolutePath.EndsWith("/open", StringComparison.Ordinal)
                && response.Headers.GetValueOrDefault("content-type") == "application/pdf");
            await OpenAsync(page, SourceLocationFixtures.PdfName);
            IResponse pdf = await pdfResponse;
            Assert.Contains(pdf.Status, new[] { 200, 206 });
            Assert.StartsWith("inline", pdf.Headers["content-disposition"], StringComparison.Ordinal);
            bool pdfPainted = await WaitForPdfPaintAsync(panel.Locator("iframe.preview-frame"));
            await CaptureAsync(page, pdfPainted ? $"{mode}-pdf" : $"{mode}-pdf-render-error");

            await AssertSwitchWhileImageLoadsAsync(page, panel);
            await OpenAsync(page, "diagram.png");
            ILocator image = panel.Locator("img.preview-image");
            await Assertions.Expect(image).ToBeVisibleAsync();
            await page.WaitForFunctionAsync("() => document.querySelector('img.preview-image')?.naturalWidth === 480");
            await CaptureAsync(page, $"{mode}-image");

            await OpenAsync(page, "bad.png");
            await Assertions.Expect(panel.GetByText("Image could not be displayed")).ToBeVisibleAsync();
            await OpenAsync(page, "unsupported.bin");
            await Assertions.Expect(panel.Locator(".preview-message-title")).ToHaveTextAsync("Extracted content unavailable");
            await OpenAsync(page, "missing.txt");
            await Assertions.Expect(panel.GetByText("Source document unavailable")).ToBeVisibleAsync();
            await panel.GetByRole(AriaRole.Button, new() { Name = "Close preview" }).ClickAsync();
            await Assertions.Expect(panel).ToHaveCountAsync(0);
            Assert.Equal(searchUrl, page.Url);
            Assert.Equal(titles, await page.Locator(".result-title").AllTextContentsAsync());
            await Assertions.Expect(page.Locator("#search-input")).ToHaveValueAsync("previewcase");

            // Exercise the same interactive page without a browser PDF viewer.
            await context.AddInitScriptAsync("Object.defineProperty(navigator, 'pdfViewerEnabled', { value: false });");
            IPage fallback = await context.NewPageAsync();
            await fallback.GotoAsync(searchUrl, new() { WaitUntil = WaitUntilState.NetworkIdle, Timeout = 45000 });
            await OpenAsync(fallback, SourceLocationFixtures.PdfName);
            ILocator fallbackPanel = fallback.Locator("#document-preview");
            await Assertions.Expect(fallbackPanel.GetByText("Your browser does not provide an inline PDF viewer.", new() { Exact = false }))
                .ToBeVisibleAsync();
            await Assertions.Expect(fallbackPanel.Locator("iframe")).ToHaveCountAsync(0);
            await fallbackPanel.GetByRole(AriaRole.Tab, new() { Name = "Extracted text" }).ClickAsync();
            await Assertions.Expect(fallbackPanel.Locator(".preview-section").First).ToBeVisibleAsync();
            await fallback.CloseAsync();

            await page.SetViewportSizeAsync(390, 844);
            await page.Locator(".navbar-toggler").CheckAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Dark theme" }).ClickAsync();
            await OpenAsync(page, "notes.txt");
            await Assertions.Expect(panel).ToHaveAttributeAsync("aria-modal", "true");
            await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("data-theme", "dark");
            Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= innerWidth + 1"));
            await CaptureAsync(page, $"{mode}-mobile-dark");
            await panel.GetByRole(AriaRole.Button, new() { Name = "Close preview" }).PressAsync("Escape");
            await Assertions.Expect(panel).ToHaveCountAsync(0);
            Assert.Equal(searchUrl, page.Url);
            await AssertPaginatedPreviewAsync(page, hybrid);
            Assert.True(pdfPainted, "The inline PDF viewer was visible but did not paint a document page.");
        }
        finally
        {
            if (package is { HasExited: false })
            {
                package.Kill(entireProcessTree: true);
                await package.WaitForExitAsync();
            }
            if (embedder is not null) await embedder.StopAsync();
        }
    }

    private static async Task AssertPaginatedPreviewAsync(IPage page, bool hybrid)
    {
        await page.SetViewportSizeAsync(1600, 620);
        await page.GetByRole(AriaRole.Tab, new() { Name = "Pagination fixtures", Exact = true }).ClickAsync();
        await page.WaitForURLAsync(url => url.Contains("category=pagination", StringComparison.Ordinal));
        await page.Locator("#search-input").FillAsync("paginationcase");
        await page.GetByRole(AriaRole.Button, new() { Name = "Search", Exact = true }).ClickAsync();
        ILocator pagination = page.GetByRole(AriaRole.Navigation, new() { Name = "Pagination" });
        ILocator next = pagination.GetByRole(AriaRole.Link, new() { Name = "Next" });
        await Assertions.Expect(next).ToHaveAttributeAsync("href", new System.Text.RegularExpressions.Regex("q=paginationcase&"));
        await next.ClickAsync();
        await Assertions.Expect(pagination.Locator(".page-current")).ToContainTextAsync("Page 2");
        string pageTwoUrl = page.Url;
        Assert.Contains("category=pagination", pageTwoUrl, StringComparison.Ordinal);
        ILocator titles = page.Locator(".result-title");
        await Assertions.Expect(titles.Last).ToContainTextAsync("paginationcase");
        string[] order = [.. await titles.AllTextContentsAsync()];

        ILocator opener = page.Locator(".result-item").Last.Locator("button.preview-btn");
        await opener.ScrollIntoViewIfNeededAsync();
        await opener.FocusAsync();
        double scroll = await page.EvaluateAsync<double>("window.scrollY");
        Assert.True(scroll > 0, "The test must open Preview from a scrolled results page.");
        await opener.PressAsync("Enter");
        ILocator panel = page.Locator("#document-preview");
        await Assertions.Expect(panel.Locator("#document-preview-title")).ToHaveTextAsync(order[^1]);
        await Assertions.Expect(panel.Locator(".preview-body")).ToContainTextAsync("Content for the paginated document fixture");
        await panel.GetByRole(AriaRole.Button, new() { Name = "Close preview" }).PressAsync("Escape");
        await Assertions.Expect(panel).ToHaveCountAsync(0);
        await Assertions.Expect(opener).ToBeFocusedAsync();
        await page.WaitForFunctionAsync("scroll => Math.abs(window.scrollY - scroll) <= 1", scroll);
        Assert.Equal(pageTwoUrl, page.Url);
        Assert.Equal(order, await titles.AllTextContentsAsync());
        await Assertions.Expect(pagination.Locator(".page-current")).ToContainTextAsync("Page 2");
        await Assertions.Expect(page.Locator("#search-input")).ToHaveValueAsync("paginationcase");
        if (hybrid)
            await Assertions.Expect(page.Locator("input[name=search-mode][value=Hybrid]")).ToBeCheckedAsync();
    }

    private static async Task OpenAsync(IPage page, string name)
    {
        await page.GetByRole(AriaRole.Button, new() { Name = $"Preview previewcase {name}", Exact = true }).ClickAsync();
        await Assertions.Expect(page.Locator("#document-preview")).ToBeVisibleAsync();
    }

    private static async Task AssertSwitchWhileImageLoadsAsync(IPage page, ILocator panel)
    {
        TaskCompletionSource requestStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource releaseRequest = new(TaskCreationOptions.RunContinuationsAsynchronously);
        const string openRoute = "**/documents/*/open";
        async Task DelayImageAsync(IRoute route)
        {
            if (route.Request.ResourceType == "image")
            {
                requestStarted.TrySetResult();
                await releaseRequest.Task;
            }
            await route.ContinueAsync();
        }

        await page.RouteAsync(openRoute, DelayImageAsync);
        try
        {
            await OpenAsync(page, "diagram.png");
            await requestStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            ILocator image = panel.Locator("img.preview-image");
            Assert.False(await image.EvaluateAsync<bool>("image => image.complete"));
            await OpenAsync(page, "notes.txt");
            await Assertions.Expect(panel.Locator(".preview-body")).ToContainTextAsync("Longer context for the synthetic preview fixture");
            await Assertions.Expect(image).ToHaveCountAsync(0);
        }
        finally
        {
            releaseRequest.TrySetResult();
            await page.UnrouteAsync(openRoute, DelayImageAsync);
        }
    }

    private static async Task<bool> WaitForPdfPaintAsync(ILocator frame)
    {
        await Assertions.Expect(frame).ToBeVisibleAsync();
        // Chromium's isolated PDF viewer can lay out its page and thumbnails differently
        // across platforms. A rendered fixture has white paper on a dark viewer surface.
        Stopwatch wait = Stopwatch.StartNew();
        while (wait.Elapsed < TimeSpan.FromSeconds(30))
        {
            byte[] screenshot = await frame.ScreenshotAsync();
            using var image = SixLabors.ImageSharp.Image.Load<SixLabors.ImageSharp.PixelFormats.Rgba32>(screenshot);
            int light = 0;
            int dark = 0;
            for (int y = image.Height / 4; y < image.Height - 8; y += 5)
                for (int x = 8; x < image.Width - 8; x += 5)
                {
                    var pixel = image[x, y];
                    if (pixel.R > 240 && pixel.G > 240 && pixel.B > 240) light++;
                    if (pixel.R < 115 && pixel.G < 115 && pixel.B < 115) dark++;
                }
            if (light >= 150 && dark >= 150) return true;
            await Task.Delay(250);
        }
        return false;
    }

    private static async Task WritePreviewImageAsync(string path)
    {
        using var png = new SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32>(480, 270);
        for (int y = 0; y < png.Height; y++)
            for (int x = 0; x < png.Width; x++)
                png[x, y] = x / 120 % 2 == y / 90 % 2 ? new(33, 81, 114) : new(233, 182, 92);
        await using FileStream file = File.Create(path);
        await png.SaveAsync(file, new SixLabors.ImageSharp.Formats.Png.PngEncoder());
    }

    private static async Task SeedAsync(PreviewTestSite site, MeilisearchTestSession indexes, string documents, string passages)
    {
        string fixtures = Path.Combine(site.FilesRoot, "fixtures");
        SourceLocationFixtures.WriteAll(fixtures);
        File.WriteAllText(Path.Combine(fixtures, "notes.txt"),
            string.Concat(Enumerable.Repeat("This paragraph describes a controlled document fixture. ", 18)) +
            "\n\nLonger context for the synthetic preview fixture.\n\nThe final paragraph contains Japanese 日本語.");
        await WritePreviewImageAsync(Path.Combine(fixtures, "diagram.png"));
        File.WriteAllText(Path.Combine(fixtures, "bad.png"), "Invalid raster");
        File.WriteAllBytes(Path.Combine(fixtures, "unsupported.bin"), new byte[64]);
        File.WriteAllText(Path.Combine(fixtures, "missing.txt"), "File later removed");

        var processor = site.Services.GetRequiredService<IDocumentProcessingService>();
        List<SearchDocument> documentRows = [];
        List<SearchChunk> chunkRows = [];
        string[] previewNames =
        [
            SourceLocationFixtures.PdfName, SourceLocationFixtures.DocxName, SourceLocationFixtures.OdtName,
            SourceLocationFixtures.HlslLfName, "notes.txt", "diagram.png", "bad.png", "unsupported.bin", "missing.txt"
        ];
        string[] paginationNames = [.. Enumerable.Range(1, 30).Select(i => $"page-{i:00}.txt")];
        foreach (string name in paginationNames)
            File.WriteAllText(Path.Combine(fixtures, name), $"Content for the paginated document fixture {name}.");
        foreach (string name in previewNames.Concat(paginationNames))
        {
            bool paginated = name.StartsWith("page-", StringComparison.Ordinal);
            string id = await site.AddFileAsync(name, File.ReadAllBytes(Path.Combine(fixtures, name)));
            string path = site.PathOf(name);
            string title = $"{(paginated ? "paginationcase" : "previewcase")} {name}";
            string uri = new Uri(path).AbsoluteUri;
            var extracted = await processor.ProcessAsync(DocumentInput.FromFile(path), id, title, uri, site.AllowedCrawler.ToString(), "file");
            var document = new SearchDocument()
            {
                Id = id, Title = title, FileName = name, Uri = uri,
                SourceId = site.AllowedCrawler.ToString(), SourceType = "file", Extension = Path.GetExtension(name),
                CategoryIds = [paginated ? "pagination" : "fixtures"],
                Content = extracted.Document?.GetSearchableText() ?? "",
                ModifiedAt = File.GetLastWriteTimeUtc(path), Size = new FileInfo(path).Length
            };
            documentRows.Add(document);
            if (extracted.Chunks is { Count: > 0 } chunks)
                chunkRows.AddRange(chunks.Take(4).Select(chunk => chunk.WithDocumentMetadata(document)));
            else
                chunkRows.Add(new SearchChunk
                {
                    Id = ChunkIdentity.Generate(id, 0), DocumentId = id,
                    SourceId = document.SourceId, SourceType = "file", Title = title, Content = ""
                }.WithDocumentMetadata(document));
        }
        File.Delete(site.PathOf("missing.txt"));
        foreach (string index in new[] { documents, passages })
        {
            await indexes.WaitForSuccessAsync(await indexes.Client.CreateIndexAsync(index, "id"));
            await indexes.WaitForSuccessAsync(await indexes.Client.Index(index).UpdateSettingsAsync(new Settings
            {
                FilterableAttributes = ["documentId", "sourceId", "sourceType", "categoryIds"],
                SearchableAttributes = ["title", "content"]
            }));
        }
        await indexes.WaitForSuccessAsync(await indexes.Client.Index(documents).AddDocumentsAsync(documentRows, "id"));
        await indexes.WaitForSuccessAsync(await indexes.Client.Index(passages).AddDocumentsAsync(chunkRows, "id"));
    }

    private static async Task<Process?> StartPackageAsync(
        PreviewTestSite site, MeilisearchTestSession indexes, Dictionary<string, string?> configuration)
    {
        string? executable = Environment.GetEnvironmentVariable("LANTERN_PREVIEW_TEST_PACKAGE");
        if (executable is null) return null;
        executable = Path.GetFullPath(executable);
        string app = Path.GetDirectoryName(executable)!;
        string configPath = Path.GetFullPath(Path.Combine(app, "..", "config", "appsettings.json"));
        Assert.True(File.Exists(configPath), "Use an isolated package initialized with setup --portable.");
        string data = Path.GetDirectoryName(site.DatabasePath)!;
        string secrets = Path.Combine(data, "package-secrets");
        Directory.CreateDirectory(secrets);
        string master = Path.Combine(secrets, "meili-master-key.txt");
        await SecretFile.WriteAsync(master, indexes.Settings.ApiKey, default);
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        string origin = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";
        listener.Stop();
        configuration["Urls"] = origin;
        configuration["DocumentAccess:Enabled"] = "true";
        configuration["Storage:DatabasePath"] = site.DatabasePath;
        configuration["Storage:DataProtectionKeysPath"] = Path.Combine(data, "package-keys");
        configuration["SecretStore:Directory"] = secrets;
        configuration["MeilisearchProcess:MasterKeyFile"] = master;
        configuration["MeilisearchProcess:Managed"] = "false";
        configuration["Embedding:Enabled"] = "false";
        configuration["Mcp:AccessMode"] = "Disabled";
        await File.WriteAllTextAsync(configPath, JsonSerializer.Serialize(configuration));
        ProcessStartInfo start = new(executable, "--portable")
        {
            WorkingDirectory = app,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        Process process = Process.Start(start)!;
        using HttpClient probe = new() { Timeout = TimeSpan.FromSeconds(2) };
        try
        {
            for (int i = 0; i < 45 && !process.HasExited; i++)
            {
                try
                {
                    using HttpResponseMessage response = await probe.GetAsync(origin + "/search");
                    if (response.IsSuccessStatusCode) return process;
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { }
                await Task.Delay(300);
            }
            throw new InvalidOperationException("The extracted Lantern package did not start.");
        }
        catch
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            process.Dispose();
            throw;
        }
    }

    private static Task CaptureAsync(IPage page, string name)
    {
        string? folder = Environment.GetEnvironmentVariable("LANTERN_UX5_SCREENSHOTS");
        return folder is null ? Task.CompletedTask : page.ScreenshotAsync(new()
        {
            Path = Path.Combine(folder, $"{name}.png"),
            Animations = ScreenshotAnimations.Disabled
        });
    }

    private sealed class PreviewLoadPause
    {
        public volatile bool Enabled;
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class PausablePreviewService(IDocumentPreviewService inner, PreviewLoadPause pause) : IDocumentPreviewService
    {
        public bool IsEnabled => inner.IsEnabled;

        public bool IsPreviewCandidate(SearchPageItem item) => inner.IsPreviewCandidate(item);

        public async Task<DocumentPreviewResult> GetPreviewAsync(DocumentPreviewRequest request, CancellationToken cancellationToken = default)
        {
            Task<DocumentPreviewResult> preview = inner.GetPreviewAsync(request, cancellationToken);
            if (pause.Enabled) await pause.Release.Task.WaitAsync(cancellationToken);
            return await preview;
        }
    }
}
