using System.Text.Json;
using Lantern.Core.Mcp;
using Lantern.Infrastructure.Secrets;
using Lantern.Web.Administration;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace Lantern.IntegrationTests;

/// <summary>
/// Browser regression tests for the public MCP connection page Reveal/Copy workflow.
/// These tests require Playwright browsers to be installed:
///   pwsh tests/Lantern.IntegrationTests/bin/Debug/net10.0/playwright.ps1 install chromium
///
/// Each test uses a genuinely unauthenticated browser context — no admin session involved.
/// </summary>
[Trait("Category", "Browser")]
public sealed class McpConnectionPageBrowserTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const string AdminUser = "mcp-ui-admin";
    private const string AdminPassword = "mcp-ui-isolated-test-password";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lantern-mcp-browser-" + Guid.NewGuid().ToString("N"));

    private OfflineLanternHost? _host;
    private string _serverUrl = "";
    private string _syntheticToken = "";
    private string _restrictedToken = "";

    private IPlaywright? _playwright;
    private IBrowser? _browser;

    public async Task InitializeAsync()
    {
        string? externalUrl = Environment.GetEnvironmentVariable("LANTERN_MCPUI_TEST_URL");
        if (externalUrl is not null)
        {
            Assert.True(Uri.TryCreate(externalUrl, UriKind.Absolute, out Uri? url) && url.IsLoopback,
                "The external synthetic MCP fixture must use a loopback URL.");
            _serverUrl = url.GetLeftPart(UriPartial.Authority);
            string secrets = Environment.GetEnvironmentVariable("LANTERN_MCPUI_TEST_SECRETS")
                ?? throw new InvalidOperationException("The external fixture needs its isolated secrets directory.");
            _syntheticToken = await ReadFixtureTokenAsync(secrets, "public");
            _restrictedToken = await ReadFixtureTokenAsync(secrets, "restricted");
        }
        else
        {
            await StartTestApplicationAsync();
        }

        _playwright = await Playwright.CreateAsync();
        _browser = await _playwright.Chromium.LaunchAsync();
        output.WriteLine($"Lantern URL: {_serverUrl}, Chromium {_browser.Version}.");
    }

    private static async Task<string> ReadFixtureTokenAsync(string directory, string type) =>
        await SecretFile.TryReadAsync(Path.Combine(directory, $"mcp-{type}-token.txt"), default)
            ?? throw new InvalidOperationException($"The isolated fixture has no {type} token.");

    private async Task StartTestApplicationAsync()
    {
        _host = new OfflineLanternHost(_dir);
        WebApplicationFactory<Program> factory = _host.WithWebHostBuilder(b =>
        {
            b.UseStaticWebAssets();
            b.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Mcp:AccessMode"] = "Public",
                ["Mcp:AllowAnonymousKeyDisclosure"] = "true",
                ["Mcp:ExposeConnectionInfo"] = "true",
                ["Mcp:AllowedIndexes:0"] = "lantern-documents",
                ["SecretStore:Directory"] = Path.Combine(_dir, "secrets")
            }));
        });

        factory.UseKestrel(options => options.Listen(System.Net.IPAddress.Loopback, 0));
        using HttpClient client = factory.CreateClient();
        _serverUrl = client.BaseAddress!.GetLeftPart(UriPartial.Authority);

        // Issue credentials only in the isolated fixture's real secret store.
        using IServiceScope scope = factory.Services.CreateScope();
        IMcpTokenService svc = scope.ServiceProvider.GetRequiredService<IMcpTokenService>();
        _syntheticToken = await svc.GeneratePublicTokenAsync(default);
        _restrictedToken = await svc.GenerateRestrictedTokenAsync(default);
        await factory.Services.GetRequiredService<AdministratorAuthentication>().ProvisionAsync(AdminUser, AdminPassword);
    }

    public async Task DisposeAsync()
    {
        if (_browser is not null) await _browser.CloseAsync();
        _playwright?.Dispose();
        if (_host is not null)
        {
            await _host.DisposeAsync();
            OfflineLanternHost.ClearDatabasePool(_dir);
            if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
        }
    }

    private Task<IBrowserContext> CreateContextAsync(bool clipboard = false) => _browser!.NewContextAsync(new()
    {
        Permissions = clipboard ? ["clipboard-read", "clipboard-write"] : [],
        IgnoreHTTPSErrors = _serverUrl.StartsWith("https://", StringComparison.Ordinal)
    });

    // ── Reveal ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Direct navigation: clicking Reveal on the public MCP page must display the token value.
    /// </summary>
    [Fact]
    public async Task DirectNavigation_ClickReveal_DisplaysToken()
    {
        await using IBrowserContext ctx = await CreateContextAsync(clipboard: true);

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
        await using IBrowserContext ctx = await CreateContextAsync();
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
        await using IBrowserContext ctx = await CreateContextAsync(clipboard: true);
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
        await using IBrowserContext ctx = await CreateContextAsync(clipboard: true);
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

    [Fact]
    public async Task EnhancedNavigation_FromSearch_RevealAndCopyWork()
    {
        await using IBrowserContext ctx = await CreateContextAsync(clipboard: true);
        IPage page = await ctx.NewPageAsync();
        await page.GotoAsync($"{_serverUrl}/search");
        await page.WaitForFunctionAsync("() => typeof window.Blazor?.navigateTo === 'function'");
        await page.EvaluateAsync("() => { window.mcpTestDocument = true; }");
        await page.GetByRole(AriaRole.Link, new() { Name = "MCP Integration" }).ClickAsync();
        await page.Locator("#mcp-token-display").WaitForAsync();
        Assert.True(await page.EvaluateAsync<bool>("() => window.mcpTestDocument === true"),
            "The test must enter MCP via an enhanced link click in the same document.");
        Assert.DoesNotContain(await ctx.CookiesAsync(), cookie => cookie.Name == "Lantern.Admin");

        List<string> errors = [];
        page.PageError += (_, error) => errors.Add(error);
        page.Console += (_, message) => { if (message.Type == "error") errors.Add(message.Text); };
        int requests = 0;
        page.Request += (_, request) =>
        {
            if (new Uri(request.Url).AbsolutePath == "/api/mcp/token") Interlocked.Increment(ref requests);
        };
        ILocator reveal = page.Locator("#mcp-token-reveal");
        ILocator copy = page.Locator("#mcp-token-copy");
        ILocator display = page.Locator("#mcp-token-display");
        await Assertions.Expect(display).ToHaveClassAsync("mcp-token-masked");

        string seededClipboard = "lantern-test-clipboard-sentinel";
        await page.EvaluateAsync("text => navigator.clipboard.writeText(text)", seededClipboard);
        await copy.ClickAsync();
        string? copyState = await copy.TextContentAsync();
        await reveal.ClickAsync();
        try
        {
            await Assertions.Expect(reveal).ToHaveTextAsync("Hide", new() { Timeout = 4000 });
        }
        catch (PlaywrightException)
        {
            bool inlineInitialized = await page.EvaluateAsync<bool>("() => window._mcpTokenNavHandler === true");
            bool clipboardUnchanged = seededClipboard == await page.EvaluateAsync<string>("navigator.clipboard.readText()");
            Assert.Fail($"MCP actions did not reveal after enhanced navigation. Token requests: {requests}. " +
                $"Inline initialized: {inlineInitialized}. Clipboard unchanged: {clipboardUnchanged}. " +
                $"Copy label: {copyState}. Browser errors: {string.Join(" | ", errors)}");
        }
        Assert.True(_syntheticToken == await display.InnerTextAsync(), "Reveal must show the synthetic Public credential.");
        Assert.True(_syntheticToken == await page.EvaluateAsync<string>("navigator.clipboard.readText()"),
            "Copy must write the synthetic Public credential to the clipboard.");
        await Assertions.Expect(copy).ToHaveTextAsync("Copy");
        await page.EvaluateAsync("text => navigator.clipboard.writeText(text)", seededClipboard);
        await copy.ClickAsync();
        await Assertions.Expect(copy).ToHaveTextAsync("Copied!");
        Assert.True(_syntheticToken == await page.EvaluateAsync<string>("navigator.clipboard.readText()"),
            "Copy after Reveal must replace the clipboard sentinel with the synthetic Public credential.");
        await reveal.ClickAsync();
        await Assertions.Expect(display).ToHaveClassAsync("mcp-token-masked");
        await page.GetByRole(AriaRole.Link, new() { Name = "Search", Exact = true }).ClickAsync();
        await page.WaitForURLAsync("**/search");
        await page.GetByRole(AriaRole.Link, new() { Name = "MCP Integration" }).ClickAsync();
        await Assertions.Expect(display).ToHaveClassAsync("mcp-token-masked");
        await reveal.ClickAsync();
        await Assertions.Expect(reveal).ToHaveTextAsync("Hide");
        Assert.True(_syntheticToken == await display.InnerTextAsync(), "Reveal must also work on repeat navigation.");
        Assert.Empty(errors);
    }

    [Fact]
    public async Task PublicCopy_OffersManualFallbackWhenClipboardIsUnavailable()
    {
        await using IBrowserContext context = await CreateContextAsync();
        await context.AddInitScriptAsync("""
            Object.defineProperty(navigator, 'clipboard', { value: undefined });
            document.execCommand = () => false;
            """);
        IPage page = await context.NewPageAsync();
        await page.GotoAsync($"{_serverUrl}/integrations/mcp");
        var prompted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        page.Dialog += async (_, dialog) =>
        {
            bool manualCopy = dialog.Type == "prompt"
                && dialog.Message.Contains("copy the key manually", StringComparison.Ordinal)
                && dialog.DefaultValue == _syntheticToken;
            await dialog.DismissAsync();
            prompted.TrySetResult(manualCopy);
        };
        await page.Locator("#mcp-token-copy").ClickAsync();
        Assert.True(await prompted.Task.WaitAsync(TimeSpan.FromSeconds(5)),
            "Clipboard failure must offer an explicit manual copy of the synthetic Public credential.");
        await Assertions.Expect(page.Locator("#mcp-token-copy")).ToHaveTextAsync("Copy");
        await Assertions.Expect(page.Locator("#mcp-token-display")).ToHaveClassAsync("mcp-token-masked");
    }

    [Fact]
    public async Task Administrator_PublicAndRestrictedRevealAndCopyRemainFunctional()
    {
        await using IBrowserContext context = await CreateContextAsync(clipboard: true);
        IPage page = await context.NewPageAsync();
        await page.GotoAsync($"{_serverUrl}/account/login");
        await page.Locator("#username").FillAsync(AdminUser);
        await page.Locator("#password").FillAsync(AdminPassword);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await page.WaitForURLAsync("**/admin");
        await page.GotoAsync($"{_serverUrl}/admin/mcp");
        ILocator widgets = page.Locator(".mcp-token-widget");
        await Assertions.Expect(widgets).ToHaveCountAsync(2);
        foreach ((int index, string expected) in new[] { (0, _restrictedToken), (1, _syntheticToken) })
        {
            ILocator widget = widgets.Nth(index);
            ILocator display = widget.Locator(".mcp-token-display");
            ILocator copy = widget.GetByRole(AriaRole.Button, new() { Name = "Copy", Exact = true });
            await Assertions.Expect(display).ToHaveClassAsync("mcp-token-display mcp-token-masked");
            await page.EvaluateAsync("navigator.clipboard.writeText('lantern-test-clipboard-sentinel')");
            await copy.ClickAsync();
            await Assertions.Expect(widget.GetByRole(AriaRole.Button, new() { Name = "Copied!", Exact = true })).ToBeVisibleAsync();
            Assert.True(expected == await page.EvaluateAsync<string>("navigator.clipboard.readText()"),
                $"Administrator widget {index} must copy its own credential.");
            await widget.GetByRole(AriaRole.Button, new() { Name = "Reveal", Exact = true }).ClickAsync();
            await Assertions.Expect(display).ToHaveClassAsync("mcp-token-display mcp-token-revealed");
            Assert.True(expected == await display.InnerTextAsync(), $"Administrator widget {index} must reveal its own credential.");
            await widget.GetByRole(AriaRole.Button, new() { Name = "Hide", Exact = true }).ClickAsync();
            await Assertions.Expect(display).ToHaveClassAsync("mcp-token-display mcp-token-masked");
        }
    }

    // ── Security regressions ──────────────────────────────────────────────────

    /// <summary>
    /// Verify that the initial page HTML does not contain the token value.
    /// </summary>
    [Fact]
    public async Task DirectNavigation_InitialHtml_DoesNotContainToken()
    {
        await using IBrowserContext ctx = await CreateContextAsync();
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
        Assert.False(html.Contains(_syntheticToken, StringComparison.Ordinal) ||
            html.Contains(_restrictedToken, StringComparison.Ordinal), "Anonymous markup must not include either credential.");
    }

    /// <summary>
    /// Verify that GET /api/mcp/token returns the synthetic token for anonymous callers.
    /// </summary>
    [Fact]
    public async Task TokenApi_AnonymousRequest_Returns200WithToken()
    {
        await using IBrowserContext ctx = await CreateContextAsync();
        IPage page = await ctx.NewPageAsync();

        List<IResponse> scripts = [];
        page.Response += (_, response) =>
        {
            if (response.Request.ResourceType == "script") scripts.Add(response);
        };
        await page.GotoAsync($"{_serverUrl}/integrations/mcp");
        Assert.Contains(scripts, response => response.Ok &&
            Path.GetFileName(new Uri(response.Url).AbsolutePath).StartsWith("mcp-token.", StringComparison.Ordinal));
        IResponse token = await page.RunAndWaitForResponseAsync(
            () => page.Locator("#mcp-token-reveal").ClickAsync(),
            response => new Uri(response.Url).AbsolutePath == "/api/mcp/token");
        Assert.Equal(200, token.Status);
        Assert.Equal("GET", token.Request.Method);
        Assert.Null(token.Request.RedirectedFrom);
        Assert.Contains("no-store", token.Headers["cache-control"], StringComparison.Ordinal);
        Assert.StartsWith("application/json", token.Headers["content-type"], StringComparison.Ordinal);
        Assert.DoesNotContain(await ctx.CookiesAsync(), cookie => cookie.Name == "Lantern.Admin");
        using JsonDocument doc = JsonDocument.Parse(await token.TextAsync());
        Assert.Equal(2, doc.RootElement.EnumerateObject().Count());
        Assert.Equal("public", doc.RootElement.GetProperty("type").GetString());
        Assert.True(_syntheticToken == doc.RootElement.GetProperty("token").GetString(),
            "Anonymous disclosure must return only the synthetic Public credential.");
        Assert.False((await token.TextAsync()).Contains(_restrictedToken, StringComparison.Ordinal),
            "Anonymous disclosure must exclude the Restricted credential.");
        output.WriteLine($"Asset mcp-token.js: 200. GET /api/mcp/token: {token.Status}, {token.Headers["content-type"]}, " +
            $"cache-control: {token.Headers["cache-control"]}, fields: token (string), type (public).");
    }
}
