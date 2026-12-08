using System.Security.Claims;
using System.Text.Json;
using System.Threading.RateLimiting;
using Lantern.Core.Desktop;
using Lantern.DesktopProtocol;
using Lantern.Web.Administration;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.RateLimiting;

namespace Lantern.Web.Desktop;

public static class DesktopEndpoints
{
    public const string RateLimitPolicy = "desktop";
    private const int MaxRequestBytes = 4096;

    // Requests carry only documentId, operation and chunkId: a path, URL or command field is an error.
    private static readonly JsonSerializerOptions StrictJson = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
    };

    public static void AddLanternDesktopIntegration(this WebApplicationBuilder builder)
    {
        builder.Services.AddOptions<DesktopIntegrationOptions>()
            .Bind(builder.Configuration.GetSection(DesktopIntegrationOptions.SectionName))
            .Validate(o => o.GetValidationError() == null, "Invalid DesktopIntegration configuration.")
            .ValidateOnStart();
        builder.Services.AddSingleton(sp => new LaunchTicketStore(
            sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<DesktopIntegrationOptions>>(), TimeProvider.System));
        builder.Services.AddSingleton<DesktopLaunchService>();
        builder.Services.AddRateLimiter(options =>
        {
            // A rejected API request must stay a JSON 429: status code pages would otherwise
            // re-execute it as POST /not-found, which fails antiforgery and becomes a 400.
            Func<OnRejectedContext, CancellationToken, ValueTask>? previous = options.OnRejected;
            options.OnRejected = async (rejected, ct) =>
            {
                if (rejected.HttpContext.Request.Path.StartsWithSegments("/api/desktop"))
                {
                    NoStore(rejected.HttpContext);
                    if (rejected.HttpContext.Features.Get<Microsoft.AspNetCore.Diagnostics.IStatusCodePagesFeature>() is { } pages) pages.Enabled = false;
                    rejected.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                    await rejected.HttpContext.Response.WriteAsJsonAsync(new RedeemError(RedeemErrorCodes.RateLimited), DesktopProtocolJsonContext.Default.RedeemError, cancellationToken: ct);
                    return;
                }
                if (previous != null) await previous(rejected, ct);
            };
        });
        builder.Services.AddRateLimiter(options => options.AddPolicy(RateLimitPolicy, context =>
        {
            DesktopRateLimitOptions limits = context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<DesktopIntegrationOptions>>().CurrentValue.RateLimiting;
            if (!limits.Enabled) return RateLimitPartition.GetNoLimiter("desktop-off");
            // The factory must not capture per-request state: partitions are cached by key and
            // factory, so the limit travels in the key and the factory is static.
            return RateLimitPartition.GetFixedWindowLimiter(
                $"{limits.RequestsPerMinute}|{context.Connection.RemoteIpAddress?.ToString() ?? "local"}",
                static key => new FixedWindowRateLimiterOptions { PermitLimit = int.Parse(key[..key.IndexOf('|')]), Window = TimeSpan.FromMinutes(1), QueueLimit = 0 });
        }));
    }

    public static void MapDesktopEndpoints(this WebApplication app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/desktop/launch-tickets");

        // Browser endpoint: antiforgery-protected; the administrator cookie is the only accepted identity.
        group.MapPost("", async (HttpContext context, IAntiforgery antiforgery, DesktopLaunchService service) =>
        {
            NoStore(context);
            if (!service.Options.Enabled) return Json(StatusCodes.Status404NotFound, RedeemErrorCodes.Disabled);
            if (!IsJson(context) || !LimitBody(context)) return Json(StatusCodes.Status400BadRequest, RedeemErrorCodes.InvalidRequest);
            try { await antiforgery.ValidateRequestAsync(context); }
            catch (AntiforgeryValidationException) { return Json(StatusCodes.Status400BadRequest, "antiforgery"); }

            LaunchTicketRequest? request;
            try { request = await context.Request.ReadFromJsonAsync<LaunchTicketRequest>(StrictJson, context.RequestAborted); }
            catch (Exception ex) when (ex is JsonException or BadHttpRequestException) { return Json(StatusCodes.Status400BadRequest, RedeemErrorCodes.InvalidRequest); }
            if (request == null) return Json(StatusCodes.Status400BadRequest, RedeemErrorCodes.InvalidRequest);

            ClaimsPrincipal? administrator = await AdministratorAsync(context);
            IssueOutcome outcome = await service.IssueAsync(request, administrator, context.RequestAborted);
            return outcome.Issued != null
                ? Results.Json(new { activationUri = outcome.Issued.ActivationUri, expiresAt = outcome.Issued.ExpiresAt })
                : Json(outcome.StatusCode, outcome.Error!);
        }).AllowAnonymous().RequireRateLimiting(RateLimitPolicy);

        // Helper endpoint: no cookies or credentials; the ticket itself is the (single-use) capability.
        group.MapPost("/redeem", async (HttpContext context, DesktopLaunchService service) =>
        {
            NoStore(context);
            if (!service.Options.Enabled) return Json(StatusCodes.Status404NotFound, RedeemErrorCodes.Disabled);
            if (!IsJson(context) || !LimitBody(context)) return Json(StatusCodes.Status400BadRequest, RedeemErrorCodes.InvalidRequest);
            RedeemRequest? request;
            try { request = await context.Request.ReadFromJsonAsync((System.Text.Json.Serialization.Metadata.JsonTypeInfo<RedeemRequest>)LaunchDescriptorRules.Json.GetTypeInfo(typeof(RedeemRequest)), context.RequestAborted); }
            catch (Exception ex) when (ex is JsonException or BadHttpRequestException) { return Json(StatusCodes.Status400BadRequest, RedeemErrorCodes.InvalidRequest); }
            RedeemOutcome outcome = await service.RedeemAsync(request, context.RequestAborted);
            return outcome.Descriptor != null
                ? Results.Json(outcome.Descriptor, DesktopProtocolJsonContext.Default.LaunchDescriptor)
                : Json(outcome.StatusCode, outcome.Error!);
        }).AllowAnonymous().DisableAntiforgery().RequireRateLimiting(RateLimitPolicy);
    }

    /// <summary>The signed-in administrator (cookie scheme only; the cookie events reject revoked sessions), or null.</summary>
    internal static async Task<ClaimsPrincipal?> AdministratorAsync(HttpContext context)
    {
        AuthenticateResult result = await context.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return result.Succeeded && result.Principal?.IsInRole(AdministratorAuthentication.Policy) == true ? result.Principal : null;
    }

    // Small fixed bodies only; chunked bodies are capped by the server's request size limit.
    private static bool LimitBody(HttpContext context)
    {
        if (context.Request.ContentLength > MaxRequestBytes) return false;
        if (context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
            limit.MaxRequestBodySize = MaxRequestBytes;
        return true;
    }

    private static bool IsJson(HttpContext context) =>
        context.Request.ContentType?.Split(';')[0].Trim().Equals("application/json", StringComparison.OrdinalIgnoreCase) == true;

    // Tickets and descriptors must never be stored by browsers or shared caches.
    private static void NoStore(HttpContext context)
    {
        if (context.Features.Get<Microsoft.AspNetCore.Diagnostics.IStatusCodePagesFeature>() is { } pages) pages.Enabled = false;
        context.Response.Headers.CacheControl = "no-store, max-age=0";
        context.Response.Headers.Pragma = "no-cache";
    }

    private static IResult Json(int status, string error) =>
        Results.Json(new RedeemError(error), DesktopProtocolJsonContext.Default.RedeemError, statusCode: status);
}
