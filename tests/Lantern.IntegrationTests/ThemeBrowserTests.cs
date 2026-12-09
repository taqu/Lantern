using System.Text.RegularExpressions;
using Lantern.Core.Administration;
using Lantern.Core.Jobs;
using Lantern.Core.Search;
using Lantern.Web.Administration;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using SkiaSharp;
using Xunit.Abstractions;

namespace Lantern.IntegrationTests;

[Trait("Feature", "UX3")]
public sealed class ThemeBrowserTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const string Password = "lantern-browser-test-password";
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"lantern-ux3-{Guid.NewGuid():N}");
    private readonly string? _phaseLog = Environment.GetEnvironmentVariable("LANTERN_UX3_PHASE_LOG");
    private readonly Lock _phaseLogLock = new();
    private OfflineLanternHost _host = null!;
    private WebApplicationFactory<Program> _app = null!;
    private IPlaywright _playwright = null!;
    private IBrowser _browser = null!;
    private Uri _url = null!;
    private static readonly Regex UrlInMessage = new(@"(?:https?|wss?)://[^\s'""<>]+", RegexOptions.Compiled);

    public async Task InitializeAsync()
    {
        RecordPhase("Starting Lantern");
        _host = new OfflineLanternHost(_directory);
        _app = _host.WithWebHostBuilder(builder =>
        {
            builder.UseStaticWebAssets();
            builder.ConfigureLogging(logging =>
            {
                logging.AddProvider(new BrowserTestLoggerProvider(output));
                logging.AddFilter<BrowserTestLoggerProvider>(null, LogLevel.None);
                logging.AddFilter<BrowserTestLoggerProvider>("Microsoft.AspNetCore.SignalR.HubConnection", LogLevel.Debug);
                logging.AddFilter<BrowserTestLoggerProvider>("Microsoft.AspNetCore.Http.Connections.Internal.HttpConnectionDispatcher", LogLevel.Debug);
                logging.AddFilter<BrowserTestLoggerProvider>("Microsoft.AspNetCore.Http.Connections.Internal.Transports.WebSocketsTransport", LogLevel.Debug);
                logging.AddFilter<BrowserTestLoggerProvider>("Microsoft.AspNetCore.Components.Server.Circuits.CircuitHost", LogLevel.Debug);
            });
            builder.ConfigureServices(services =>
                services.AddSingleton<ISearchService>(new SearchUiTests.RecordingSearch("Lantern guide — 日本語の検索ガイド")));
        });
        _app.UseKestrel(options => options.Listen(System.Net.IPAddress.Loopback, 0));
        using HttpClient client = _app.CreateClient();
        _url = client.BaseAddress!;
        await _app.Services.GetRequiredService<AdministratorAuthentication>().ProvisionAsync("admin", Password);
        RecordPhase("Starting Chromium");
        _playwright = await Playwright.CreateAsync();
        _browser = await _playwright.Chromium.LaunchAsync();
        RecordPhase("Chromium started");
    }

    public async Task DisposeAsync()
    {
        RecordPhase("Closing Chromium");
        if (_browser is not null) await _browser.DisposeAsync();
        _playwright?.Dispose();
        RecordPhase("Stopping Lantern");
        if (_host is not null) await _host.DisposeAsync();
        OfflineLanternHost.ClearDatabasePool(_directory);
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
        RecordPhase("Fixture disposed");
    }

    private void RecordPhase(string message)
    {
        output.WriteLine(message);
        if (_phaseLog is not null)
        {
            lock (_phaseLogLock)
                File.AppendAllText(_phaseLog, $"{DateTimeOffset.UtcNow:O} {message}{Environment.NewLine}");
        }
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

    private static async Task<IRequest> NavigateByLinkAsync(IPage page, string link, string path)
    {
        await page.EvaluateAsync("""
            path => {
                window.ux3CompletedNavigation = null;
                const complete = () => {
                    if (location.pathname !== path) return;
                    window.ux3CompletedNavigation = path;
                    Blazor.removeEventListener('enhancednavigationend', complete);
                };
                Blazor.addEventListener('enhancednavigationend', complete);
            }
            """, path);
        IResponse navigation = await page.RunAndWaitForResponseAsync(
            () => page.GetByRole(AriaRole.Link, new() { Name = link }).ClickAsync(),
            response => response.Request.Method == "GET" && new Uri(response.Url).AbsolutePath == path);
        Assert.True(navigation.Ok, $"{path} returned HTTP {navigation.Status}.");
        await page.WaitForFunctionAsync("path => window.ux3CompletedNavigation === path", path);
        await page.WaitForURLAsync($"**{path}");
        return navigation.Request;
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
    [Trait("Category", "Browser")]
    public async Task ThemeSwitchesPreserveGeometryFocusAndPreference()
    {
        await using IBrowserContext context = await NewContextAsync();
        IPage page = await context.NewPageAsync();
        page.SetDefaultTimeout(8000);
        List<string> errors = [];
        List<IRequest> failedRequests = [];
        HashSet<string> loaded = [];
        void ReportError(string error)
        {
            error = RedactUrlQueries(error);
            errors.Add(error);
            RecordPhase(error);
        }
        page.PageError += (_, error) => ReportError($"Page error: {error}");
        page.Console += (_, message) =>
        {
            if (message.Type == "error")
                ReportError($"Console error: {message.Text}");
        };
        page.FrameNavigated += (_, frame) =>
        {
            if (frame == page.MainFrame)
                output.WriteLine($"Navigated: {SafeUrl(frame.Url)}");
        };
        page.RequestFailed += (_, request) =>
        {
            failedRequests.Add(request);
            RecordPhase(DescribeFailedRequest(request));
        };
        page.Request += (_, request) =>
        {
            if (IsRelevantRequest(request))
                output.WriteLine($"Request: {request.Method} {SafeUrl(request.Url)}");
        };
        page.WebSocket += (_, socket) =>
        {
            output.WriteLine($"WebSocket opened: {SafeUrl(socket.Url)}");
            socket.SocketError += (_, error) => ReportError($"WebSocket error: {error}");
        };
        page.Response += (_, response) =>
        {
            string status = $"Response: {response.Status} {response.Request.Method} {SafeUrl(response.Url)}";
            if (response.Status >= 400)
                ReportError(status);
            else if (IsRelevantRequest(response.Request))
                output.WriteLine(status);
            if (response.Ok)
                loaded.Add(new Uri(response.Url).AbsolutePath);
        };
        RecordPhase("Signing in");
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

        RecordPhase("Opening Settings");
        IRequest settingsNavigation = await NavigateByLinkAsync(page, "Settings", "/admin/settings");
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Settings", Exact = true })).ToBeVisibleAsync();
        await AssertThemeAsync(page, "dark", "dark");
        RecordPhase("Opening Public search");
        IRequest searchNavigation = await NavigateByLinkAsync(page, "Public search", "/search");
        await WaitForInteractiveSearchAsync(page);
        await AssertThemeAsync(page, "dark", "dark");
        RecordPhase("Reloading Public search");
        await page.ReloadAsync();
        await WaitForInteractiveSearchAsync(page);
        await AssertThemeAsync(page, "dark", "dark");
        RecordPhase("Closing browser context");
        await context.CloseAsync();
        foreach (IRequest request in failedRequests)
        {
            // Chromium can report an aborted fetch after the enhanced page is received.
            // Require the exact successful navigation request and the rendered destination.
            if (request is { Method: "GET", ResourceType: "fetch", Failure: "net::ERR_ABORTED" }
                && (request == settingsNavigation || request == searchNavigation))
            {
                output.WriteLine($"Completed enhanced navigation despite Chromium cancellation: {SafeUrl(request.Url)}");
                continue;
            }
            errors.Add(DescribeFailedRequest(request));
        }
        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
    }

    private static string DescribeFailedRequest(IRequest request) =>
        $"Request failed: {request.Method} {SafeUrl(request.Url)}: {request.Failure}";

    private static Task WaitForInteractiveSearchAsync(IPage page) =>
        Assertions.Expect(page.Locator(".search-page")).ToHaveAttributeAsync("data-interactive", "true");

    private static string SafeUrl(string url)
    {
        return Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
            ? uri.GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.UriEscaped)
            : "[invalid URL]";
    }

    private static string RedactUrlQueries(string message) =>
        UrlInMessage.Replace(message, match => SafeUrl(match.Value));

    private static bool IsRelevantRequest(IRequest request)
    {
        string path = new Uri(request.Url).AbsolutePath;
        return request.IsNavigationRequest || path is "/admin/settings" or "/search"
            || path.StartsWith("/_blazor", StringComparison.Ordinal);
    }

    private sealed class BrowserTestLoggerProvider(ITestOutputHelper output) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new BrowserTestLogger(output, categoryName);
        public void Dispose() { }
    }

    private sealed class BrowserTestLogger(ITestOutputHelper output, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            // Limit verbose events to lifecycle messages. Hub invocations can contain protected circuit data.
            if (logLevel < LogLevel.Warning && !IsLifecycleEvent(category, eventId.Id))
                return;
            output.WriteLine(RedactUrlQueries($"Server {logLevel} {category} [{eventId.Id}]: {formatter(state, exception)}"));
            if (exception is not null)
                output.WriteLine(RedactUrlQueries(exception.ToString()));
        }

        private static bool IsLifecycleEvent(string category, int eventId) => category switch
        {
            "Microsoft.AspNetCore.SignalR.HubConnectionHandler" => eventId is 5 or 6,
            "Microsoft.AspNetCore.SignalR.HubConnectionContext" => eventId is 1,
            "Microsoft.AspNetCore.Http.Connections.Internal.HttpConnectionDispatcher" => eventId is 4 or 10,
            "Microsoft.AspNetCore.Http.Connections.Internal.Transports.WebSocketsTransport" => eventId is 1 or 2 or 4,
            "Microsoft.AspNetCore.Components.Server.Circuits.CircuitHost" => eventId is 100 or 101 or 106 or 107 or 108 or 111 or 112,
            _ => false
        };
    }

    [Fact]
    [Trait("Category", "Browser")]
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
    [Trait("Category", "Browser")]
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
        await Assertions.Expect(table).ToBeFocusedAsync();
        await table.PressAsync("ArrowRight");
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
    [Trait("Category", "Browser")]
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
    [Trait("Category", "VisualRegression")]
    public async Task VisualBaselines()
    {
        Assert.True(OperatingSystem.IsLinux(), "Run UX-3 visual regression in the Linux Playwright reference image.");
        output.WriteLine($"Chromium {_browser.Version} at 1280×800 CSS px, device scale 1, en-US, reduced motion");
        await using IBrowserContext context = await NewContextAsync();
        IPage page = await context.NewPageAsync();
        await SignInAsync(page);
        string artifacts = Environment.GetEnvironmentVariable("LANTERN_UX3_VISUAL_ARTIFACTS")
            ?? Path.Combine(AppContext.BaseDirectory, "ux3-visual");
        List<string> differences = [];

        foreach ((string name, string path) in new (string, string)[]
        {
            ("search", "/search"), ("results", "/search?q=Lantern"),
            ("overview", "/admin"), ("crawlers", "/admin/crawlers"),
            ("settings", "/admin/settings"), ("system", "/admin/system")
        })
        {
            IResponse? navigation = await page.GotoAsync(path);
            Assert.True(navigation?.Ok, path);
            if (name is "search" or "results")
                await WaitForInteractiveSearchAsync(page);
            if (name == "results")
                await page.GetByText("Lantern guide — 日本語の検索ガイド", new() { Exact = true }).First.WaitForAsync();

            foreach (string theme in new[] { "light", "dark" })
            {
                await ThemeButton(page, theme).ClickAsync();
                await AssertThemeAsync(page, theme, theme);
                await page.Mouse.MoveAsync(1279, 799);
                await page.EvaluateAsync("async () => { await document.fonts.ready; }");
                string filename = $"{name}-{theme}.png";
                byte[] actual = await page.ScreenshotAsync(new()
                {
                    Path = Path.Combine(artifacts, "candidate", filename),
                    Animations = ScreenshotAnimations.Disabled,
                    Mask = [page.Locator("dt").Filter(new() { HasTextRegex = new("^Uptime$|^Runtime$|^Version$") }).Locator("xpath=following-sibling::dd[1]")],
                    MaskColor = await page.Locator("body").EvaluateAsync<string>("body => getComputedStyle(body).backgroundColor")
                });
                string? error = CompareScreenshot(filename, actual, artifacts);
                if (error is not null) differences.Add(error);
            }
        }
        Assert.True(differences.Count == 0, string.Join(Environment.NewLine, differences));
    }

    private string? CompareScreenshot(string filename, byte[] screenshot, string artifacts)
    {
        string baseline = Path.Combine(AppContext.BaseDirectory, "ux3-baselines", filename);
        if (!File.Exists(baseline))
            return $"Missing approved Linux baseline for {filename}. Candidate: {Path.Combine(artifacts, "candidate", filename)}";

        string baselineDirectory = Path.Combine(artifacts, "baseline");
        Directory.CreateDirectory(baselineDirectory);
        File.Copy(baseline, Path.Combine(baselineDirectory, filename), overwrite: true);

        using var expected = SKBitmap.Decode(baseline);
        using var actual = SKBitmap.Decode(screenshot);
        Assert.NotNull(expected);
        Assert.NotNull(actual);
        if (expected.Width != actual.Width || expected.Height != actual.Height)
            return $"{filename} has dimensions {actual.Width}×{actual.Height}, expected {expected.Width}×{expected.Height}.";

        using var difference = new SKBitmap(expected.Width, expected.Height);
        SKColor[] expectedPixels = expected.Pixels;
        SKColor[] actualPixels = actual.Pixels;
        SKColor[] differencePixels = new SKColor[expectedPixels.Length];
        int different = 0;
        for (int i = 0; i < expectedPixels.Length; i++)
        {
            SKColor left = expectedPixels[i], right = actualPixels[i];
            bool changed = Math.Abs(left.Red - right.Red) > 24
                || Math.Abs(left.Green - right.Green) > 24
                || Math.Abs(left.Blue - right.Blue) > 24;
            if (changed) different++;
            byte gray = (byte)((left.Red + left.Green + left.Blue) / 9);
            differencePixels[i] = changed ? SKColors.Magenta : new SKColor(gray, gray, gray);
        }
        difference.Pixels = differencePixels;
        string diffDirectory = Path.Combine(artifacts, "difference");
        Directory.CreateDirectory(diffDirectory);
        using SKData encoded = difference.Encode(SKEncodedImageFormat.Png, 100);
        using var file = File.Create(Path.Combine(diffDirectory, filename));
        encoded.SaveTo(file);

        double fraction = (double)different / expectedPixels.Length;
        string summary = $"{filename} differs by {fraction:P2} ({different:N0} pixels)";
        output.WriteLine(summary);
        return fraction <= 0.006 ? null : $"{summary}. Images: {artifacts}";
    }
}
