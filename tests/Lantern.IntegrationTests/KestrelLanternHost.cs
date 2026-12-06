using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Lantern.IntegrationTests;

/// <summary>
/// Extends OfflineLanternHost to expose the application over a real Kestrel TCP port.
///
/// WebApplicationFactory always registers TestServer as IServer (added after any ConfigureWebHost
/// overrides), so attempting to extract a TCP address from the TestServer host fails.
/// Instead this class:
///   1. Calls base.CreateHost to get the in-memory TestServer host (DI + app pipeline).
///   2. Starts a lightweight Kestrel proxy WebApplication on a random port.
///   3. The proxy forwards every HTTP request to the TestServer via its HttpMessageHandler.
///
/// Playwright (or any HTTP client) connects to ServerUrl (the proxy port).
/// Services remain on the TestServer DI container, so IMcpTokenService etc. work normally.
/// </summary>
internal sealed class KestrelLanternHost(string directory) : OfflineLanternHost(directory)
{
    private string? _serverUrl;
    private WebApplication? _proxy;

    public string ServerUrl => _serverUrl ?? throw new InvalidOperationException("Server has not started yet.");

    protected override IHost CreateHost(IHostBuilder builder)
    {
        // 1. Build the in-memory TestServer host (DI, app pipeline, all configuration applied).
        IHost testHost = base.CreateHost(builder);

        // 2. Create an HttpClient whose handler routes into the TestServer.
        HttpClient testClient = testHost.GetTestServer().CreateClient();

        // 3. Find a free TCP port using port 0 assignment.
        int port = FindFreePort();

        // 4. Create a minimal Kestrel application that acts as an HTTP proxy.
        WebApplicationBuilder proxyBuilder = WebApplication.CreateBuilder();
        proxyBuilder.Logging.ClearProviders();
        WebApplication proxy = proxyBuilder.Build();

        proxy.Use(async (HttpContext ctx, RequestDelegate _) =>
            await ForwardToTestServerAsync(ctx, testClient));

        proxy.Urls.Add($"http://127.0.0.1:{port}");
        proxy.Start();

        _proxy = proxy;
        _serverUrl = $"http://127.0.0.1:{port}";

        return testHost;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && _proxy is not null)
        {
            _proxy.StopAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            _proxy = null;
        }

        base.Dispose(disposing);
    }

    private static int FindFreePort()
    {
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static async Task ForwardToTestServerAsync(HttpContext ctx, HttpClient testClient)
    {
        string path = ctx.Request.Path.Value ?? "/";
        string query = ctx.Request.QueryString.Value ?? "";

        // TestServer's HttpClient uses base address https://localhost.
        using HttpRequestMessage req = new(
            new HttpMethod(ctx.Request.Method),
            new Uri($"https://localhost{path}{query}"));

        // Forward request headers, skipping hop-by-hop headers.
        foreach ((string name, Microsoft.Extensions.Primitives.StringValues values) in ctx.Request.Headers)
        {
            switch (name.ToUpperInvariant())
            {
                case "HOST":
                case "CONTENT-LENGTH":
                case "TRANSFER-ENCODING":
                case "TE":
                case "CONNECTION":
                case "UPGRADE":
                    continue;
            }

            req.Headers.TryAddWithoutValidation(name, (IEnumerable<string>)values);
        }

        // Forward request body for methods that have one.
        if (ctx.Request.ContentLength is > 0 || ctx.Request.Headers.ContainsKey("Transfer-Encoding"))
        {
            req.Content = new StreamContent(ctx.Request.Body);
            if (ctx.Request.ContentType is string ct)
                req.Content.Headers.TryAddWithoutValidation("Content-Type", ct);
        }

        using HttpResponseMessage resp = await testClient.SendAsync(
            req, HttpCompletionOption.ResponseHeadersRead, ctx.RequestAborted);

        ctx.Response.StatusCode = (int)resp.StatusCode;

        // Forward response headers, skipping hop-by-hop.
        foreach ((string name, IEnumerable<string> values) in resp.Headers)
        {
            switch (name.ToUpperInvariant())
            {
                case "TRANSFER-ENCODING":
                case "CONNECTION":
                case "KEEP-ALIVE":
                    continue;
            }

            ctx.Response.Headers.TryAdd(name, values.ToArray());
        }

        foreach ((string name, IEnumerable<string> values) in resp.Content.Headers)
        {
            if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
            {
                ctx.Response.ContentLength = resp.Content.Headers.ContentLength;
                continue;
            }

            ctx.Response.Headers.TryAdd(name, values.ToArray());
        }

        await resp.Content.CopyToAsync(ctx.Response.Body, ctx.RequestAborted);
    }
}
