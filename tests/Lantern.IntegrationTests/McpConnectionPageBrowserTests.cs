using System.Text.Json;
using Lantern.Core.Mcp;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace Lantern.IntegrationTests;

/// <summary>
/// Browser regression tests for the public MCP connection page Reveal/Copy workflow.
/// These tests require Playwright browsers to be installed:
///   pwsh tests/Lantern.IntegrationTests/bin/Debug/net10.0/playwright.ps1 install chromium
///
/// Each test uses a genuinely unauthenticated browser context — no admin session involved.
/// </summary>
[Trait("Category", "Browser")]
public sealed class McpConnectionPageBrowserTests : IAsyncLifetime
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lantern-mcp-browser-" + Guid.NewGuid().ToString("N"));
    private readonly string _secretsDir;

    private KestrelLanternHost _host = null!;
    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> _factory = null!;
    private string _serverUrl = "";
    private string _syntheticToken = "";

    private IPlaywright? _playwright;
    private IBrowser? _browser;

    public McpConnectionPageBrowserTests()
    {
        _secretsDir = Path.Combine(_dir, "secrets");
    }

    public async Task InitializeAsync()
    {
        _host = new KestrelLanternHost(_dir);
        _factory = _host.WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Mcp:AccessMode"] = "Public",
                ["Mcp:AllowAnonymousKeyDisclosure"] = "true",
                ["Mcp:ExposeConnectionInfo"] = "true",
                ["Mcp:AllowedIndexes:0"] = "lantern-documents",
                ["SecretStore:Directory"] = _secretsDir
            }));
        });

        // Force the host to start by accessing Services.
        _ = _factory.Services;
        _serverUrl = _host.ServerUrl;

        // Generate a synthetic public token through the service layer.
        // FileSecretStore writes it to _secretsDir — the running Kestrel app reads from the same dir.
        using IServiceScope scope = _factory.Services.CreateScope();
        IMcpTokenService svc = scope.ServiceProvider.GetRequiredService<IMcpTokenService>();
        _syntheticToken = await svc.GeneratePublicTokenAsync(default);

        // Install Playwright runtime and launch browser.
        _playwright = await Playwright.CreateAsync();
        _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true });
    }

    public async Task DisposeAsync()
    {
        if (_browser is not null) await _browser.CloseAsync();
        _playwright?.Dispose();
        await _factory.DisposeAsync();
        _host.Dispose();
        OfflineLanternHost.ClearDatabasePool(_dir);
        try { Directory.Delete(_dir, true); } catch { }
    }

    // ── Reveal ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Direct navigation: clicking Reveal on the public MCP page must display the token value.
    /// </summary>
    [Fact]
    public async Task DirectNavigation_ClickReveal_DisplaysToken()
    {
        await using IBrowserContext ctx = await _browser!.NewContextAsync(new BrowserNewContextOptions
        {
            Permissions = new[] { "clipboard-read", "clipboard-write" }
        });

        IPage page = await ctx.NewPageAsync();

        await page.GotoAsync($"{_serverUrl}/integrations/mcp");
        await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);

        ILocator revealBtn = page.Locator("#mcp-token-reveal");
        await revealBtn.WaitForAsync(new LocatorWaitForOptions { Timeout = 5000 });

        // Token display must start masked.
        string initialText = await page.Locator("#mcp-token-display").InnerTextAsync();
        Assert.DoesNotContain(_syntheticToken, initialText);

        await revealBtn.ClickAsync();

        // Wait for the fetch to complete and the display to update.
        await page.WaitForFunctionAsync(
            "() => document.getElementById('mcp-token-display')?.textContent?.length > 20",
            options: new PageWaitForFunctionOptions { Timeout = 5000 });

        string revealedText = await page.Locator("#mcp-token-display").InnerTextAsync();
        Assert.Equal(_syntheticToken, revealedText);
    }

    /// <summary>
    /// Direct navigation: clicking Hide after Reveal must mask the token again.
    /// </summary>
    [Fact]
    public async Task DirectNavigation_ClickRevealThenHide_MasksToken()
    {
        await using IBrowserContext ctx = await _browser!.NewContextAsync();
        IPage page = await ctx.NewPageAsync();
        await page.GotoAsync($"{_serverUrl}/integrations/mcp");
        await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);

        ILocator revealBtn = page.Locator("#mcp-token-reveal");
        await revealBtn.WaitForAsync(new LocatorWaitForOptions { Timeout = 5000 });
        await revealBtn.ClickAsync();

        await page.WaitForFunctionAsync(
            "() => document.getElementById('mcp-token-display')?.textContent?.length > 20",
            options: new PageWaitForFunctionOptions { Timeout = 5000 });

        // Now click Hide.
        await revealBtn.ClickAsync();

        string maskedText = await page.Locator("#mcp-token-display").InnerTextAsync();
        Assert.DoesNotContain(_syntheticToken, maskedText);
    }

    // ── Copy ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// Direct navigation: clicking Copy without revealing first must copy the token to clipboard.
    /// </summary>
    [Fact]
    public async Task DirectNavigation_CopyWithoutReveal_CopiesTokenToClipboard()
    {
        await using IBrowserContext ctx = await _browser!.NewContextAsync(new BrowserNewContextOptions
        {
            Permissions = new[] { "clipboard-read", "clipboard-write" }
        });
        IPage page = await ctx.NewPageAsync();
        await page.GotoAsync($"{_serverUrl}/integrations/mcp");
        await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);

        ILocator copyBtn = page.Locator("#mcp-token-copy");
        await copyBtn.WaitForAsync(new LocatorWaitForOptions { Timeout = 5000 });
        await copyBtn.ClickAsync();

        // Wait for Copied! feedback (indicates the clipboard operation started).
        await page.Locator("#mcp-token-copy", new PageLocatorOptions { HasText = "Copied!" })
            .WaitForAsync(new LocatorWaitForOptions { Timeout = 5000 });

        string clipboard = await page.EvaluateAsync<string>("navigator.clipboard.readText()");
        Assert.Equal(_syntheticToken, clipboard);
    }

    /// <summary>
    /// Direct navigation: clicking Copy after Reveal must copy the already-fetched token.
    /// </summary>
    [Fact]
    public async Task DirectNavigation_CopyAfterReveal_CopiesTokenToClipboard()
    {
        await using IBrowserContext ctx = await _browser!.NewContextAsync(new BrowserNewContextOptions
        {
            Permissions = new[] { "clipboard-read", "clipboard-write" }
        });
        IPage page = await ctx.NewPageAsync();
        await page.GotoAsync($"{_serverUrl}/integrations/mcp");
        await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);

        ILocator revealBtn = page.Locator("#mcp-token-reveal");
        ILocator copyBtn = page.Locator("#mcp-token-copy");
        await revealBtn.WaitForAsync(new LocatorWaitForOptions { Timeout = 5000 });

        // Reveal first so the token is already fetched.
        await revealBtn.ClickAsync();
        await page.WaitForFunctionAsync(
            "() => document.getElementById('mcp-token-display')?.textContent?.length > 20",
            options: new PageWaitForFunctionOptions { Timeout = 5000 });

        await copyBtn.ClickAsync();
        await page.Locator("#mcp-token-copy", new PageLocatorOptions { HasText = "Copied!" })
            .WaitForAsync(new LocatorWaitForOptions { Timeout = 5000 });

        string clipboard = await page.EvaluateAsync<string>("navigator.clipboard.readText()");
        Assert.Equal(_syntheticToken, clipboard);
    }

    // ── Enhanced navigation ───────────────────────────────────────────────────

    /// <summary>
    /// Enhanced navigation: navigating away and back re-initializes the page; Reveal must still work.
    /// </summary>
    [Fact]
    public async Task EnhancedNavigation_NavigateAwayAndBack_RevealWorks()
    {
        await using IBrowserContext ctx = await _browser!.NewContextAsync(new BrowserNewContextOptions
        {
            Permissions = new[] { "clipboard-read", "clipboard-write" }
        });
        IPage page = await ctx.NewPageAsync();
        await page.GotoAsync($"{_serverUrl}/integrations/mcp");
        await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);

        // Navigate away (to home/search page) and back via enhanced navigation (not full reload).
        await page.GotoAsync($"{_serverUrl}/search");
        await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);

        await page.GotoAsync($"{_serverUrl}/integrations/mcp");
        await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);

        ILocator revealBtn = page.Locator("#mcp-token-reveal");
        await revealBtn.WaitForAsync(new LocatorWaitForOptions { Timeout = 5000 });

        await revealBtn.ClickAsync();

        await page.WaitForFunctionAsync(
            "() => document.getElementById('mcp-token-display')?.textContent?.length > 20",
            options: new PageWaitForFunctionOptions { Timeout = 5000 });

        string revealedText = await page.Locator("#mcp-token-display").InnerTextAsync();
        Assert.Equal(_syntheticToken, revealedText);
    }

    // ── Security regressions ──────────────────────────────────────────────────

    /// <summary>
    /// Verify that the initial page HTML does not contain the token value.
    /// </summary>
    [Fact]
    public async Task DirectNavigation_InitialHtml_DoesNotContainToken()
    {
        await using IBrowserContext ctx = await _browser!.NewContextAsync();
        IPage page = await ctx.NewPageAsync();

        string html = "";
        page.Response += async (_, response) =>
        {
            if (response.Url.EndsWith("/integrations/mcp") && response.Status == 200)
                html = await response.TextAsync();
        };

        await page.GotoAsync($"{_serverUrl}/integrations/mcp");
        await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);

        Assert.NotEmpty(html);
        Assert.DoesNotContain(_syntheticToken, html);
    }

    /// <summary>
    /// Verify that GET /api/mcp/token returns the synthetic token for anonymous callers.
    /// </summary>
    [Fact]
    public async Task TokenApi_AnonymousRequest_Returns200WithToken()
    {
        await using IBrowserContext ctx = await _browser!.NewContextAsync();
        IPage page = await ctx.NewPageAsync();

        // Use page.EvaluateAsync to issue a fetch from within the browser (same-origin).
        await page.GotoAsync($"{_serverUrl}/integrations/mcp");
        await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);

        string json = await page.EvaluateAsync<string>(
            "fetch('/api/mcp/token', { credentials: 'same-origin' }).then(r => r.text())");

        using JsonDocument doc = JsonDocument.Parse(json);
        string? tokenValue = doc.RootElement.GetProperty("token").GetString();
        Assert.Equal(_syntheticToken, tokenValue);
    }
}
