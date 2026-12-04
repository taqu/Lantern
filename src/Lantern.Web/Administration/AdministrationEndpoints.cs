using System.ComponentModel.DataAnnotations;
using System.Text;
using Lantern.Core.Administration;
using Lantern.Core.Mcp;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace Lantern.Web.Administration;

public static class AdministrationEndpoints
{
    public static void MapAdministrationEndpoints(this WebApplication app)
    {
        app.MapPost("/account/sign-in", async (HttpContext context, IAntiforgery antiforgery, AdministratorAuthentication authentication) =>
        {
            if (!await ValidFormAsync(context, antiforgery)) return Results.BadRequest();
            IFormCollection form = await context.Request.ReadFormAsync(context.RequestAborted);
            System.Security.Claims.ClaimsPrincipal? principal = await authentication.ValidateAsync(form["username"].ToString(), form["password"].ToString(), context.RequestAborted);
            if (principal == null) return Results.LocalRedirect("/account/login?invalid=true");
            await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal,
                new AuthenticationProperties { IsPersistent = false });
            return Results.LocalRedirect("/admin");
        }).AllowAnonymous().RequireRateLimiting("login");

        RouteGroupBuilder admin = app.MapGroup("/admin/actions").RequireAuthorization(AdministratorAuthentication.Policy);
        admin.MapPost("/logout", async (HttpContext context, IAntiforgery antiforgery, AdministratorAuthentication authentication) =>
        {
            if (!await ValidFormAsync(context, antiforgery)) return Results.BadRequest();
            await authentication.RevokeAsync(context.RequestAborted);
            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.LocalRedirect("/account/login");
        });
        admin.MapPost("/settings", async (HttpContext context, IAntiforgery antiforgery, AdministrationService service, ILogger<AdministrationService> logger) =>
        {
            if (!await ValidFormAsync(context, antiforgery)) return Results.BadRequest();
            IFormCollection form = await context.Request.ReadFormAsync(context.RequestAborted);
            try
            {
                await service.SaveSettingsAsync(new ApplicationSetting { DisplayName = form["displayName"].ToString() }, context.RequestAborted);
                return Results.LocalRedirect("/admin/settings?saved=true");
            }
            catch (ValidationException) { return Results.LocalRedirect("/admin/settings?error=validation"); }
            catch (Microsoft.EntityFrameworkCore.DbUpdateException)
            {
                logger.LogError("An administrator settings update could not be persisted");
                return Results.LocalRedirect("/admin/settings?error=save");
            }
        });
        admin.MapPost("/test-connection", async (HttpContext context, IAntiforgery antiforgery, AdministrationService service) =>
        {
            if (!await ValidFormAsync(context, antiforgery)) return Results.BadRequest();
            await service.GetHealthAsync(true, context.RequestAborted);
            return Results.LocalRedirect("/admin/index");
        });

        // MCP credential management actions
        RouteGroupBuilder mcp = app.MapGroup("/admin/mcp/actions")
            .RequireAuthorization(AdministratorAuthentication.Policy);

        mcp.MapPost("/generate-restricted", async (HttpContext context, IAntiforgery antiforgery, IMcpTokenService tokens) =>
        {
            if (!await ValidFormAsync(context, antiforgery)) return Results.BadRequest();
            try
            {
                string token = await tokens.GenerateRestrictedTokenAsync(context.RequestAborted);
                string encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(token))
                    .Replace('+', '-').Replace('/', '_').TrimEnd('=');
                return Results.LocalRedirect($"/admin/mcp?success=generated_restricted&newToken={encoded}");
            }
            catch { return Results.LocalRedirect("/admin/mcp?err=generate_failed"); }
        });

        mcp.MapPost("/regenerate-restricted", async (HttpContext context, IAntiforgery antiforgery, IMcpTokenService tokens) =>
        {
            if (!await ValidFormAsync(context, antiforgery)) return Results.BadRequest();
            try
            {
                string token = await tokens.GenerateRestrictedTokenAsync(context.RequestAborted);
                string encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(token))
                    .Replace('+', '-').Replace('/', '_').TrimEnd('=');
                return Results.LocalRedirect($"/admin/mcp?success=generated_restricted&newToken={encoded}");
            }
            catch { return Results.LocalRedirect("/admin/mcp?err=generate_failed"); }
        });

        mcp.MapPost("/revoke-restricted", async (HttpContext context, IAntiforgery antiforgery, IMcpTokenService tokens) =>
        {
            if (!await ValidFormAsync(context, antiforgery)) return Results.BadRequest();
            try
            {
                await tokens.RevokeRestrictedTokenAsync(context.RequestAborted);
                return Results.LocalRedirect("/admin/mcp?success=revoked_restricted");
            }
            catch { return Results.LocalRedirect("/admin/mcp?err=revoke_failed"); }
        });

        mcp.MapPost("/generate-public", async (HttpContext context, IAntiforgery antiforgery, IMcpTokenService tokens) =>
        {
            if (!await ValidFormAsync(context, antiforgery)) return Results.BadRequest();
            try
            {
                string token = await tokens.GeneratePublicTokenAsync(context.RequestAborted);
                string encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(token))
                    .Replace('+', '-').Replace('/', '_').TrimEnd('=');
                return Results.LocalRedirect($"/admin/mcp?success=generated_public&newToken={encoded}");
            }
            catch { return Results.LocalRedirect("/admin/mcp?err=generate_failed"); }
        });

        mcp.MapPost("/regenerate-public", async (HttpContext context, IAntiforgery antiforgery, IMcpTokenService tokens) =>
        {
            if (!await ValidFormAsync(context, antiforgery)) return Results.BadRequest();
            try
            {
                string token = await tokens.GeneratePublicTokenAsync(context.RequestAborted);
                string encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(token))
                    .Replace('+', '-').Replace('/', '_').TrimEnd('=');
                return Results.LocalRedirect($"/admin/mcp?success=generated_public&newToken={encoded}");
            }
            catch { return Results.LocalRedirect("/admin/mcp?err=generate_failed"); }
        });

        mcp.MapPost("/revoke-public", async (HttpContext context, IAntiforgery antiforgery, IMcpTokenService tokens) =>
        {
            if (!await ValidFormAsync(context, antiforgery)) return Results.BadRequest();
            try
            {
                await tokens.RevokePublicTokenAsync(context.RequestAborted);
                return Results.LocalRedirect("/admin/mcp?success=revoked_public");
            }
            catch { return Results.LocalRedirect("/admin/mcp?err=revoke_failed"); }
        });
    }

    private static async Task<bool> ValidFormAsync(HttpContext context, IAntiforgery antiforgery)
    {
        if (!context.Request.HasFormContentType || context.Request.ContentLength > 16384) return false;
        try { await antiforgery.ValidateRequestAsync(context); return true; } catch (AntiforgeryValidationException) { return false; }
    }
}
