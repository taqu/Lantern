using Lantern.Core.Mcp;
using Lantern.Infrastructure.Mcp;
using Lantern.Infrastructure.Search;
using Microsoft.Extensions.Options;

namespace Lantern.Web.Mcp;

/// <summary>
/// Registers the Lantern MCP gateway endpoint at POST /mcp and DELETE /mcp
/// (required for MCP session termination).
/// The gateway validates the client token, enforces access mode, and
/// forwards the request to the Meilisearch native MCP route using the
/// internal MCP credential.
/// </summary>
public static class McpEndpoints
{
    public static IEndpointRouteBuilder MapMcpEndpoints(this IEndpointRouteBuilder endpoints)
    {
        // MCP over HTTP uses POST for all JSON-RPC messages.
        // Some clients also issue DELETE to end a session.
        endpoints.MapPost("/mcp", HandleMcpAsync).AllowAnonymous();
        endpoints.MapDelete("/mcp", HandleMcpAsync).AllowAnonymous();

        // Public token retrieval endpoint — for anonymous users when disclosure is enabled.
        endpoints.MapGet("/api/mcp/token", HandlePublicTokenAsync).AllowAnonymous();

        // Admin-only token retrieval endpoints — work in all access modes regardless of AnonymousKeyDisclosure.
        endpoints.MapGet("/api/mcp/admin/token/public", HandleAdminPublicTokenAsync).AllowAnonymous();
        endpoints.MapGet("/api/mcp/admin/token/restricted", HandleAdminRestrictedTokenAsync).AllowAnonymous();
        return endpoints;
    }

    private static async Task HandlePublicTokenAsync(HttpContext ctx)
    {
        McpOptions options = ctx.RequestServices.GetRequiredService<IOptions<McpOptions>>().Value;

        ctx.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        ctx.Response.Headers.Pragma = "no-cache";

        if (options.AccessMode == McpAccessMode.Disabled)
        {
            ctx.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            await ctx.Response.WriteAsJsonAsync(new { error = "MCP integration is disabled." });
            return;
        }

        if (options.AccessMode != McpAccessMode.Public || !options.AllowAnonymousKeyDisclosure)
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            await ctx.Response.WriteAsJsonAsync(new { error = "Anonymous key disclosure is not enabled." });
            return;
        }

        IMcpTokenService tokenService = ctx.RequestServices.GetRequiredService<IMcpTokenService>();
        string? token = await tokenService.TryGetPublicTokenAsync(ctx.RequestAborted);
        if (string.IsNullOrEmpty(token))
        {
            ctx.Response.StatusCode = StatusCodes.Status404NotFound;
            await ctx.Response.WriteAsJsonAsync(new { error = "No public token has been issued. Contact your administrator." });
            return;
        }

        ILogger logger = ctx.RequestServices.GetRequiredService<ILogger<McpGatewayMarker>>();
        if (options.Diagnostics.EnableAuditLogging)
            logger.LogInformation("MCP audit: outcome=public_token_retrieved remoteIp={RemoteIp}", ctx.Connection.RemoteIpAddress);

        await ctx.Response.WriteAsJsonAsync(new { token, type = "public" });
    }

    private static async Task HandleAdminPublicTokenAsync(HttpContext ctx)
    {
        ctx.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        ctx.Response.Headers.Pragma = "no-cache";

        bool isAdmin = ctx.User.Identity?.IsAuthenticated == true && ctx.User.IsInRole("Administrator");
        if (!isAdmin)
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            await ctx.Response.WriteAsJsonAsync(new { error = "Administrator access required." });
            return;
        }

        IMcpTokenService tokenService = ctx.RequestServices.GetRequiredService<IMcpTokenService>();
        string? token = await tokenService.TryGetPublicTokenAsync(ctx.RequestAborted);
        if (string.IsNullOrEmpty(token))
        {
            ctx.Response.StatusCode = StatusCodes.Status404NotFound;
            await ctx.Response.WriteAsJsonAsync(new { error = "No public token has been issued." });
            return;
        }

        await ctx.Response.WriteAsJsonAsync(new { token, type = "public" });
    }

    private static async Task HandleAdminRestrictedTokenAsync(HttpContext ctx)
    {
        ctx.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        ctx.Response.Headers.Pragma = "no-cache";

        bool isAdmin = ctx.User.Identity?.IsAuthenticated == true && ctx.User.IsInRole("Administrator");
        if (!isAdmin)
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            await ctx.Response.WriteAsJsonAsync(new { error = "Administrator access required." });
            return;
        }

        IMcpTokenService tokenService = ctx.RequestServices.GetRequiredService<IMcpTokenService>();
        string? token = await tokenService.TryGetRestrictedTokenAsync(ctx.RequestAborted);
        if (string.IsNullOrEmpty(token))
        {
            ctx.Response.StatusCode = StatusCodes.Status404NotFound;
            await ctx.Response.WriteAsJsonAsync(new { error = "No restricted token has been issued." });
            return;
        }

        await ctx.Response.WriteAsJsonAsync(new { token, type = "restricted" });
    }

    private static async Task HandleMcpAsync(HttpContext ctx)
    {
        McpOptions options = ctx.RequestServices.GetRequiredService<IOptions<McpOptions>>().Value;
        ILogger logger = ctx.RequestServices
            .GetRequiredService<ILogger<McpGatewayMarker>>();

        // ── 1. Access mode gate ───────────────────────────────────────────────
        if (options.AccessMode == McpAccessMode.Disabled)
        {
            ctx.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            await ctx.Response.WriteAsJsonAsync(new { error = "MCP integration is disabled." });
            return;
        }

        // ── 2. HTTPS check for remote clients ─────────────────────────────────
        if (options.Security.RequireHttpsForRemoteClients
            && !ctx.Request.IsHttps
            && !IsLoopback(ctx))
        {
            ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
            await ctx.Response.WriteAsJsonAsync(new { error = "HTTPS is required for remote MCP connections." });
            return;
        }

        // ── 3. Request body size limit ────────────────────────────────────────
        ctx.Features.Set<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>(
            new McpMaxBodyFeature(options.Limits.MaxRequestBodyBytes));

        // ── 4. Bearer token authentication ────────────────────────────────────
        string? token = ExtractBearerToken(ctx);
        if (string.IsNullOrEmpty(token))
        {
            ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
            ctx.Response.Headers["WWW-Authenticate"] = "Bearer";
            await ctx.Response.WriteAsJsonAsync(new { error = "Authorization header is required." });
            LogAudit(logger, options, null, "auth_missing", ctx);
            return;
        }

        IMcpTokenService tokenService = ctx.RequestServices.GetRequiredService<IMcpTokenService>();
        McpTokenType? tokenType = await tokenService.ValidateTokenAsync(
            token, options.AccessMode, ctx.RequestAborted);

        if (tokenType == null)
        {
            ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
            ctx.Response.Headers["WWW-Authenticate"] = "Bearer";
            await ctx.Response.WriteAsJsonAsync(new { error = "Invalid or revoked MCP token." });
            LogAudit(logger, options, null, "auth_failed", ctx);
            return;
        }

        // ── 5. Verify upstream MCP is available ───────────────────────────────
        McpFeatureService mcpFeature = ctx.RequestServices.GetRequiredService<McpFeatureService>();
        if (!mcpFeature.IsEnabled)
        {
            ctx.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            await ctx.Response.WriteAsJsonAsync(new
            {
                error = "MCP upstream is not available.",
                detail = mcpFeature.FailureReason
            });
            LogAudit(logger, options, tokenType, "upstream_unavailable", ctx);
            return;
        }

        // ── 6. Forward to Meilisearch native MCP ──────────────────────────────
        IMeilisearchClientFactory clientFactory =
            ctx.RequestServices.GetRequiredService<IMeilisearchClientFactory>();
        IOptions<MeilisearchOptions> meiliOptions =
            ctx.RequestServices.GetRequiredService<IOptions<MeilisearchOptions>>();

        MeilisearchCredential mcpCredential =
            ctx.RequestServices.GetRequiredService<IMeilisearchCredentialManager>()
                .GetCredential(MeilisearchCredentialRole.Mcp);

        string upstreamUrl = $"{meiliOptions.Value.Url.TrimEnd('/')}/mcp";

        IHttpClientFactory httpFactory =
            ctx.RequestServices.GetRequiredService<IHttpClientFactory>();

        using IDisposable? timeoutCts = new CancellationTokenSource(
            TimeSpan.FromSeconds(options.Limits.RequestTimeoutSeconds));
        using CancellationTokenSource linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
            ctx.RequestAborted,
            ((CancellationTokenSource)timeoutCts).Token);

        try
        {
            await ForwardToUpstreamAsync(
                ctx, upstreamUrl, mcpCredential.KeyValue, linkedCts.Token);
            LogAudit(logger, options, tokenType, "forwarded", ctx);
        }
        catch (OperationCanceledException) when (!ctx.RequestAborted.IsCancellationRequested)
        {
            ctx.Response.StatusCode = StatusCodes.Status504GatewayTimeout;
            LogAudit(logger, options, tokenType, "timeout", ctx);
        }
        catch (HttpRequestException)
        {
            ctx.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            LogAudit(logger, options, tokenType, "upstream_error", ctx);
        }
    }

    private static async Task ForwardToUpstreamAsync(
        HttpContext ctx,
        string upstreamUrl,
        string internalKey,
        CancellationToken ct)
    {
        using HttpClient http = new HttpClient();

        // Build upstream request, substituting the internal MCP key.
        using HttpRequestMessage upstream = new HttpRequestMessage(
            new HttpMethod(ctx.Request.Method),
            upstreamUrl);
        upstream.Headers.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", internalKey);

        // Forward MCP-relevant headers (Accept, Content-Type, MCP session headers).
        foreach ((string name, Microsoft.Extensions.Primitives.StringValues values) in ctx.Request.Headers)
        {
            if (ShouldForwardRequestHeader(name))
                upstream.Headers.TryAddWithoutValidation(name, (IEnumerable<string>)values);
        }

        // Forward request body (POST only).
        if (ctx.Request.Method == HttpMethods.Post && ctx.Request.ContentLength > 0)
        {
            upstream.Content = new StreamContent(ctx.Request.Body);
            if (ctx.Request.ContentType is not null)
                upstream.Content.Headers.TryAddWithoutValidation("Content-Type", ctx.Request.ContentType);
        }

        using HttpResponseMessage response = await http.SendAsync(
            upstream,
            HttpCompletionOption.ResponseHeadersRead,
            ct);

        ctx.Response.StatusCode = (int)response.StatusCode;

        // Forward MCP-relevant response headers.
        foreach ((string name, IEnumerable<string> values) in response.Headers)
        {
            if (ShouldForwardResponseHeader(name))
                ctx.Response.Headers[name] = values.ToArray();
        }
        foreach ((string name, IEnumerable<string> values) in response.Content.Headers)
        {
            if (ShouldForwardResponseHeader(name))
                ctx.Response.Headers[name] = values.ToArray();
        }

        await response.Content.CopyToAsync(ctx.Response.Body, ct);
    }

    private static string? ExtractBearerToken(HttpContext ctx)
    {
        string? authHeader = ctx.Request.Headers.Authorization;
        if (string.IsNullOrEmpty(authHeader)) return null;
        if (!authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return null;
        string token = authHeader["Bearer ".Length..].Trim();
        return string.IsNullOrEmpty(token) ? null : token;
    }

    private static bool IsLoopback(HttpContext ctx)
    {
        System.Net.IPAddress? remote = ctx.Connection.RemoteIpAddress;
        return remote != null && System.Net.IPAddress.IsLoopback(remote);
    }

    private static bool ShouldForwardRequestHeader(string name) => name.ToLowerInvariant() switch
    {
        "accept" => true,
        "content-type" => true,
        "mcp-session-id" => true,
        "last-event-id" => true,
        _ => false,
    };

    private static bool ShouldForwardResponseHeader(string name) => name.ToLowerInvariant() switch
    {
        "content-type" => true,
        "mcp-session-id" => true,
        "cache-control" => true,
        "transfer-encoding" => false, // Let ASP.NET manage transfer encoding
        "connection" => false,
        _ => false,
    };

    private static void LogAudit(
        ILogger logger,
        McpOptions options,
        McpTokenType? tokenType,
        string outcome,
        HttpContext ctx)
    {
        if (!options.Diagnostics.EnableAuditLogging) return;
        logger.LogInformation(
            "MCP audit: outcome={Outcome} mode={Mode} tokenType={TokenType} method={Method} remoteIp={RemoteIp}",
            outcome,
            options.AccessMode,
            tokenType?.ToString() ?? "none",
            ctx.Request.Method,
            ctx.Connection.RemoteIpAddress);
    }

    // Marker type for ILogger category.
    private sealed class McpGatewayMarker;

    // Minimal IHttpMaxRequestBodySizeFeature to cap request body.
    private sealed class McpMaxBodyFeature(long maxBytes)
        : Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature
    {
        public bool IsReadOnly => false;
        public long? MaxRequestBodySize { get; set; } = maxBytes;
    }
}
