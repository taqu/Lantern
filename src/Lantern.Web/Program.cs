using Lantern.Core.Mcp;
using Lantern.Core.Search;
using Lantern.Crawling;
using Lantern.Embedding;
using Lantern.Infrastructure;
using Lantern.Infrastructure.Mcp;
using Lantern.Web;
using Lantern.Web.Administration;
using Lantern.Web.Components;
using Lantern.Web.DocumentAccess;
using Lantern.Web.Mcp;
using Lantern.Web.Setup;

// ── Subcommand detection ──────────────────────────────────────────────────────
// First positional arg that doesn't start with '--' is treated as a subcommand.
string? subcommand = args.Length > 0 && !args[0].StartsWith("--", StringComparison.Ordinal)
    ? args[0].ToLowerInvariant()
    : null;

// Args forwarded to WebApplicationBuilder (strip the subcommand token).
string[] webArgs = subcommand != null ? args.Skip(1).ToArray() : args;
bool portable = webArgs.Contains("--portable");
if (portable)
    webArgs = webArgs.Where(a => a != "--portable").ToArray();
string? portableConfig = portable
    ? Path.GetFullPath("../config/appsettings.json", AppContext.BaseDirectory)
    : null;

// ── Legacy one-shot reset modes (backward-compatible) ────────────────────────
// LANTERN_DEV_RESET_ADMIN=1 : resets admin password in Development and exits.
bool isDevReset = string.Equals(Environment.GetEnvironmentVariable("LANTERN_DEV_RESET_ADMIN"), "1", StringComparison.Ordinal);

// --admin-reset : resets password via LANTERN_ADMIN_RESET_PASSWORD env var and exits.
bool isAdminReset = args.Contains("--admin-reset");

// ── Stateless commands (no DI needed) ────────────────────────────────────────
if (subcommand == "status")
{
    int code = await LanternSetup.RunStatusAsync();
    return code;
}

if (args.Contains("--help") || args.Contains("-h"))
{
    PrintHelp();
    return 0;
}

string? backupArchive = null;
if (subcommand is "backup" or "restore")
{
    if (!portable || webArgs.Length != 2 || webArgs[0] != "--stopped")
    {
        Console.Error.WriteLine("Usage: Lantern.Web backup|restore --portable --stopped <archive.zip>");
        return 2;
    }
    // Paths normally resolve from the app working directory used by the launchers.
    backupArchive = Path.GetFullPath(webArgs[1]);
    Directory.SetCurrentDirectory(AppContext.BaseDirectory);
    if (subcommand == "restore")
        return OfflineBackup.Run(() => OfflineBackup.Restore(portableConfig!, backupArchive));
    webArgs = [];
}

// ── Setup Phase 1 (pre-host): directories, secrets, config file ──────────────
string? setupDataRoot = null;
if (subcommand == "setup")
{
    try
    {
        setupDataRoot = await LanternSetup.RunPhase1Async(webArgs, portableConfig);
    }
    catch (System.Security.Cryptography.CryptographicException)
    {
        await Console.Error.WriteLineAsync("Setup could not read or protect the Windows search secrets. Use the Lantern service account. For an older plaintext installation, run setup with --migrate-windows-secrets.");
        return 1;
    }
    // Fall through — web host is needed for Phase 2 (DB migrations, admin).
    // Don't forward setup-specific flags to the web builder.
    // Strip the value after --data-dir
    List<string> filtered = new List<string>();
    for (int i = 0; i < webArgs.Length; i++)
    {
        if (webArgs[i] == "--data-dir") { i++; continue; }
        if (webArgs[i] is not ("--show-master-key" or "--migrate-windows-secrets") &&
            !webArgs[i].StartsWith("--data-dir=", StringComparison.Ordinal))
            filtered.Add(webArgs[i]);
    }
    webArgs = [.. filtered];
}

// ── Build the web application host ───────────────────────────────────────────
WebApplicationBuilder builder = WebApplication.CreateBuilder(webArgs);

if (isDevReset || isAdminReset || subcommand is "setup" or "admin" or "meilisearch")
    builder.Logging.ClearProviders();

// Windows Service support — has no effect on non-Windows or interactive runs.
if (OperatingSystem.IsWindows())
    builder.Host.UseWindowsService(options => options.ServiceName = "Lantern");

// systemd support on Linux — signals readiness and handles SIGTERM cleanly.
if (OperatingSystem.IsLinux())
    builder.Host.UseSystemd();

bool isCommandMode = isDevReset || isAdminReset || subcommand != null;

// Keep integration test hosts isolated from installation settings.
bool isTesting = builder.Environment.IsEnvironment("Testing");
bool usePackageConfig = portableConfig != null;
if (portableConfig != null)
{
    builder.Configuration.AddJsonFile(portableConfig, optional: false, reloadOnChange: false);
}
else if (builder.Environment.IsDevelopment())
{
    // Machine-local development overrides (absolute paths written by setup-dev scripts).
    // This file is gitignored (matches appsettings.*.Local.json).
    string devLocalConfig = Path.Combine(builder.Environment.ContentRootPath, "appsettings.Development.Local.json");
    builder.Configuration.AddJsonFile(devLocalConfig, optional: true, reloadOnChange: false);
}
else if (!isTesting)
{
    // Persistent production configuration. Created by 'Lantern.Web setup' and survives upgrades.
    if (File.Exists(PlatformDirectories.ProductionConfigFile))
        builder.Configuration.AddJsonFile(PlatformDirectories.ProductionConfigFile, optional: true, reloadOnChange: false);
}

if (!isTesting && portableConfig == null)
{
    string localConfig = Path.Combine(builder.Environment.ContentRootPath, "config", "appsettings.json");
    // Packaged installations keep config/ alongside app/.
    string appDirectory = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
    if (Path.GetFileName(appDirectory) == "app")
    {
        string installConfig = Path.Combine(Path.GetDirectoryName(appDirectory)!, "config", "appsettings.json");
        if (File.Exists(installConfig))
        {
            localConfig = installConfig;
            usePackageConfig = true;
        }
    }
    builder.Configuration.AddJsonFile(localConfig, optional: true, reloadOnChange: false);
}

if (usePackageConfig)
{
    var paths = PlatformDirectories.Resolved;
    string meilisearch = OperatingSystem.IsWindows() ? "meilisearch.exe" : "meilisearch";
    builder.Configuration["MeilisearchProcess:ExecutablePath"] ??=
        Path.Combine(paths.InstallationRoot, "bin", "meilisearch", meilisearch);
    builder.Configuration["MeilisearchProcess:DataDirectory"] ??= paths.MeilisearchDataDirectory;
    builder.Configuration["MeilisearchProcess:MasterKeyFile"] ??=
        Path.Combine(paths.SecretsDirectory, "meili-master-key.txt");
    builder.Configuration["SecretStore:Directory"] ??= paths.SecretsDirectory;
}

if (subcommand == "backup")
    return OfflineBackup.Run(() => OfflineBackup.Create(builder, portableConfig!, backupArchive!));

using var installationLock = usePackageConfig && !isCommandMode
    ? OfflineBackup.Lock(builder.ResolveStorage().Database)
    : null;

bool requireHttps = builder.Configuration.GetValue<bool>("Security:RequireHttps");
var forwarding = isCommandMode ? null : TransportSecurity.Configure(builder, requireHttps);
builder.Services.AddRazorComponents().AddInteractiveServerComponents();

// MeilisearchProcessOptions is bound unconditionally so IMasterKeyAccessor
// can locate the master key file whether or not Lantern owns the process.
builder.Services.Configure<MeilisearchProcessOptions>(
    builder.Configuration.GetSection(MeilisearchProcessOptions.SectionName));
builder.Services.AddSingleton<Lantern.Infrastructure.Search.IMasterKeyAccessor, MeilisearchMasterKeyAccessor>();

// Managed Meilisearch process and embedding are not needed in one-shot command modes.
if (!isCommandMode)
{
    MeilisearchProcessOptions meiliProcessOpts =
        builder.Configuration.GetSection(MeilisearchProcessOptions.SectionName)
        .Get<MeilisearchProcessOptions>() ?? new();
    if (meiliProcessOpts.Managed)
    {
        builder.Services.AddSingleton<MeilisearchProcessManager>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<MeilisearchProcessManager>());
    }
}

builder.Services.AddLanternInfrastructure(builder.Configuration);
builder.Services.AddLanternCrawling(builder.Configuration);
builder.AddLanternAdministration(requireHttps);
Lantern.Web.Desktop.DesktopEndpoints.AddLanternDesktopIntegration(builder);

if (!isCommandMode)
{
    // Must be registered AFTER the process manager so the managed server is
    // live before EnsureCredentialsAsync is called.
    builder.Services.AddHostedService<Lantern.Infrastructure.Search.MeilisearchCredentialBootstrapper>();

    if (builder.Configuration.GetValue<bool>("Embedding:Enabled"))
    {
        bool hybridEnabled = builder.Configuration.GetValue<bool>("HybridSearch:Enabled");
        string? error;
        try
        {
            var options = builder.Configuration.GetSection(EmbeddingOptions.SectionName).Get<EmbeddingOptions>()!;
            error = options.GetValidationError();
        }
        catch (InvalidOperationException ex)
        {
            error = ex.Message;
        }

        if (error == null)
        {
            builder.Services.AddLanternEmbedding(builder.Configuration);
            if (hybridEnabled)
            {
                builder.Services.AddSingleton<HybridSearchReadiness>();
                builder.Services.AddHostedService<EmbedderSetupService>();
                // UX-7: one query embedding per search context for matching passage expansion.
                builder.Services.AddSingleton<Lantern.Infrastructure.Search.IQueryEmbeddingProvider, Lantern.Web.Search.QueryEmbeddingClient>();
            }
        }
        else
        {
            if (hybridEnabled)
            {
                var readiness = new HybridSearchReadiness();
                readiness.ReportIndexingSetup("validating the embedding configuration", failure: "Invalid embedding configuration. Check Lantern startup logs.");
                builder.Services.AddSingleton(readiness);
            }
            var status = new EmbeddingServiceStatus();
            status.SetFailed(error);
            builder.Services.AddSingleton(status);
            Console.Error.WriteLine($"Embedding disabled: {error}");
        }
    }
}

WebApplication app = builder.Build();

// ── Legacy dev reset mode ─────────────────────────────────────────────────────
if (isDevReset)
{
    if (!app.Environment.IsDevelopment())
    {
        await Console.Error.WriteLineAsync("Error: LANTERN_DEV_RESET_ADMIN is only permitted in the Development environment.");
        Environment.Exit(1);
        return 1;
    }
    await app.InitializeAdministrationAsync();
    byte[] pwBytes = new byte[15];
    System.Security.Cryptography.RandomNumberGenerator.Fill(pwBytes);
    string newPassword = Convert.ToBase64String(pwBytes).TrimEnd('=');
    await app.Services.GetRequiredService<AdministratorAuthentication>().ResetPasswordAsync(newPassword);
    Console.WriteLine(newPassword);
    return 0;
}

// ── Legacy --admin-reset mode ─────────────────────────────────────────────────
if (isAdminReset)
{
    string? resetPassword = Environment.GetEnvironmentVariable("LANTERN_ADMIN_RESET_PASSWORD");
    Environment.SetEnvironmentVariable("LANTERN_ADMIN_RESET_PASSWORD", null);
    if (string.IsNullOrEmpty(resetPassword))
    {
        await Console.Error.WriteLineAsync("Error: --admin-reset requires LANTERN_ADMIN_RESET_PASSWORD environment variable.");
        await Console.Error.WriteLineAsync("       Use reset-admin.ps1 / reset-admin.sh or 'Lantern.Web admin reset-password'.");
        Environment.Exit(1);
        return 1;
    }
    await app.InitializeAdministrationAsync();
    try
    {
        await app.Services.GetRequiredService<AdministratorAuthentication>().ResetPasswordAsync(resetPassword);
        Console.WriteLine("Administrator password reset successfully. Existing sessions have been invalidated.");
    }
    catch (InvalidOperationException ex)
    {
        await Console.Error.WriteLineAsync($"Error: {ex.Message}");
        Environment.Exit(1);
        return 1;
    }
    return 0;
}

// ── Setup Phase 2 (post-host): migrations and admin provisioning ──────────────
if (subcommand == "setup")
{
    await app.InitializeAdministrationAsync();
    await LanternSetup.RunPhase2Async(app, webArgs);
    Console.WriteLine();
    Console.WriteLine("Setup complete.");
    Console.WriteLine($"  Config : {portableConfig ?? PlatformDirectories.ProductionConfigFile}");
    Console.WriteLine($"  Data   : {setupDataRoot ?? PlatformDirectories.DefaultDataRoot}");
    Console.WriteLine();
    Console.WriteLine("Start Lantern with:  ./start-lantern.sh  (Linux) or  .\\start-lantern.ps1  (Windows)");
    return 0;
}

// ── Interactive admin password reset ─────────────────────────────────────────
if (subcommand == "admin")
{
    string adminVerb = webArgs.Length > 0 ? webArgs[0].ToLowerInvariant() : "";
    if (adminVerb != "reset-password")
    {
        await Console.Error.WriteLineAsync($"Unknown admin command: {adminVerb}");
        await Console.Error.WriteLineAsync("Available: admin reset-password");
        return 1;
    }
    await app.InitializeAdministrationAsync();
    return await LanternSetup.RunAdminResetPasswordAsync(app);
}

// ── Meilisearch subcommands ───────────────────────────────────────────────────
if (subcommand == "meilisearch")
{
    string meiliVerb = webArgs.Length > 0 ? webArgs[0].ToLowerInvariant() : "";
    if (meiliVerb != "rotate-key")
    {
        await Console.Error.WriteLineAsync($"Unknown meilisearch command: {meiliVerb}");
        await Console.Error.WriteLineAsync("Available: meilisearch rotate-key");
        return 1;
    }
    // Key rotation is an operational command — not yet implemented.
    await Console.Error.WriteLineAsync("'meilisearch rotate-key' is not yet implemented.");
    await Console.Error.WriteLineAsync("Stop Lantern, remove the old master key file, and run setup as the Lantern service account to generate a new key.");
    return 1;
}

// ── Normal web application startup ───────────────────────────────────────────
await app.InitializeAdministrationAsync();

// Initialize MCP feature when access mode is not Disabled.
{
    McpOptions mcpOpts = app.Configuration.GetSection(McpOptions.SectionName).Get<McpOptions>() ?? new();
    if (mcpOpts.AccessMode != McpAccessMode.Disabled)
    {
        McpFeatureService mcpFeature = app.Services.GetRequiredService<McpFeatureService>();
        try { await mcpFeature.EnsureEnabledAsync(CancellationToken.None); }
        catch (Exception ex) { app.Logger.LogWarning(ex, "MCP feature initialization failed at startup."); }
    }
}

if (!app.Environment.IsDevelopment())
    app.UseExceptionHandler("/Error", createScopeForErrors: true);

if (forwarding != null)
    app.UseWhen(context => context.Connection.RemoteIpAddress != null,
        branch => branch.UseForwardedHeaders(forwarding));
if (requireHttps)
{
    app.Use(async (context, next) =>
    {
        if (!context.Request.IsHttps)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsync("HTTPS is required.");
            return;
        }
        await next();
    });
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    context.Response.Headers["X-Permitted-Cross-Domain-Policies"] = "none";
    await next();
});
app.UseCookiePolicy();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.UseAntiforgery();
app.MapHealthEndpoints();
app.MapAdministrationEndpoints();
app.MapSearchDiagnosticsEndpoints();
app.MapDocumentAccessEndpoints();
app.MapDocumentPreviewEndpoints();
Lantern.Web.Desktop.DesktopEndpoints.MapDesktopEndpoints(app);
app.MapMcpEndpoints();
app.MapStaticAssets();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

await using (app)
{
    try
    {
        await app.StartAsync();
    }
    catch (MeilisearchStartupException ex)
    {
        await Console.Error.WriteLineAsync($"Lantern startup failed. {ex.Message}");
        await app.StopAsync();
        return 1;
    }
    catch (OperationCanceledException) when (app.Lifetime.ApplicationStopping.IsCancellationRequested)
    {
        await app.StopAsync();
        return 0;
    }

    await app.WaitForShutdownAsync();
    return 0;
}

// ── Helpers ───────────────────────────────────────────────────────────────────

static void PrintHelp()
{
    Console.WriteLine("""
        Lantern.Web — Lantern Search Service

        Usage:
          Lantern.Web                              Start the web server
          Lantern.Web setup [options]              Initialize or validate the installation
          Lantern.Web status                       Report health of Lantern and dependencies
          Lantern.Web admin reset-password         Reset the administrator password
          Lantern.Web backup --portable --stopped <archive.zip>
          Lantern.Web restore --portable --stopped <archive.zip>
          Lantern.Web --help                       Show this help

        Package option:
          --portable                               Use the package-local config/appsettings.json

        Setup options:
          --data-dir <path>                        Override the persistent data directory
          --show-master-key                        Display the generated Meilisearch master key
          --migrate-windows-secrets                Protect existing Windows search secrets with user-scoped DPAPI

        Environment variables (for non-interactive setup):
          LANTERN_ADMIN_USERNAME                   Initial administrator username
          LANTERN_ADMIN_PASSWORD                   Initial administrator password

        Default data directory:
          Portable : installation directory (config/, secrets/, data/, logs/, …)
          Legacy   : %ProgramData%\Lantern  (Windows)  /var/lib/lantern  (Linux)
        """);
}

public partial class Program;
