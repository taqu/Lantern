using Lantern.Infrastructure.Search;
using Meilisearch;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lantern.IntegrationTests;

internal sealed class OfflineLanternHost(string directory, bool usePlatformKeyProtection = false,
    bool requireHttps = false, string? trustedProxy = null) : WebApplicationFactory<Program>
{
    public const string ApiKey = "test-meilisearch-key";

    private static string DatabasePath(string testDirectory) => Path.Combine(testDirectory, "database", "lantern.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Security:RequireHttps", requireHttps.ToString());
        if (trustedProxy != null)
            builder.UseSetting("Security:TrustedProxies", trustedProxy);
        builder.UseSetting("Embedding:Enabled", "false");
        builder.UseSetting("MeilisearchProcess:Managed", "false");
        builder.UseSetting("Storage:DatabasePath", DatabasePath(directory));
        builder.UseSetting("Storage:DataProtectionKeysPath", Path.Combine(directory, "keys"));
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Meilisearch:Url"] = "http://meilisearch.test",
            ["Meilisearch:IndexName"] = "test-documents",
            ["LANTERN_ADMIN_USERNAME"] = "",
            ["LANTERN_ADMIN_PASSWORD"] = "",
            ["Mcp:AccessMode"] = "Disabled"
        }));
        builder.ConfigureLogging(logging => logging.ClearProviders());
        builder.ConfigureServices(services =>
        {
            // Keep the persistent key ring for restart tests and supply portable test keys.
            if (!usePlatformKeyProtection)
                services.PostConfigure<KeyManagementOptions>(options => options.XmlEncryptor = null);
            services.AddSingleton<IMeilisearchCredentialManager>(new ReadyMeilisearchCredentials(ApiKey));
            services.AddSingleton(_ => new HttpClient(new OfflineHandler())
            {
                BaseAddress = new Uri("http://meilisearch.test")
            });
            services.AddSingleton<IMeilisearchClientFactory>(sp =>
                new TestMeilisearchClientFactory(new MeilisearchClient(sp.GetRequiredService<HttpClient>(), ApiKey)));
        });
    }

    public static void ClearDatabasePool(string testDirectory)
    {
        using SqliteConnection connection = new(new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath(testDirectory),
            ForeignKeys = true
        }.ToString());
        SqliteConnection.ClearPool(connection);
    }

    private sealed class OfflineHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new HttpRequestException("Simulated Meilisearch outage.");
        }
    }
}
