using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace Lantern.IntegrationTests;

/// <summary>
/// Security regression tests for the Lantern MCP gateway.
/// These tests use the default configuration where MCP is Disabled.
/// </summary>
[Trait("Category", "Component")]
public sealed class McpGatewayDisabledTests : IAsyncLifetime
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lantern-mcp-off-" + Guid.NewGuid().ToString("N"));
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
    public async Task Mcp_Disabled_ReturnsServiceUnavailable()
    {
        HttpResponseMessage response = await _client.PostAsync("/mcp", new StringContent("{}"));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task Mcp_Disabled_NoAuthHeader_ReturnsServiceUnavailable()
    {
        using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, "/mcp");
        request.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
        HttpResponseMessage response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task Mcp_Disabled_WithToken_StillReturnsServiceUnavailable()
    {
        using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, "/mcp");
        request.Headers.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "some-token");
        request.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
        HttpResponseMessage response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task Mcp_Disabled_Delete_ReturnsServiceUnavailable()
    {
        HttpResponseMessage response = await _client.DeleteAsync("/mcp");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task Mcp_Disabled_Get_IsNotMapped()
    {
        // GET /mcp is not mapped — should return 404 or 405
        HttpResponseMessage response = await _client.GetAsync("/mcp");
        Assert.True(
            response.StatusCode == HttpStatusCode.NotFound ||
            response.StatusCode == HttpStatusCode.MethodNotAllowed,
            $"Expected 404 or 405 but got {response.StatusCode}");
    }
}

/// <summary>
/// Security regression tests: restricted mode with no token issued.
/// </summary>
[Trait("Category", "Component")]
public sealed class McpGatewayRestrictedNoTokenTests : IAsyncLifetime
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lantern-mcp-restricted-" + Guid.NewGuid().ToString("N"));
    private OfflineLanternHost _baseFactory = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    public Task InitializeAsync()
    {
        _baseFactory = new OfflineLanternHost(_dir);
        _factory = _baseFactory.WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Mcp:AccessMode"] = "Restricted",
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
    public async Task Mcp_Restricted_NoAuthHeader_Returns401()
    {
        HttpResponseMessage response = await _client.PostAsync("/mcp", new StringContent("{}"));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Mcp_Restricted_MalformedAuthHeader_Returns401()
    {
        using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, "/mcp");
        request.Headers.TryAddWithoutValidation("Authorization", "NotBearer abc");
        request.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
        HttpResponseMessage response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Mcp_Restricted_WrongToken_Returns401()
    {
        using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, "/mcp");
        request.Headers.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "wrong-token-value");
        request.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
        HttpResponseMessage response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Mcp_Restricted_Response_HasWwwAuthenticate()
    {
        HttpResponseMessage response = await _client.PostAsync("/mcp", new StringContent("{}"));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.True(response.Headers.Contains("WWW-Authenticate"),
            "Missing WWW-Authenticate header on 401 response");
    }

    [Fact]
    public async Task Mcp_Disabled_ConnectionInfoPage_NotPermitted()
    {
        // In Restricted mode the connection page renders but shows no actual credentials.
        HttpResponseMessage response = await _client.GetAsync("/integrations/mcp");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string body = await response.Content.ReadAsStringAsync();
        // Page must not contain a 64-character hex token value.
        Assert.DoesNotMatch(@"[0-9a-f]{64}", body);
    }
}
