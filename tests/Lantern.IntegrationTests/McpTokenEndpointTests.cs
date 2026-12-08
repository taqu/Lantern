using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Lantern.Core.Mcp;
using Lantern.Web.Administration;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Lantern.IntegrationTests;

/// <summary>
/// Tests for GET /api/mcp/token — public token retrieval endpoint.
/// </summary>
[Trait("Category", "Component")]
public sealed class McpPublicTokenEndpointTests : IAsyncLifetime
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lantern-mcp-token-" + Guid.NewGuid().ToString("N"));
    private OfflineLanternHost _baseFactory = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    public Task InitializeAsync()
    {
        _baseFactory = new OfflineLanternHost(_dir);
        _factory = _baseFactory.WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Mcp:AccessMode"] = "Public",
                ["Mcp:AllowAnonymousKeyDisclosure"] = "true",
                ["Mcp:ExposeConnectionInfo"] = "true",
                ["Mcp:AllowedIndexes:0"] = "lantern-documents",
                ["SecretStore:Directory"] = Path.Combine(_dir, "secrets")
            }));
        });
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
        _baseFactory.Dispose();
        OfflineLanternHost.ClearDatabasePool(_dir);
        try { Directory.Delete(_dir, true); } catch { }
    }

    [Fact]
    public async Task TokenEndpoint_PublicModeWithDisclosure_NoTokenIssued_Returns404()
    {
        HttpResponseMessage response = await _client.GetAsync("/api/mcp/token");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task TokenEndpoint_PublicModeWithDisclosure_WithToken_Returns200AndToken()
    {
        // Issue a public token via the service.
        using IServiceScope scope = _factory.Services.CreateScope();
        IMcpTokenService tokenService = scope.ServiceProvider.GetRequiredService<IMcpTokenService>();
        string issued = await tokenService.GeneratePublicTokenAsync(default);

        HttpResponseMessage response = await _client.GetAsync("/api/mcp/token");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        string body = await response.Content.ReadAsStringAsync();
        using JsonDocument doc = JsonDocument.Parse(body);
        string? tokenValue = doc.RootElement.GetProperty("token").GetString();
        Assert.Equal(issued, tokenValue);
        Assert.Equal("public", doc.RootElement.GetProperty("type").GetString());
    }

    [Fact]
    public async Task TokenEndpoint_PublicModeWithDisclosure_NoCacheHeaders()
    {
        HttpResponseMessage response = await _client.GetAsync("/api/mcp/token");
        string? cc = response.Headers.CacheControl?.ToString();
        Assert.NotNull(cc);
        Assert.Contains("no-store", cc, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TokenEndpoint_PublicModeWithDisclosure_AfterRevocation_Returns404()
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        IMcpTokenService svc = scope.ServiceProvider.GetRequiredService<IMcpTokenService>();
        await svc.GeneratePublicTokenAsync(default);
        await svc.RevokePublicTokenAsync(default);

        HttpResponseMessage response = await _client.GetAsync("/api/mcp/token");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task TokenEndpoint_PublicModeWithDisclosure_AfterRotation_ReturnsCurrentToken()
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        IMcpTokenService svc = scope.ServiceProvider.GetRequiredService<IMcpTokenService>();
        await svc.GeneratePublicTokenAsync(default);
        string current = await svc.GeneratePublicTokenAsync(default);

        HttpResponseMessage response = await _client.GetAsync("/api/mcp/token");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string body = await response.Content.ReadAsStringAsync();
        using JsonDocument doc = JsonDocument.Parse(body);
        Assert.Equal(current, doc.RootElement.GetProperty("token").GetString());
    }
}

/// <summary>
/// GET /api/mcp/token when anonymous disclosure is disabled.
/// </summary>
[Trait("Category", "Component")]
public sealed class McpTokenEndpointDisclosureDisabledTests : IAsyncLifetime
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lantern-mcp-nodisclosure-" + Guid.NewGuid().ToString("N"));
    private OfflineLanternHost _baseFactory = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    public Task InitializeAsync()
    {
        _baseFactory = new OfflineLanternHost(_dir);
        _factory = _baseFactory.WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Mcp:AccessMode"] = "Public",
                ["Mcp:AllowAnonymousKeyDisclosure"] = "false",
                ["Mcp:AllowedIndexes:0"] = "lantern-documents"
            }));
        });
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
        _baseFactory.Dispose();
        OfflineLanternHost.ClearDatabasePool(_dir);
        try { Directory.Delete(_dir, true); } catch { }
    }

    [Fact]
    public async Task TokenEndpoint_DisclosureDisabled_Returns403()
    {
        HttpResponseMessage response = await _client.GetAsync("/api/mcp/token");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}

/// <summary>
/// GET /api/mcp/token when MCP mode is Restricted.
/// </summary>
[Trait("Category", "Component")]
public sealed class McpTokenEndpointRestrictedModeTests : IAsyncLifetime
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lantern-mcp-token-restricted-" + Guid.NewGuid().ToString("N"));
    private OfflineLanternHost _baseFactory = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    public Task InitializeAsync()
    {
        _baseFactory = new OfflineLanternHost(_dir);
        _factory = _baseFactory.WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Mcp:AccessMode"] = "Restricted",
                ["Mcp:AllowAnonymousKeyDisclosure"] = "true",
                ["Mcp:AllowedIndexes:0"] = "lantern-documents"
            }));
        });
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
        _baseFactory.Dispose();
        OfflineLanternHost.ClearDatabasePool(_dir);
        try { Directory.Delete(_dir, true); } catch { }
    }

    [Fact]
    public async Task TokenEndpoint_RestrictedMode_Returns403()
    {
        // Even with AllowAnonymousKeyDisclosure=true, Restricted mode must not expose token.
        HttpResponseMessage response = await _client.GetAsync("/api/mcp/token");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}

/// <summary>
/// GET /api/mcp/token when MCP is Disabled.
/// </summary>
[Trait("Category", "Component")]
public sealed class McpTokenEndpointDisabledTests : IAsyncLifetime
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lantern-mcp-token-disabled-" + Guid.NewGuid().ToString("N"));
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
    public async Task TokenEndpoint_Disabled_Returns503()
    {
        HttpResponseMessage response = await _client.GetAsync("/api/mcp/token");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }
}

/// <summary>
/// MCP gateway authorization: revoked public token after transition to Restricted.
/// </summary>
[Trait("Category", "Component")]
public sealed class McpPublicTokenTransitionTests : IAsyncLifetime
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lantern-mcp-transition-" + Guid.NewGuid().ToString("N"));
    private OfflineLanternHost _publicFactory = null!;
    private WebApplicationFactory<Program> _publicApp = null!;
    private HttpClient _publicClient = null!;

    private OfflineLanternHost _restrictedFactory = null!;
    private WebApplicationFactory<Program> _restrictedApp = null!;
    private HttpClient _restrictedClient = null!;

    public Task InitializeAsync()
    {
        // Public mode factory — same secret store directory so tokens are shared.
        _publicFactory = new OfflineLanternHost(_dir);
        _publicApp = _publicFactory.WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Mcp:AccessMode"] = "Public",
                ["Mcp:AllowedIndexes:0"] = "lantern-documents"
            }));
        });
        _publicClient = _publicApp.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });

        // Restricted mode factory using the same dir (same secret store).
        _restrictedFactory = new OfflineLanternHost(_dir);
        _restrictedApp = _restrictedFactory.WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Mcp:AccessMode"] = "Restricted",
                ["Mcp:AllowedIndexes:0"] = "lantern-documents"
            }));
        });
        _restrictedClient = _restrictedApp.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _publicClient.Dispose();
        _restrictedClient.Dispose();
        await _publicApp.DisposeAsync();
        _publicFactory.Dispose();
        await _restrictedApp.DisposeAsync();
        _restrictedFactory.Dispose();
        OfflineLanternHost.ClearDatabasePool(_dir);
        try { Directory.Delete(_dir, true); } catch { }
    }

    [Fact]
    public async Task PublicToken_AfterTransitionToRestricted_McpAccessDenied()
    {
        // Issue public token in Public mode.
        using IServiceScope scope = _publicApp.Services.CreateScope();
        IMcpTokenService tokenService = scope.ServiceProvider.GetRequiredService<IMcpTokenService>();
        string token = await tokenService.GeneratePublicTokenAsync(default);

        // Now use that public token against a Restricted-mode app.
        // Public tokens are only validated when AccessMode == Public (see McpTokenService.ValidateTokenAsync).
        using HttpRequestMessage request = new(HttpMethod.Post, "/mcp");
        request.Headers.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        request.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
        HttpResponseMessage response = await _restrictedClient.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}

/// <summary>
/// Connection info page (McpConnection.razor) authorization checks.
/// </summary>
[Trait("Category", "Component")]
public sealed class McpConnectionPageTests : IAsyncLifetime
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lantern-mcp-page-" + Guid.NewGuid().ToString("N"));
    private OfflineLanternHost _baseFactory = null!;
    private WebApplicationFactory<Program> _publicFactory = null!;
    private WebApplicationFactory<Program> _restrictedFactory = null!;
    private WebApplicationFactory<Program> _disabledFactory = null!;
    private HttpClient _publicClient = null!;
    private HttpClient _restrictedClient = null!;
    private HttpClient _disabledClient = null!;

    public Task InitializeAsync()
    {
        _baseFactory = new OfflineLanternHost(_dir);

        string secretsDir = Path.Combine(_dir, "secrets");

        _publicFactory = _baseFactory.WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Mcp:AccessMode"] = "Public",
                ["Mcp:ExposeConnectionInfo"] = "true",
                ["Mcp:AllowedIndexes:0"] = "lantern-documents",
                ["SecretStore:Directory"] = secretsDir
            }));
        });
        _publicClient = _publicFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });

        _restrictedFactory = _baseFactory.WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Mcp:AccessMode"] = "Restricted",
                ["Mcp:AllowedIndexes:0"] = "lantern-documents",
                ["SecretStore:Directory"] = secretsDir
            }));
        });
        _restrictedClient = _restrictedFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });

        _disabledFactory = _baseFactory.WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Mcp:AccessMode"] = "Disabled",
                ["SecretStore:Directory"] = secretsDir
            }));
        });
        _disabledClient = _disabledFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _publicClient.Dispose();
        _restrictedClient.Dispose();
        _disabledClient.Dispose();
        await _publicFactory.DisposeAsync();
        await _restrictedFactory.DisposeAsync();
        await _disabledFactory.DisposeAsync();
        _baseFactory.Dispose();
        OfflineLanternHost.ClearDatabasePool(_dir);
        try { Directory.Delete(_dir, true); } catch { }
    }

    [Fact]
    public async Task ConnectionPage_PublicMode_Returns200()
    {
        HttpResponseMessage response = await _publicClient.GetAsync("/integrations/mcp");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ConnectionPage_PublicMode_ShowsEndpoint()
    {
        HttpResponseMessage response = await _publicClient.GetAsync("/integrations/mcp");
        string body = await response.Content.ReadAsStringAsync();
        Assert.Contains("/mcp", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ConnectionPage_PublicMode_DoesNotEmbedTokenInHtml()
    {
        // Even in Public mode the token must NOT appear in the initial HTML.
        // Issue a token first.
        using IServiceScope scope = _publicFactory.Services.CreateScope();
        IMcpTokenService svc = scope.ServiceProvider.GetRequiredService<IMcpTokenService>();
        string token = await svc.GeneratePublicTokenAsync(default);

        HttpResponseMessage response = await _publicClient.GetAsync("/integrations/mcp");
        string body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(token, body);
    }

    [Fact]
    public async Task ConnectionPage_RestrictedMode_Returns200_NoCredential()
    {
        // The page renders for Restricted mode but must not expose a credential value.
        HttpResponseMessage response = await _restrictedClient.GetAsync("/integrations/mcp");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string body = await response.Content.ReadAsStringAsync();
        // No 64-char hex token should appear.
        Assert.DoesNotMatch(@"[0-9a-f]{64}", body);
    }

    [Fact]
    public async Task ConnectionPage_DisabledMode_ReturnsUnavailable()
    {
        HttpResponseMessage response = await _disabledClient.GetAsync("/integrations/mcp");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("id=\"mcp-endpoint\"", body, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"mcp-token-display\"", body, StringComparison.Ordinal);
    }
}

/// <summary>
/// GET /api/mcp/admin/token/* — administrator credential retrieval endpoints.
/// These must work in every access mode regardless of AnonymousKeyDisclosure.
///
/// Each access mode runs on a separate OfflineLanternHost with its own database so that
/// concurrent login sessions do not share a SessionStamp and invalidate each other.
/// All factories share one SecretStore directory so tokens generated in one mode are
/// visible to the others — which is exactly what the cross-mode retrieval tests verify.
/// </summary>
[Trait("Category", "Component")]
public sealed class McpAdminTokenEndpointTests : IAsyncLifetime
{
    private readonly string _parentDir = Path.Combine(Path.GetTempPath(), "lantern-mcp-admin-" + Guid.NewGuid().ToString("N"));

    // Separate OfflineLanternHost instances so each factory has its own SQLite database
    // and therefore its own session stamp — no cross-login invalidation.
    private OfflineLanternHost _disabledHost = null!;
    private WebApplicationFactory<Program> _disabledFactory = null!;

    private OfflineLanternHost _publicHost = null!;
    private WebApplicationFactory<Program> _publicFactory = null!;

    private OfflineLanternHost _restrictedHost = null!;
    private WebApplicationFactory<Program> _restrictedFactory = null!;

    private HttpClient _disabledClient = null!;
    private HttpClient _publicClient = null!;
    private HttpClient _restrictedClient = null!;
    private HttpClient _anonClient = null!;

    // All factories read/write tokens from this shared directory.
    private string SecretsDir => Path.Combine(_parentDir, "secrets");

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_parentDir);
        var opts = new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false };
        const string pw = "admin-mcp-token-test-pw";

        _disabledHost = new OfflineLanternHost(Path.Combine(_parentDir, "d"));
        _disabledFactory = _disabledHost.WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Mcp:AccessMode"] = "Disabled",
                ["SecretStore:Directory"] = SecretsDir
            }));
        });
        await _disabledFactory.Services.GetRequiredService<AdministratorAuthentication>()
            .ProvisionAsync("admin", pw, default);
        _disabledClient = _disabledFactory.CreateClient(opts);
        await LoginAsync(_disabledClient, pw);

        _publicHost = new OfflineLanternHost(Path.Combine(_parentDir, "p"));
        _publicFactory = _publicHost.WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Mcp:AccessMode"] = "Public",
                ["Mcp:AllowAnonymousKeyDisclosure"] = "false",
                ["Mcp:AllowedIndexes:0"] = "lantern-documents",
                ["SecretStore:Directory"] = SecretsDir
            }));
        });
        await _publicFactory.Services.GetRequiredService<AdministratorAuthentication>()
            .ProvisionAsync("admin", pw, default);
        _publicClient = _publicFactory.CreateClient(opts);
        _anonClient = _publicFactory.CreateClient(opts);
        await LoginAsync(_publicClient, pw);

        _restrictedHost = new OfflineLanternHost(Path.Combine(_parentDir, "r"));
        _restrictedFactory = _restrictedHost.WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Mcp:AccessMode"] = "Restricted",
                ["Mcp:AllowAnonymousKeyDisclosure"] = "false",
                ["Mcp:AllowedIndexes:0"] = "lantern-documents",
                ["SecretStore:Directory"] = SecretsDir
            }));
        });
        await _restrictedFactory.Services.GetRequiredService<AdministratorAuthentication>()
            .ProvisionAsync("admin", pw, default);
        _restrictedClient = _restrictedFactory.CreateClient(opts);
        await LoginAsync(_restrictedClient, pw);
    }

    public async Task DisposeAsync()
    {
        _disabledClient.Dispose();
        _publicClient.Dispose();
        _restrictedClient.Dispose();
        _anonClient.Dispose();
        await _disabledFactory.DisposeAsync();
        await _publicFactory.DisposeAsync();
        await _restrictedFactory.DisposeAsync();
        _disabledHost.Dispose();
        _publicHost.Dispose();
        _restrictedHost.Dispose();
        foreach (string sub in new[] { "d", "p", "r" })
            OfflineLanternHost.ClearDatabasePool(Path.Combine(_parentDir, sub));
        try { Directory.Delete(_parentDir, true); } catch { }
    }

    private static async Task LoginAsync(HttpClient client, string password)
    {
        string html = await client.GetStringAsync("/account/login");
        string af = System.Net.WebUtility.HtmlDecode(
            Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
        Assert.NotEmpty(af);
        HttpResponseMessage login = await client.PostAsync("/account/sign-in", new FormUrlEncodedContent(new[]
        {
            new KeyValuePair<string, string>("username", "admin"),
            new KeyValuePair<string, string>("password", password),
            new KeyValuePair<string, string>("__RequestVerificationToken", af),
        }));
        // Successful login returns 302 redirect to /admin.
        Assert.Equal(System.Net.HttpStatusCode.Redirect, login.StatusCode);
    }

    private static IMcpTokenService GetTokenService(WebApplicationFactory<Program> factory)
    {
        // IMcpTokenService and ISecretStore are both Singleton — safe to resolve without keeping the scope alive.
        using IServiceScope scope = factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IMcpTokenService>();
    }

    // ── Anonymous access is rejected ──────────────────────────────────────────

    [Fact]
    public async Task AdminPublicToken_AnonymousAccess_Returns403()
    {
        HttpResponseMessage response = await _anonClient.GetAsync("/api/mcp/admin/token/public");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task AdminRestrictedToken_AnonymousAccess_Returns403()
    {
        HttpResponseMessage response = await _anonClient.GetAsync("/api/mcp/admin/token/restricted");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // ── 404 when no token exists ──────────────────────────────────────────────

    [Fact]
    public async Task AdminPublicToken_NoTokenIssued_Returns404()
    {
        HttpResponseMessage response = await _publicClient.GetAsync("/api/mcp/admin/token/public");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task AdminRestrictedToken_NoTokenIssued_Returns404()
    {
        HttpResponseMessage response = await _publicClient.GetAsync("/api/mcp/admin/token/restricted");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ── Admin can retrieve public token in every mode ─────────────────────────

    [Fact]
    public async Task AdminPublicToken_DisabledMode_Returns200()
    {
        IMcpTokenService svc = GetTokenService(_disabledFactory);
        string issued = await svc.GeneratePublicTokenAsync(default);

        HttpResponseMessage response = await _disabledClient.GetAsync("/api/mcp/admin/token/public");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(issued, doc.RootElement.GetProperty("token").GetString());
        Assert.Equal("public", doc.RootElement.GetProperty("type").GetString());
    }

    [Fact]
    public async Task AdminPublicToken_PublicMode_Returns200()
    {
        IMcpTokenService svc = GetTokenService(_publicFactory);
        string issued = await svc.GeneratePublicTokenAsync(default);

        HttpResponseMessage response = await _publicClient.GetAsync("/api/mcp/admin/token/public");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(issued, doc.RootElement.GetProperty("token").GetString());
    }

    [Fact]
    public async Task AdminPublicToken_RestrictedMode_Returns200()
    {
        IMcpTokenService svc = GetTokenService(_restrictedFactory);
        string issued = await svc.GeneratePublicTokenAsync(default);

        HttpResponseMessage response = await _restrictedClient.GetAsync("/api/mcp/admin/token/public");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(issued, doc.RootElement.GetProperty("token").GetString());
    }

    // ── Admin can retrieve restricted token in every mode ─────────────────────

    [Fact]
    public async Task AdminRestrictedToken_DisabledMode_Returns200()
    {
        IMcpTokenService svc = GetTokenService(_disabledFactory);
        string issued = await svc.GenerateRestrictedTokenAsync(default);

        HttpResponseMessage response = await _disabledClient.GetAsync("/api/mcp/admin/token/restricted");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(issued, doc.RootElement.GetProperty("token").GetString());
        Assert.Equal("restricted", doc.RootElement.GetProperty("type").GetString());
    }

    [Fact]
    public async Task AdminRestrictedToken_PublicMode_Returns200()
    {
        IMcpTokenService svc = GetTokenService(_publicFactory);
        string issued = await svc.GenerateRestrictedTokenAsync(default);

        HttpResponseMessage response = await _publicClient.GetAsync("/api/mcp/admin/token/restricted");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(issued, doc.RootElement.GetProperty("token").GetString());
    }

    [Fact]
    public async Task AdminRestrictedToken_RestrictedMode_Returns200()
    {
        IMcpTokenService svc = GetTokenService(_restrictedFactory);
        string issued = await svc.GenerateRestrictedTokenAsync(default);

        HttpResponseMessage response = await _restrictedClient.GetAsync("/api/mcp/admin/token/restricted");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(issued, doc.RootElement.GetProperty("token").GetString());
    }

    // ── AnonymousKeyDisclosure does not affect admin retrieval ────────────────

    [Fact]
    public async Task AdminPublicToken_DisclosureDisabled_AdminStillGetsToken()
    {
        // Factory has AllowAnonymousKeyDisclosure=false; admin should still succeed.
        IMcpTokenService svc = GetTokenService(_publicFactory);
        string issued = await svc.GeneratePublicTokenAsync(default);

        HttpResponseMessage response = await _publicClient.GetAsync("/api/mcp/admin/token/public");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(issued, doc.RootElement.GetProperty("token").GetString());
    }

    // ── Credentials are independent — admin endpoints return the correct type ─

    [Fact]
    public async Task AdminPublicTokenEndpoint_NeverReturnsRestrictedToken()
    {
        IMcpTokenService svc = GetTokenService(_publicFactory);
        string restricted = await svc.GenerateRestrictedTokenAsync(default);
        string pub = await svc.GeneratePublicTokenAsync(default);

        HttpResponseMessage response = await _publicClient.GetAsync("/api/mcp/admin/token/public");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        string? returned = doc.RootElement.GetProperty("token").GetString();
        Assert.Equal(pub, returned);
        Assert.NotEqual(restricted, returned);
    }

    [Fact]
    public async Task AdminRestrictedTokenEndpoint_NeverReturnsPublicToken()
    {
        IMcpTokenService svc = GetTokenService(_publicFactory);
        string restricted = await svc.GenerateRestrictedTokenAsync(default);
        string pub = await svc.GeneratePublicTokenAsync(default);

        HttpResponseMessage response = await _publicClient.GetAsync("/api/mcp/admin/token/restricted");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        string? returned = doc.RootElement.GetProperty("token").GetString();
        Assert.Equal(restricted, returned);
        Assert.NotEqual(pub, returned);
    }

    // ── After rotation, admin endpoint returns the new token ──────────────────

    [Fact]
    public async Task AdminPublicToken_AfterRotation_ReturnsNewToken()
    {
        IMcpTokenService svc = GetTokenService(_publicFactory);
        string first = await svc.GeneratePublicTokenAsync(default);
        string second = await svc.GeneratePublicTokenAsync(default);

        HttpResponseMessage response = await _publicClient.GetAsync("/api/mcp/admin/token/public");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(second, doc.RootElement.GetProperty("token").GetString());
        Assert.NotEqual(first, doc.RootElement.GetProperty("token").GetString());
    }

    [Fact]
    public async Task AdminRestrictedToken_AfterRotation_ReturnsNewToken()
    {
        IMcpTokenService svc = GetTokenService(_restrictedFactory);
        string first = await svc.GenerateRestrictedTokenAsync(default);
        string second = await svc.GenerateRestrictedTokenAsync(default);

        HttpResponseMessage response = await _restrictedClient.GetAsync("/api/mcp/admin/token/restricted");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(second, doc.RootElement.GetProperty("token").GetString());
        Assert.NotEqual(first, doc.RootElement.GetProperty("token").GetString());
    }

    // ── Revoked token returns 404 ──────────────────────────────────────────────

    [Fact]
    public async Task AdminPublicToken_AfterRevoke_Returns404()
    {
        IMcpTokenService svc = GetTokenService(_publicFactory);
        await svc.GeneratePublicTokenAsync(default);
        await svc.RevokePublicTokenAsync(default);

        HttpResponseMessage response = await _publicClient.GetAsync("/api/mcp/admin/token/public");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task AdminRestrictedToken_AfterRevoke_Returns404()
    {
        IMcpTokenService svc = GetTokenService(_restrictedFactory);
        await svc.GenerateRestrictedTokenAsync(default);
        await svc.RevokeRestrictedTokenAsync(default);

        HttpResponseMessage response = await _restrictedClient.GetAsync("/api/mcp/admin/token/restricted");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ── Cache-control headers ──────────────────────────────────────────────────

    [Fact]
    public async Task AdminTokenEndpoints_HaveNoCacheHeaders()
    {
        IMcpTokenService svc = GetTokenService(_publicFactory);
        await svc.GeneratePublicTokenAsync(default);
        await svc.GenerateRestrictedTokenAsync(default);

        HttpResponseMessage pub = await _publicClient.GetAsync("/api/mcp/admin/token/public");
        HttpResponseMessage res = await _publicClient.GetAsync("/api/mcp/admin/token/restricted");

        Assert.Contains("no-store", pub.Headers.CacheControl?.ToString() ?? "", StringComparison.OrdinalIgnoreCase);
        Assert.Contains("no-store", res.Headers.CacheControl?.ToString() ?? "", StringComparison.OrdinalIgnoreCase);
    }
}
