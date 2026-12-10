using System.Threading.RateLimiting;
using Lantern.Core.Administration;
using Lantern.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Lantern.Web.Administration;

public static class AdministrationSetup
{
    internal static (string Database, string Keys) ResolveStorage(this WebApplicationBuilder builder)
    {
        string root = builder.Environment.IsDevelopment()
            ? Path.Combine(builder.Environment.ContentRootPath, "AppData")
            : PlatformDirectories.DefaultDataRoot;
        var deployment = PlatformDirectories.Resolved;
        string defaultDbPath = builder.Environment.IsDevelopment()
            ? Path.Combine(root, "database", "lantern.db")
            : deployment.DatabaseFile;
        string defaultKeyPath = builder.Environment.IsDevelopment()
            ? Path.Combine(root, "keys")
            : deployment.DataProtectionDirectory;
        string dbPath = Path.GetFullPath(builder.Configuration["Storage:DatabasePath"] ?? defaultDbPath, builder.Environment.ContentRootPath);
        string keyPath = Path.GetFullPath(builder.Configuration["Storage:DataProtectionKeysPath"] ?? defaultKeyPath, builder.Environment.ContentRootPath);
        string webRoot = Path.GetFullPath(builder.Environment.WebRootPath ?? Path.Combine(builder.Environment.ContentRootPath, "wwwroot"));
        foreach (string? path in new[] { dbPath, keyPath })
            if (path.Equals(webRoot, StringComparison.OrdinalIgnoreCase) || path.StartsWith(webRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Database and authentication keys must be stored outside the web root.");
        return (dbPath, keyPath);
    }

    public static void AddLanternAdministration(this WebApplicationBuilder builder, bool requireHttps)
    {
        var (dbPath, keyPath) = builder.ResolveStorage();
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        Directory.CreateDirectory(keyPath);
        SqliteConnectionStringBuilder connection = new SqliteConnectionStringBuilder { DataSource = dbPath, ForeignKeys = true };
        builder.Services.AddDbContextFactory<LanternDbContext>(options => options.UseSqlite(connection.ToString()));
        builder.Services.AddSingleton<IApplicationSettingsService, ApplicationSettingsService>();
        builder.Services.AddSingleton<AdministratorAuthentication>();
        builder.Services.AddSingleton<PathTestService>();
        builder.Services.AddScoped<AdministratorCookieEvents>();
        builder.Services.AddScoped<AdministrationService>();
        builder.Services.AddScoped<CrawlerManagementService>();
        builder.Services.AddScoped<CategoryManagementService>();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddCascadingAuthenticationState();
        CookieSecurePolicy securePolicy = requireHttps ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
        builder.Services.Configure<CookiePolicyOptions>(options => options.Secure = securePolicy);
        IDataProtectionBuilder protection = builder.Services.AddDataProtection().SetApplicationName("Lantern").PersistKeysToFileSystem(new DirectoryInfo(keyPath));
        if (OperatingSystem.IsWindows()) protection.ProtectKeysWithDpapi();
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
        {
            options.LoginPath = "/account/login";
            options.AccessDeniedPath = "/account/denied";
            // The "__Host-" prefix requires the Secure attribute; browsers silently discard such a
            // cookie when set over plain HTTP.
            options.Cookie.Name = requireHttps ? "__Host-Lantern.Admin" : "Lantern.Admin";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = securePolicy;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.ExpireTimeSpan = TimeSpan.FromMinutes(30);
            options.SlidingExpiration = false;
            options.EventsType = typeof(AdministratorCookieEvents);
        });
        builder.Services.AddAuthorization(options => options.AddPolicy(AdministratorAuthentication.Policy,
            policy => policy.RequireAuthenticatedUser().RequireRole(AdministratorAuthentication.Policy)));
        builder.Services.AddAntiforgery(options =>
        {
            options.Cookie.SecurePolicy = securePolicy;
            options.Cookie.SameSite = SameSiteMode.Strict;
        });
        builder.Services.Configure<FormOptions>(options =>
        {
            options.ValueLengthLimit = 1024;
            options.ValueCountLimit = 16;
        });
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy("login", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "local", _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
        });
    }

    public static async Task InitializeAdministrationAsync(this WebApplication app)
    {
        try
        {
            IDbContextFactory<LanternDbContext> factory = app.Services.GetRequiredService<IDbContextFactory<LanternDbContext>>();
            await using LanternDbContext db = await factory.CreateDbContextAsync();
            app.Logger.LogInformation("Administration database: {ConnectionString}", db.Database.GetConnectionString());
            await db.Database.MigrateAsync();
            // Env vars take precedence; in Development, also accept credentials from User Secrets
            // (key DevAdmin:Username / DevAdmin:Password — set by setup-dev.ps1).
            string? adminUser = app.Configuration["LANTERN_ADMIN_USERNAME"];
            string? adminPass = app.Configuration["LANTERN_ADMIN_PASSWORD"];
            if (app.Environment.IsDevelopment())
            {
                adminUser ??= app.Configuration["DevAdmin:Username"];
                adminPass ??= app.Configuration["DevAdmin:Password"];
            }
            // Empty strings mean "no credentials configured" — treat identically to null so that
            // tests can suppress auto-provisioning by setting DevAdmin keys to empty strings.
            if (string.IsNullOrEmpty(adminUser)) adminUser = null;
            if (string.IsNullOrEmpty(adminPass)) adminPass = null;
            bool accountExistedBefore = await db.AdministratorAccounts.AnyAsync();
            app.Logger.LogInformation("Administrator provisioning: account exists={AccountExists}, credentials configured={HasCredentials}",
                accountExistedBefore, adminUser != null);
            await app.Services.GetRequiredService<AdministratorAuthentication>().ProvisionAsync(adminUser, adminPass);
            if (!accountExistedBefore)
            {
                bool accountCreated = await db.AdministratorAccounts.AnyAsync();
                app.Logger.LogInformation("Administrator provisioning result: {Result}",
                    accountCreated ? "account created" : "skipped — no credentials available");
            }
        }
        catch (Exception ex)
        {
            app.Logger.LogCritical("Administration initialization failed. Check the database directory permissions, migrations, and initial administrator provisioning.");
            throw new InvalidOperationException("Could not initialize Lantern administration. Existing data was preserved; check server configuration and database access.", ex);
        }
    }
}
