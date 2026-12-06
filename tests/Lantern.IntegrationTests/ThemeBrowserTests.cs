using Lantern.Core.Administration;
using Lantern.Core.Jobs;
using Lantern.Core.Search;
using Lantern.Web.Administration;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit.Abstractions;

namespace Lantern.IntegrationTests;

[Trait("Category", "Browser")]
[Trait("Feature", "UX3")]
public sealed class ThemeBrowserTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const string Password = "lantern-browser-test-password";
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"lantern-ux3-{Guid.NewGuid():N}");
    private OfflineLanternHost _host = null!;
    private WebApplicationFactory<Program> _app = null!;
    private IPlaywright _playwright = null!;
    private IBrowser _browser = null!;
    private Uri _url = null!;

    public async Task InitializeAsync()
    {
        _host = new OfflineLanternHost(_directory);
        _app = _host.WithWebHostBuilder(builder =>
        {
            builder.UseStaticWebAssets();
            builder.ConfigureServices(services =>
                services.AddSingleton<ISearchService>(new SearchUiTests.RecordingSearch("Lantern guide — 日本語の検索ガイド")));
        });
        _app.UseKestrel(options => options.Listen(System.Net.IPAddress.Loopback, 0));
        using HttpClient client = _app.CreateClient();
        _url = client.BaseAddress!;
        await _app.Services.GetRequiredService<AdministratorAuthentication>().ProvisionAsync("admin", Password);
        _playwright = await Playwright.CreateAsync();
        _browser = await _playwright.Chromium.LaunchAsync();
    }

    public async Task DisposeAsync()
    {
        if (_browser is not null) await _browser.DisposeAsync();
        _playwright?.Dispose();
        if (_host is not null) await _host.DisposeAsync();
        OfflineLanternHost.ClearDatabasePool(_directory);
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }

    private Task<IBrowserContext> NewContextAsync() => _browser.NewContextAsync(new()
    {
        BaseURL = _url.ToString(),
        ViewportSize = new() { Width = 1280, Height = 800 },
        Locale = "en-US",
        ColorScheme = ColorScheme.Light,
        ReducedMotion = ReducedMotion.Reduce,
        DeviceScaleFactor = 1
    });

    private static async Task SignInAsync(IPage page)
    {
        await page.GotoAsync("/account/login");
        await page.Locator("#username").FillAsync("admin");
        await page.Locator("#password").FillAsync(Password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await page.WaitForURLAsync("**/admin");
    }

    private static ILocator ThemeButton(IPage page, string preference) =>
        page.Locator($"[data-theme-value='{preference}']");

    private static async Task AssertThemeAsync(IPage page, string preference, string effective)
    {
        await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("data-theme", effective);
        await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("data-bs-theme", effective);
        await Assertions.Expect(ThemeButton(page, preference)).ToHaveAttributeAsync("aria-pressed", "true");
        await Assertions.Expect(page.Locator("[data-theme-value][aria-pressed=true]")).ToHaveCountAsync(1);
    }

    private static readonly string[] GeometrySelectors =
    [
        ".admin-nav", ".admin-navlink", ".admin-nav-icon", ".theme-toggle", ".theme-btn", ".theme-icon",
        ".admin-nav-footer", ".admin-nav-action", ".admin-main", ".admin-main h1"
    ];

    private static Task<double[][]> RectanglesAsync(IPage page, string selector) =>
        page.Locator(selector).EvaluateAllAsync<double[][]>("""
            elements => elements.map(element => {
                const {x, y, width, height} = element.getBoundingClientRect();
                return [x, y, width, height];
            })
            """);

    [Fact]
    public async Task ThemeSwitchesPreserveGeometryFocusAndPreference()
    {
        await using IBrowserContext context = await NewContextAsync();
        IPage page = await context.NewPageAsync();
        page.SetDefaultTimeout(8000);
        List<string> errors = [];
        HashSet<string> loaded = [];
        page.PageError += (_, error) => errors.Add(error);
        page.Console += (_, message) => { if (message.Type == "error") errors.Add(message.Text); };
        page.RequestFailed += (_, request) => errors.Add($"{request.Url}: {request.Failure}");
        page.Response += (_, response) =>
        {
            if (response.Status >= 400)
                errors.Add($"{response.Status} {response.Url}");
            if (response.Ok)
                loaded.Add(new Uri(response.Url).AbsolutePath);
        };
        await SignInAsync(page);
        foreach (string asset in new[] { "bootstrap", "app", "Lantern.Web", "theme", "lantern-symbol", "blazor.web" })
            Assert.Contains(loaded, path => Path.GetFileName(path).StartsWith(asset + '.', StringComparison.Ordinal));

        await ThemeButton(page, "light").ClickAsync();
        await AssertThemeAsync(page, "light", "light");
        Dictionary<string, double[][]> baseline = new();
        foreach (string selector in GeometrySelectors)
            baseline[selector] = await RectanglesAsync(page, selector);
        Assert.Equal(8, baseline[".admin-navlink"].Length);
        Assert.All(baseline[".theme-btn"], rect => Assert.Equal(new double[] { 36, 36 }, rect[2..]));
        Assert.All(baseline[".theme-icon"], rect => Assert.Equal(new double[] { 18, 18 }, rect[2..]));
        Assert.All(baseline[".admin-navlink"], rect => Assert.Equal(44, rect[3]));
        Assert.All(baseline[".admin-nav-action"], rect => Assert.Equal(44, rect[3]));
        Assert.All(baseline[".admin-nav-icon"], rect => Assert.Equal(baseline[".admin-nav-icon"][0][0], rect[0]));
        string[] decoration = await page.Locator(".admin-navlink").EvaluateAllAsync<string[]>(
            "links => links.map(link => getComputedStyle(link).textDecorationLine)");
        Assert.All(decoration, value => Assert.Equal("none", value));

        double maximumDrift = 0;
        for (int cycle = 0; cycle < 10; cycle++)
        {
            foreach (string preference in new[] { "system", "dark", "light" })
            {
                await ThemeButton(page, preference).ClickAsync();
                await AssertThemeAsync(page, preference, preference == "dark" ? "dark" : "light");
                await Assertions.Expect(ThemeButton(page, preference)).ToBeFocusedAsync();
                await page.EvaluateAsync("() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");
                foreach ((string selector, double[][] initial) in baseline)
                {
                    double[][] actual = await RectanglesAsync(page, selector);
                    Assert.Equal(initial.Length, actual.Length);
                    for (int i = 0; i < initial.Length; i++)
                        for (int coordinate = 0; coordinate < 4; coordinate++)
                        {
                            double drift = Math.Abs(actual[i][coordinate] - initial[i][coordinate]);
                            maximumDrift = Math.Max(maximumDrift, drift);
                            Assert.True(drift <= 1, $"{selector}[{i}][{coordinate}] drifted {drift:F2}px in cycle {cycle + 1} ({preference})");
                        }
                }
            }
        }
        foreach ((string selector, double[][] rects) in baseline)
            output.WriteLine($"{selector} (x, y, width, height): {System.Text.Json.JsonSerializer.Serialize(rects)}");
        output.WriteLine($"Maximum drift across 30 switches: {maximumDrift:F2} CSS px");

        await ThemeButton(page, "light").FocusAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "System theme" })).ToBeFocusedAsync();
        Assert.Equal("solid", await ThemeButton(page, "system").EvaluateAsync<string>("button => getComputedStyle(button).outlineStyle"));
        await page.Keyboard.PressAsync("Space");
        await AssertThemeAsync(page, "system", "light");
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        await AssertThemeAsync(page, "system", "dark");
        await ThemeButton(page, "light").ClickAsync();
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light });
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        await AssertThemeAsync(page, "light", "light");
        await ThemeButton(page, "dark").ClickAsync();
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light });
        await AssertThemeAsync(page, "dark", "dark");

        await page.GetByRole(AriaRole.Link, new() { Name = "Settings" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Settings", Exact = true })).ToBeVisibleAsync();
        await AssertThemeAsync(page, "dark", "dark");
        await page.GetByRole(AriaRole.Link, new() { Name = "Public search" }).ClickAsync();
        await page.WaitForURLAsync("**/search");
        await AssertThemeAsync(page, "dark", "dark");
        await page.ReloadAsync();
        await AssertThemeAsync(page, "dark", "dark");
        Assert.Empty(errors);
    }

    [Fact]
    public async Task ThemeControlsWorkWithStorageBlockedAndMeetContrastTargets()
    {
        await using IBrowserContext context = await NewContextAsync();
        await context.AddInitScriptAsync("""
            Object.defineProperty(window, 'localStorage', {
                get() { throw new DOMException('Storage is blocked', 'SecurityError'); }
            });
            """);
        IPage page = await context.NewPageAsync();
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        await page.GotoAsync("/account/login");
        await AssertThemeAsync(page, "system", "dark");
        foreach (string theme in new[] { "light", "dark" })
        {
            await ThemeButton(page, theme).PressAsync("Enter");
            await AssertThemeAsync(page, theme, theme);
            await AssertContrastAsync(page.Locator(".login-label").First, 4.5);
            await AssertContrastAsync(page.Locator(".login-submit"), 4.5);
            await AssertContrastAsync(ThemeButton(page, theme), 3);
            await AssertContrastAsync(ThemeButton(page, "system"), 3);
        }
        await page.ReloadAsync();
        await AssertThemeAsync(page, "system", "dark");

        await SignInAsync(page);
        await AssertContrastAsync(page.Locator(".admin-navlink.active"), 4.5);
        await AssertContrastAsync(page.Locator(".admin-navlink").Last, 4.5);
        await AssertContrastAsync(page.Locator(".admin-nav-action").Last, 4.5);
    }

    private async Task AssertContrastAsync(ILocator element, double minimum)
    {
        double ratio = await element.EvaluateAsync<double>("""
            element => {
                const channels = rgb => rgb.match(/[\d.]+/g).map(Number);
                const luminance = color => color.reduce((sum, channel, index) => {
                    const s = channel / 255;
                    const linear = s <= 0.04045 ? s / 12.92 : ((s + 0.055) / 1.055) ** 2.4;
                    return sum + linear * [0.2126, 0.7152, 0.0722][index];
                }, 0);
                const layers = [];
                for (let node = element; node; node = node.parentElement) {
                    const [r, g, b, alpha = 1] = channels(getComputedStyle(node).backgroundColor);
                    layers.unshift({rgb: [r, g, b], alpha});
                    if (alpha === 1) break;
                }
                const background = layers.reduce((under, {rgb, alpha}) =>
                    rgb.map((channel, i) => channel * alpha + under[i] * (1 - alpha)), [255, 255, 255]);
                const [dark, light] = [luminance(channels(getComputedStyle(element).color)), luminance(background)]
                    .sort((a, b) => a - b);
                return (light + 0.05) / (dark + 0.05);
            }
            """);
        output.WriteLine($"{element}: {ratio:F2}:1");
        Assert.True(ratio >= minimum, $"{element} contrast was {ratio:F2}:1, expected {minimum:F1}:1");
    }

    [Fact]
    public async Task PagesFitResponsiveViewportsAndZoomEquivalentWidths()
    {
        var category = new SearchCategory { Key = "reports", Name = "Reports — 技術資料と検索結果の検証" };
        Guid fileCrawler;
        Guid webCrawler;
        Guid job;
        await using (var scope = _app.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ISearchCategoryRepository>().CreateAsync(category);
            CrawlerManagementService crawlers = scope.ServiceProvider.GetRequiredService<CrawlerManagementService>();
            fileCrawler = await crawlers.CreateAsync("技術資料 — File crawler", false, new() { RootPath = _directory });
            webCrawler = await crawlers.CreateWebAsync("Web crawler", false, new() { StartUrls = ["https://example.test/"] });
            job = await scope.ServiceProvider.GetRequiredService<ICrawlerJobRepository>().CreateJobAsync(new()
            {
                CrawlerId = fileCrawler,
                CrawlerName = "技術資料 — File crawler",
                Status = JobStatus.Completed,
                CreatedAt = DateTimeOffset.UnixEpoch
            });
        }

        await using IBrowserContext context = await NewContextAsync();
        IPage page = await context.NewPageAsync();
        await SignInAsync(page);
        (int Width, int Height)[] viewports =
        [
            (1920, 1080), (1440, 900), (1280, 720), (1024, 768), (768, 1024), (390, 844)
        ];
        foreach (string path in new[]
        {
            "/admin", "/admin/crawlers", "/admin/crawlers/create", "/admin/crawlers/web/create",
            $"/admin/crawlers/{fileCrawler}", $"/admin/crawlers/{fileCrawler}/edit", $"/admin/crawlers/{fileCrawler}/schedule",
            $"/admin/crawlers/web/{webCrawler}/edit",
            "/admin/categories", "/admin/categories/create", $"/admin/categories/{category.Id}/edit",
            "/admin/jobs", $"/admin/jobs/{job}",
            "/admin/index", "/admin/settings", "/admin/mcp", "/admin/system",
            "/", "/search", "/search?q=Lantern", "/account/login", "/account/denied", "/about", "/integrations/mcp",
            "/Error", "/not-found"
        })
        {
            Assert.True((await page.GotoAsync(path))?.Ok, path);
            await Assertions.Expect(page.Locator("main")).ToBeVisibleAsync();
            foreach ((int width, int height) in viewports)
                foreach (double zoom in new[] { 1.0, 1.25, 1.5, 2.0 })
                {
                    await page.SetViewportSizeAsync((int)(width / zoom), (int)(height / zoom));
                    string[] overflow = await page.EvaluateAsync<string[]>("""
                    () => {
                        const root = document.documentElement;
                        if (root.scrollWidth <= root.clientWidth + 1) return [];
                        const elements = [...document.querySelectorAll('body *')].filter(element =>
                            element.getBoundingClientRect().right > root.clientWidth + 1 && !element.closest('.table-responsive')
                        ).map(element => element.tagName + '.' + element.getAttribute('class')).slice(0, 8);
                        return [`${root.scrollWidth}px in ${root.clientWidth}px`, ...elements];
                    }
                    """);
                    Assert.True(overflow.Length == 0,
                        $"{path} overflowed at {width}×{height}, {zoom:P0} equivalent layout viewport: {string.Join(", ", overflow)}");
                    if (path.StartsWith("/admin", StringComparison.Ordinal))
                        Assert.True(await page.EvaluateAsync<bool>("""
                        () => document.querySelector('.admin-navlist').getBoundingClientRect().bottom <=
                            document.querySelector('.admin-nav-footer').getBoundingClientRect().top + 1
                        """), $"Navigation overlapped footer on {path} at {width}×{height}, {zoom:P0}");
                }
        }

        await page.SetViewportSizeAsync(390, 844);
        await page.GotoAsync("/search");
        await page.GetByRole(AriaRole.Checkbox, new() { Name = "Navigation menu" }).PressAsync("Space");
        await ThemeButton(page, "dark").PressAsync("Enter");
        await AssertThemeAsync(page, "dark", "dark");

        await page.GotoAsync("/admin/crawlers");
        ILocator table = page.Locator(".table-responsive[aria-label='Crawlers table']");
        await Assertions.Expect(table).ToBeVisibleAsync();
        await page.WaitForFunctionAsync("""
            () => {
                const region = document.querySelector('.table-responsive[aria-label="Crawlers table"]');
                return region && region.scrollWidth > region.clientWidth;
            }
            """);
        await table.FocusAsync();
        await page.Keyboard.PressAsync("ArrowRight");
        await page.WaitForFunctionAsync("() => document.querySelector('[aria-label=\"Crawlers table\"]').scrollLeft > 0");
        // The action is inside the scrolling table. Open and cancel the confirmation.
        await table.GetByRole(AriaRole.Button, new() { Name = "Delete", Exact = true }).First.ClickAsync();
        ILocator dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Delete confirmation" });
        await Assertions.Expect(dialog).ToBeVisibleAsync();
        Assert.True(await dialog.EvaluateAsync<bool>("dialog => dialog.getBoundingClientRect().right <= innerWidth"));
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Cancel" }).PressAsync("Enter");
        await Assertions.Expect(dialog).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task ChromiumBrowserZoomPreservesReflow()
    {
        // Headless Chromium lacks the browser zoom menu. Set the actual tab zoom
        // through an unpacked test extension and verify the resulting device pixel ratio.
        string extension = Path.Combine(_directory, "zoom-extension");
        Directory.CreateDirectory(extension);
        await File.WriteAllTextAsync(Path.Combine(extension, "manifest.json"), """
            {
                "name": "Lantern test zoom",
                "version": "1.0",
                "manifest_version": 3,
                "background": { "service_worker": "worker.js" },
                "content_scripts": [{
                    "matches": ["http://127.0.0.1/*", "http://localhost/*"],
                    "js": ["content.js"]
                }]
            }
            """);
        await File.WriteAllTextAsync(Path.Combine(extension, "worker.js"), """
            chrome.runtime.onMessage.addListener(({zoom}, sender) => {
                chrome.tabs.setZoom(sender.tab.id, zoom);
            });
            """);
        await File.WriteAllTextAsync(Path.Combine(extension, "content.js"), """
            document.addEventListener('lantern-zoom-test', () => {
                chrome.runtime.sendMessage({zoom: Number(document.documentElement.dataset.ux3Zoom)});
            });
            document.documentElement.dataset.ux3ZoomReady = 'true';
            """);

        await using IBrowserContext context = await _playwright.Chromium.LaunchPersistentContextAsync(
            Path.Combine(_directory, "zoom-profile"), new()
            {
                Channel = "chromium",
                Args = [$"--disable-extensions-except={extension}", $"--load-extension={extension}"],
                BaseURL = _url.ToString(),
                ViewportSize = new() { Width = 1280, Height = 720 },
                DeviceScaleFactor = 1,
                ReducedMotion = ReducedMotion.Reduce
            });
        IPage page = Assert.Single(context.Pages);
        page.SetDefaultTimeout(10000);
        await SignInAsync(page);

        foreach (string path in new[] { "/admin", "/admin/settings", "/search?q=Lantern" })
        {
            await page.GotoAsync(path);
            await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("data-ux3-zoom-ready", "true");
            foreach (double zoom in new[] { 1.0, 1.25, 1.5, 2.0 })
            {
                await page.EvaluateAsync("""
                    zoom => {
                        document.documentElement.dataset.ux3Zoom = zoom;
                        document.dispatchEvent(new Event('lantern-zoom-test'));
                    }
                    """, zoom);
                await page.WaitForFunctionAsync("zoom => Math.abs(devicePixelRatio - zoom) < 0.01", zoom);
                Assert.True(await page.EvaluateAsync<bool>(
                    "() => document.documentElement.scrollWidth <= document.documentElement.clientWidth + 1"),
                    $"{path} overflowed at actual Chromium zoom {zoom:P0}.");
            }
        }
    }

    [Fact]
    public async Task VisualBaselines()
    {
        await using IBrowserContext context = await NewContextAsync();
        IPage page = await context.NewPageAsync();
        await SignInAsync(page);
        string? candidateDirectory = System.Environment.GetEnvironmentVariable("LANTERN_UX3_CAPTURE");

        foreach ((string name, string path) in new (string, string)[]
        {
            ("search", "/search"), ("results", "/search?q=Lantern"),
            ("overview", "/admin"), ("crawlers", "/admin/crawlers"),
            ("settings", "/admin/settings"), ("system", "/admin/system")
        })
        {
            IResponse? navigation = await page.GotoAsync(path);
            Assert.True(navigation?.Ok, path);
            if (name == "results")
                await page.GetByText("Lantern guide — 日本語の検索ガイド", new() { Exact = true }).First.WaitForAsync();

            foreach (string theme in new[] { "light", "dark" })
            {
                await ThemeButton(page, theme).ClickAsync();
                await AssertThemeAsync(page, theme, theme);
                await page.Mouse.MoveAsync(1279, 799);
                string filename = $"{name}-{theme}.png";
                string screenshot = Path.Combine(candidateDirectory
                    ?? Path.Combine(AppContext.BaseDirectory, "ux3-actual"), filename);
                byte[] actual = await page.ScreenshotAsync(new()
                {
                    Path = screenshot,
                    Animations = ScreenshotAnimations.Disabled,
                    Mask = [page.Locator("dt").Filter(new() { HasTextRegex = new("^Uptime$|^Runtime$|^Version$") }).Locator("xpath=following-sibling::dd[1]")],
                    MaskColor = await page.Locator("body").EvaluateAsync<string>("body => getComputedStyle(body).backgroundColor")
                });
                if (candidateDirectory is null)
                    CompareScreenshot(Path.Combine(AppContext.BaseDirectory, "ux3-baselines", filename), actual, screenshot);
            }
        }
    }

    private static void CompareScreenshot(string baseline, byte[] screenshot, string actualPath)
    {
        using Image<Rgba32> expected = Image.Load<Rgba32>(baseline);
        using Image<Rgba32> actual = Image.Load<Rgba32>(screenshot);
        Assert.Equal((expected.Width, expected.Height), (actual.Width, actual.Height));
        int different = 0;
        expected.ProcessPixelRows(actual, (expectedPixels, actualPixels) =>
        {
            for (int y = 0; y < expectedPixels.Height; y++)
            {
                Span<Rgba32> expectedRow = expectedPixels.GetRowSpan(y);
                Span<Rgba32> actualRow = actualPixels.GetRowSpan(y);
                for (int x = 0; x < expectedRow.Length; x++)
                {
                    Rgba32 left = expectedRow[x], right = actualRow[x];
                    if (Math.Abs(left.R - right.R) > 24 || Math.Abs(left.G - right.G) > 24 || Math.Abs(left.B - right.B) > 24)
                        different++;
                }
            }
        });
        double fraction = (double)different / (expected.Width * expected.Height);
        Assert.True(fraction <= 0.006, $"{Path.GetFileName(baseline)} differs by {fraction:P2}. Candidate: {actualPath}");
    }
}
