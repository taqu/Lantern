using Lantern.Core.Mcp;
using Lantern.Infrastructure.Secrets;
using Lantern.Web.Administration;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace Lantern.IntegrationTests;

[Trait("Category", "Browser")]
[Trait("Feature", "McpCredentialState")]
public sealed class McpCredentialBrowserTests
{
    [Theory]
    [InlineData(McpAccessMode.Public)]
    [InlineData(McpAccessMode.Restricted)]
    [InlineData(McpAccessMode.Disabled)]
    public async Task PublicAndRestrictedCredentialLifecycle(McpAccessMode mode)
    {
        string directory = Path.Combine(Path.GetTempPath(), $"lantern-mcp-state-{Guid.NewGuid():N}");
        try
        {
            await using OfflineLanternHost host = new(directory);
            await using WebApplicationFactory<Program> app = host.WithWebHostBuilder(builder =>
            {
                builder.UseStaticWebAssets();
                builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Mcp:AccessMode"] = mode.ToString(),
                    ["Mcp:AllowAnonymousKeyDisclosure"] = "true",
                    ["Mcp:ExposeConnectionInfo"] = "true",
                    ["Mcp:AllowedIndexes:0"] = "test-documents",
                    ["SecretStore:Directory"] = Path.Combine(directory, "secrets")
                }));
            });
            app.UseKestrel(options => options.Listen(System.Net.IPAddress.Loopback, 0));
            using HttpClient client = app.CreateClient();
            const string password = "mcp-state-isolated-browser-password";
            await app.Services.GetRequiredService<AdministratorAuthentication>().ProvisionAsync("admin", password);

            using IPlaywright playwright = await Playwright.CreateAsync();
            await using IBrowser browser = await playwright.Chromium.LaunchAsync();
            await using IBrowserContext admin = await browser.NewContextAsync(new()
            {
                BaseURL = client.BaseAddress!.ToString(),
                ViewportSize = new() { Width = 1280, Height = 960 },
                Permissions = ["clipboard-read", "clipboard-write"],
                ReducedMotion = ReducedMotion.Reduce
            });
            await using IBrowserContext anonymous = await browser.NewContextAsync(new()
            {
                BaseURL = client.BaseAddress.ToString(),
                ViewportSize = new() { Width = 1280, Height = 960 },
                ReducedMotion = ReducedMotion.Reduce
            });
            IPage page = await admin.NewPageAsync();
            await page.GotoAsync("/account/login");
            await page.Locator("#username").FillAsync("admin");
            await page.Locator("#password").FillAsync(password);
            await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
            await page.WaitForURLAsync("**/admin");
            await page.GotoAsync("/admin/mcp");
            IPage publicPage = await anonymous.NewPageAsync();
            await publicPage.GotoAsync("/integrations/mcp");

            IMcpTokenService service = app.Services.GetRequiredService<IMcpTokenService>();
            ISecretStore store = app.Services.GetRequiredService<ISecretStore>();
            ILocator restricted = page.GetByRole(AriaRole.Region, new() { Name = "Restricted Token", Exact = true });
            ILocator shared = page.GetByRole(AriaRole.Region, new() { Name = "Public Token", Exact = true });
            foreach (ILocator credential in new[] { restricted, shared })
            {
                await AssertUnavailableAsync(credential, "Not generated");
                await Assertions.Expect(Value(credential, "Issued")).ToHaveTextAsync("Not available");
                await Assertions.Expect(credential.Locator("time")).ToHaveCountAsync(0);
                await Assertions.Expect(credential.GetByRole(AriaRole.Button, new() { NameRegex = new("^Generate ") })).ToBeEnabledAsync();
            }
            await Assertions.Expect(publicPage.Locator("#mcp-token-container")).ToHaveCountAsync(0);
            if (mode == McpAccessMode.Public)
            {
                await Assertions.Expect(publicPage.GetByText("A Public token has not been generated.", new() { Exact = false })).ToBeVisibleAsync();
                await CaptureAsync(page, "admin-ungenerated");
                await CaptureAsync(publicPage, "public-ungenerated");
            }

            string restrictedToken = await GenerateAndVerifyAsync(page, restricted, service, McpTokenType.Restricted);
            await AssertUnavailableAsync(shared, "Not generated");
            string publicToken = await GenerateAndVerifyAsync(page, shared, service, McpTokenType.Public);
            await publicPage.ReloadAsync();
            await Assertions.Expect(publicPage.Locator("#mcp-token-container")).ToHaveCountAsync(mode == McpAccessMode.Public ? 1 : 0);
            if (mode == McpAccessMode.Public)
            {
                await CaptureAsync(page, "admin-generated");
                await CaptureAsync(publicPage, "public-generated");

                await page.GotoAsync("/admin");
                await page.WaitForFunctionAsync("() => typeof window.Blazor?.navigateTo === 'function'");
                await page.EvaluateAsync("() => { window.mcpStateTestDocument = true; }");
                await page.GetByRole(AriaRole.Link, new() { Name = "MCP Integration", Exact = true }).ClickAsync();
                await Assertions.Expect(Value(shared, "Status")).ToHaveTextAsync("Active");
                Assert.True(await page.EvaluateAsync<bool>("() => window.mcpStateTestDocument === true"),
                    "The sidebar link must use enhanced navigation in this scenario.");
                await VerifyRevealAndCopyAsync(page, shared, publicToken);
            }

            foreach ((ILocator panel, string token, McpTokenType type) in new[]
            {
                (restricted, restrictedToken, McpTokenType.Restricted),
                (shared, publicToken, McpTokenType.Public)
            })
            {
                await panel.GetByRole(AriaRole.Button, new() { NameRegex = new("^Revoke ") }).ClickAsync();
                await AssertUnavailableAsync(panel, "Revoked");
                await Assertions.Expect(Value(panel, "Issued").Locator("time")).ToBeVisibleAsync();
                await Assertions.Expect(Value(panel, "Revoked").Locator("time")).ToBeVisibleAsync();
                await Assertions.Expect(panel.GetByRole(AriaRole.Button, new() { NameRegex = new("^Generate ") })).ToBeEnabledAsync();
                Assert.Null(await service.ValidateTokenAsync(token, McpAccessMode.Public, default));
                if (type == McpTokenType.Restricted)
                    await Assertions.Expect(Value(shared, "Status")).ToHaveTextAsync("Active");
            }
            await publicPage.ReloadAsync();
            await Assertions.Expect(publicPage.Locator("#mcp-token-container")).ToHaveCountAsync(0);
            if (mode != McpAccessMode.Public) return;

            await Assertions.Expect(publicPage.GetByText("The Public token has been revoked.", new() { Exact = false })).ToBeVisibleAsync();
            await CaptureAsync(page, "admin-revoked");
            await CaptureAsync(publicPage, "public-revoked");

            string newRestricted = await service.GenerateRestrictedTokenAsync(default);
            await store.DeleteAsync("mcp-restricted-token", default);
            await page.ReloadAsync();
            await AssertUnavailableAsync(restricted, "Credential unavailable", canRegenerate: true);
            await Assertions.Expect(restricted.GetByRole(AriaRole.Alert)).ToHaveTextAsync("The stored credential secret is missing.");
            await Assertions.Expect(Value(restricted, "Issued").Locator("time")).ToBeVisibleAsync();
            Assert.Null(await service.ValidateTokenAsync(newRestricted, McpAccessMode.Restricted, default));
            await CaptureAsync(page, "admin-missing-restricted-secret");

            await restricted.GetByRole(AriaRole.Button, new() { Name = "Regenerate token", Exact = true }).ClickAsync();
            await Assertions.Expect(Value(restricted, "Status")).ToHaveTextAsync("Active");
            Assert.True(await service.TryGetRestrictedTokenAsync(default) is { } replacement && replacement != newRestricted);

            // A directory at the destination prevents the file store from publishing the new secret.
            Directory.CreateDirectory(Path.Combine(directory, "secrets", "mcp-public-token.txt"));
            await shared.GetByRole(AriaRole.Button, new() { Name = "Generate public token", Exact = true }).ClickAsync();
            await Assertions.Expect(page.GetByText("Token generation failed.", new() { Exact = false })).ToBeVisibleAsync();
            await AssertUnavailableAsync(shared, "Credential unavailable", canRegenerate: true);
            await Assertions.Expect(shared.GetByRole(AriaRole.Alert)).ToHaveTextAsync("The previous credential issuance did not finish.");
            await Assertions.Expect(page.GetByText("Public token generated.", new() { Exact = true })).ToHaveCountAsync(0);
        }
        finally
        {
            OfflineLanternHost.ClearDatabasePool(directory);
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    private static async Task<string> GenerateAndVerifyAsync(
        IPage page, ILocator credential, IMcpTokenService service, McpTokenType type)
    {
        await credential.GetByRole(AriaRole.Button, new() { NameRegex = new("^Generate ") }).ClickAsync();
        await Assertions.Expect(Value(credential, "Status")).ToHaveTextAsync("Active");
        (McpCredentialStatus status, string? token) = await service.GetCredentialAsync(type, default);
        Assert.NotNull(status.IssuedAt);
        Assert.True(token is not null, "Generation must store an active synthetic token.");
        await Assertions.Expect(Value(credential, "Issued").Locator("time"))
            .ToHaveAttributeAsync("datetime", status.IssuedAt.Value.ToString("O"));
        Assert.DoesNotContain("newToken=", page.Url, StringComparison.Ordinal);
        await VerifyRevealAndCopyAsync(page, credential, token);
        await Assertions.Expect(credential.GetByRole(AriaRole.Button, new() { NameRegex = new("^Regenerate ") })).ToBeEnabledAsync();
        await Assertions.Expect(credential.GetByRole(AriaRole.Button, new() { NameRegex = new("^Revoke ") })).ToBeEnabledAsync();
        await Assertions.Expect(credential.GetByRole(AriaRole.Button, new() { NameRegex = new("^Generate ") })).ToHaveCountAsync(0);
        return token;
    }

    private static async Task VerifyRevealAndCopyAsync(IPage page, ILocator credential, string token)
    {
        ILocator display = credential.Locator(".mcp-token-display");
        await Assertions.Expect(display).ToHaveClassAsync("mcp-token-display mcp-token-masked");
        await page.EvaluateAsync("navigator.clipboard.writeText('mcp-state-clipboard-sentinel')");
        await credential.GetByRole(AriaRole.Button, new() { Name = "Copy", Exact = true }).ClickAsync();
        await Assertions.Expect(credential.GetByRole(AriaRole.Button, new() { Name = "Copied!", Exact = true })).ToBeVisibleAsync();
        Assert.True(token == await page.EvaluateAsync<string>("navigator.clipboard.readText()"));
        await credential.GetByRole(AriaRole.Button, new() { Name = "Reveal", Exact = true }).ClickAsync();
        await Assertions.Expect(display).ToHaveClassAsync("mcp-token-display mcp-token-revealed");
        Assert.True(token == await display.InnerTextAsync());
        await credential.GetByRole(AriaRole.Button, new() { Name = "Hide", Exact = true }).ClickAsync();
        await Assertions.Expect(display).ToHaveClassAsync("mcp-token-display mcp-token-masked");
    }

    private static async Task AssertUnavailableAsync(ILocator credential, string state, bool canRegenerate = false)
    {
        await Assertions.Expect(Value(credential, "Status")).ToHaveTextAsync(state);
        await Assertions.Expect(Value(credential, "Token")).ToHaveTextAsync("Not available");
        await Assertions.Expect(credential.Locator(".mcp-token-masked")).ToHaveCountAsync(0);
        await Assertions.Expect(credential.GetByRole(AriaRole.Button, new() { Name = "Reveal", Exact = true })).ToHaveCountAsync(0);
        await Assertions.Expect(credential.GetByRole(AriaRole.Button, new() { Name = "Copy", Exact = true })).ToHaveCountAsync(0);
        await Assertions.Expect(credential.GetByRole(AriaRole.Button, new() { NameRegex = new("^Revoke ") })).ToHaveCountAsync(0);
        await Assertions.Expect(credential.GetByRole(AriaRole.Button, new() { NameRegex = new("^Regenerate ") })).ToHaveCountAsync(canRegenerate ? 1 : 0);
    }

    private static ILocator Value(ILocator panel, string label) =>
        panel.GetByText(label, new() { Exact = true }).And(panel.Locator("dt")).Locator("xpath=following-sibling::dd[1]");

    private static async Task CaptureAsync(IPage page, string name)
    {
        string? directory = Environment.GetEnvironmentVariable("LANTERN_MCP_STATE_SCREENSHOTS");
        if (directory is null) return;

        await page.ScreenshotAsync(new()
        {
            Path = Path.Combine(directory, $"{name}.png"),
            FullPage = true,
            Animations = ScreenshotAnimations.Disabled
        });
    }
}
