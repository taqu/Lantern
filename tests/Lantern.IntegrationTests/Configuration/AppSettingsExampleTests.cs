using System.Text.Json;
using Lantern.Core.Desktop;
using Lantern.Core.DocumentAccess;
using Lantern.Core.DocumentPreview;
using Lantern.Core.Extraction;
using Lantern.Core.Mcp;
using Lantern.Core.Search;
using Lantern.Crawling;
using Lantern.Crawling.Jobs;
using Lantern.Crawling.Web;
using Lantern.Embedding;
using Lantern.Infrastructure.Deployment;
using Lantern.Infrastructure.Search;
using Lantern.Infrastructure.Secrets;
using Lantern.Web;
using Microsoft.Extensions.Configuration;

namespace Lantern.IntegrationTests.Configuration;

/// <summary>
/// Verifies that appsettings.example.json is structurally complete and consistent
/// with the options classes. Prevents configuration drift without requiring a running
/// Meilisearch instance or embedding server.
/// </summary>
[Trait("Category", "Unit")]
public sealed class AppSettingsExampleTests
{
    private static readonly string ExampleFilePath =
        Path.Combine(AppContext.BaseDirectory, "config", "appsettings.example.json");

    private static IConfigurationRoot LoadExample() =>
        new ConfigurationBuilder()
            .AddJsonFile(ExampleFilePath, optional: false)
            .Build();

    // ── 1. JSON validity ────────────────────────────────────────────────────

    [Fact]
    public void ExampleFile_IsValidJson()
    {
        string json = File.ReadAllText(ExampleFilePath);
        using JsonDocument doc = JsonDocument.Parse(json);
        Assert.Equal(JsonValueKind.Object, doc.RootElement.ValueKind);
    }

    // ── 2. Top-level ASP.NET Core keys ──────────────────────────────────────

    [Fact]
    public void Example_ContainsAllowedHosts()
    {
        IConfiguration cfg = LoadExample();
        Assert.NotNull(cfg["AllowedHosts"]);
    }

    [Fact]
    public void Example_ContainsUrls()
    {
        IConfiguration cfg = LoadExample();
        Assert.NotNull(cfg["Urls"]);
    }

    // ── 3. Security section ─────────────────────────────────────────────────

    [Fact]
    public void Example_ContainsSecurity()
    {
        IConfiguration cfg = LoadExample();
        Assert.NotNull(cfg["Security:RequireHttps"]);
        Assert.NotNull(cfg["Security:TrustedProxies"]);
    }

    // ── 4. Options class binding and validation ─────────────────────────────

    [Fact]
    public void MeilisearchOptions_BindsAndMatchesDefaults()
    {
        IConfiguration cfg = LoadExample();
        MeilisearchOptions opts = new();
        cfg.GetSection(MeilisearchOptions.SectionName).Bind(opts);

        Assert.Equal("http://127.0.0.1:7700", opts.Url);
        Assert.Equal("lantern-documents", opts.IndexName);
        Assert.Equal(100, opts.MaxDocumentsPerBatch);
        Assert.Equal(4 * 1024 * 1024, opts.MaxPayloadBytesPerBatch);
        Assert.Equal(60, opts.TaskTimeoutSeconds);
        Assert.Equal(6000, opts.CrawlTaskNoProgressTimeoutSeconds);
        Assert.Equal("", opts.ApiKeyFile);
    }

    [Fact]
    public void MeilisearchOptions_ApiKeyFile_IsNotAbsolutePath()
    {
        IConfiguration cfg = LoadExample();
        MeilisearchOptions opts = new();
        cfg.GetSection(MeilisearchOptions.SectionName).Bind(opts);
        Assert.False(Path.IsPathRooted(opts.ApiKeyFile),
            "ApiKeyFile must not contain a machine-specific absolute path.");
    }

    [Fact]
    public void MeilisearchProcessOptions_BindsAndMatchesDefaults()
    {
        IConfiguration cfg = LoadExample();
        MeilisearchProcessOptions opts = new();
        cfg.GetSection(MeilisearchProcessOptions.SectionName).Bind(opts);

        Assert.True(opts.Managed);
        Assert.Equal("127.0.0.1", opts.BindAddress);
        Assert.Equal(7700, opts.Port);
        Assert.Equal(60, opts.StartupTimeoutSeconds);
        Assert.Equal(3, opts.MaxRestartAttempts);
        Assert.Equal(5, opts.RestartDelaySeconds);
        Assert.True(opts.FailOnStartupError);
        Assert.Equal("127.0.0.0/8", opts.AllowedIpNetworks);
    }

    [Fact]
    public void MeilisearchProcessOptions_Paths_AreNotAbsolute()
    {
        IConfiguration cfg = LoadExample();
        MeilisearchProcessOptions opts = new();
        cfg.GetSection(MeilisearchProcessOptions.SectionName).Bind(opts);

        Assert.False(Path.IsPathRooted(opts.ExecutablePath),
            "ExecutablePath must not contain a machine-specific absolute path.");
        Assert.False(Path.IsPathRooted(opts.DataDirectory),
            "DataDirectory must not contain a machine-specific absolute path.");
        Assert.False(Path.IsPathRooted(opts.MasterKeyFile),
            "MasterKeyFile must not contain a machine-specific absolute path.");
    }

    [Fact]
    public void EmbeddingOptions_BindsAndPassesValidation()
    {
        IConfiguration cfg = LoadExample();
        EmbeddingOptions opts = new();
        cfg.GetSection(EmbeddingOptions.SectionName).Bind(opts);

        Assert.False(opts.Enabled);
        Assert.Equal("127.0.0.1", opts.ListenAddress);
        Assert.Equal(7701, opts.Port);
        Assert.Equal(4096u, opts.ContextSize);
        Assert.Equal(4, opts.Threads);
        Assert.Equal(1, opts.InferenceWorkers);
        Assert.Equal(32, opts.QueueCapacity);
        Assert.Equal(60, opts.RequestTimeoutSeconds);
        Assert.Null(opts.GetValidationError());
    }

    [Fact]
    public void HybridSearchOptions_BindsAndPassesValidation()
    {
        IConfiguration cfg = LoadExample();
        HybridSearchOptions opts = new();
        cfg.GetSection(HybridSearchOptions.SectionName).Bind(opts);

        Assert.False(opts.Enabled);
        Assert.Equal("lantern-granite", opts.EmbedderName);
        Assert.Equal("lantern-chunks", opts.ChunkIndexName);
        Assert.Equal(0.5, opts.SemanticRatio);
        Assert.Equal(0.6, opts.RankingScoreThreshold);
        Assert.False(opts.LogRankingScores);
        Assert.Null(opts.Distribution);
        Assert.Null(opts.GetValidationError());
    }

    [Fact]
    public void ChunkingOptions_Binds()
    {
        IConfiguration cfg = LoadExample();
        ChunkingOptions opts = new();
        cfg.GetSection(ChunkingOptions.SectionName).Bind(opts);

        Assert.Equal(512, opts.TargetTokens);
        Assert.Equal(768, opts.MaxTokens);
        Assert.Equal(64, opts.OverlapTokens);
    }

    [Fact]
    public void ExtractionOptions_Binds()
    {
        IConfiguration cfg = LoadExample();
        ExtractionOptions opts = new();
        cfg.GetSection(ExtractionOptions.SectionName).Bind(opts);

        Assert.Equal(100, opts.MaxFileSizeMB);
        Assert.Equal(5_000_000, opts.MaxExtractedCharacters);
        Assert.Equal(60, opts.TimeoutSeconds);
        Assert.Equal(2, opts.MaxConcurrentExtractions);
    }

    [Fact]
    public void DocumentAccessOptions_Binds()
    {
        IConfiguration cfg = LoadExample();
        DocumentAccessOptions opts = new();
        cfg.GetSection(DocumentAccessOptions.SectionName).Bind(opts);

        Assert.False(opts.Enabled);
        Assert.True(opts.AllowInlinePreview);
        Assert.True(opts.AllowDownload);
    }

    [Fact]
    public void DocumentPreviewOptions_BindsAndPassesValidation()
    {
        IConfiguration cfg = LoadExample();
        DocumentPreviewOptions opts = new();
        cfg.GetSection(DocumentPreviewOptions.SectionName).Bind(opts);

        Assert.True(opts.Enabled);
        Assert.True(opts.AllowNativePreview);
        Assert.True(opts.AllowExtractedTextPreview);
        Assert.False(opts.AllowWebContentPreview);
        Assert.Equal(3, opts.InitialSectionCount);
        Assert.Equal(10, opts.MaxSectionsPerRequest);
        Assert.Equal(50_000, opts.MaxCharactersPerResponse);
        Assert.Null(opts.GetValidationError());
    }

    [Fact]
    public void MatchingPassageOptions_BindsAndPassesValidation()
    {
        IConfiguration cfg = LoadExample();
        MatchingPassageOptions opts = new();
        cfg.GetSection(MatchingPassageOptions.SectionName).Bind(opts);

        Assert.True(opts.Enabled);
        Assert.Equal(3, opts.InitialPassageCount);
        Assert.Equal(10, opts.MaxPassagesPerDocument);
        Assert.Equal(30, opts.CandidateLimit);
        Assert.Null(opts.RankingScoreThreshold);
        Assert.Equal(0.86, opts.SemanticOnlyThreshold);
        Assert.Equal(0.7, opts.OverlapThreshold);
        Assert.Equal(600, opts.MaxSnippetCharacters);
        Assert.Equal(10_000, opts.MaxResponseCharacters);
        Assert.Null(opts.GetValidationError());
    }

    [Fact]
    public void SimilarDocumentOptions_BindsAndPassesValidation()
    {
        IConfiguration cfg = LoadExample();
        SimilarDocumentOptions opts = new();
        cfg.GetSection(SimilarDocumentOptions.SectionName).Bind(opts);

        Assert.True(opts.Enabled);
        Assert.True(opts.PassageSimilarityEnabled);
        Assert.True(opts.DocumentSimilarityEnabled);
        Assert.Equal(0.75, opts.RankingScoreThreshold);
        Assert.Equal(50, opts.CandidateLimitPerSource);
        Assert.Equal(5, opts.InitialResultCount);
        Assert.Equal(10, opts.MaxResults);
        Assert.Equal(3, opts.MaxSourceChunks);
        Assert.Equal(2, opts.MaxConcurrentSourceQueries);
        Assert.True(opts.AllowCrossCategoryDiscovery);
        Assert.Equal(5000, opts.RequestTimeoutMilliseconds);
        Assert.Equal(600, opts.MaxSnippetCharacters);
        Assert.Equal("ReciprocalRankFusion", opts.Aggregation.Method);
        Assert.Equal(60, opts.Aggregation.RrfK);
        Assert.Null(opts.GetValidationError());
    }

    [Fact]
    public void DesktopIntegrationOptions_BindsAndPassesValidation()
    {
        IConfiguration cfg = LoadExample();
        DesktopIntegrationOptions opts = new();
        cfg.GetSection(DesktopIntegrationOptions.SectionName).Bind(opts);

        Assert.False(opts.Enabled);
        Assert.Equal("lantern", opts.ServerId);
        Assert.False(opts.AllowAnonymousLaunchTickets);
        Assert.True(opts.AllowOpenOriginal);
        Assert.True(opts.AllowRevealFile);
        Assert.True(opts.AllowOpenDirectory);
        Assert.True(opts.AllowOpenInEditor);
        Assert.Equal(60, opts.LaunchTicketLifetimeSeconds);
        Assert.Equal(1024, opts.MaxOutstandingTickets);
        Assert.True(opts.RateLimiting.Enabled);
        Assert.Equal(30, opts.RateLimiting.RequestsPerMinute);
        Assert.Null(opts.GetValidationError());
    }

    [Fact]
    public void SearchAssistanceOptions_BindsAndPassesValidation()
    {
        IConfiguration cfg = LoadExample();
        SearchAssistanceOptions opts = new();
        cfg.GetSection(SearchAssistanceOptions.SectionName).Bind(opts);

        Assert.True(opts.Enabled);
        Assert.True(opts.Autocomplete.Enabled);
        Assert.Equal(2, opts.Autocomplete.MinimumQueryLength);
        Assert.Equal(200, opts.Autocomplete.DebounceMilliseconds);
        Assert.Equal(30, opts.Autocomplete.CandidateLimit);
        Assert.Equal(8, opts.Autocomplete.MaxSuggestions);
        Assert.Equal(1500, opts.Autocomplete.RequestTimeoutMilliseconds);
        Assert.Equal(512, opts.Autocomplete.MaxQueryCharacters);
        Assert.True(opts.History.Allowed);
        Assert.False(opts.History.DefaultEnabled);
        Assert.Equal(50, opts.History.MaxEntries);
        Assert.Equal(5, opts.History.MaxVisibleEntries);
        Assert.Equal(90, opts.History.RetentionDays);
        Assert.False(opts.SpellingSuggestions.Enabled);
        Assert.True(opts.ZeroResultAssistance.Enabled);
        Assert.Null(opts.GetValidationError());
    }

    [Fact]
    public void McpOptions_BindsAndPassesValidation()
    {
        IConfiguration cfg = LoadExample();
        McpOptions opts = new();
        cfg.GetSection(McpOptions.SectionName).Bind(opts);

        Assert.Equal(McpAccessMode.Disabled, opts.AccessMode);
        Assert.True(opts.ExposeConnectionInfo);
        Assert.False(opts.AllowAnonymousKeyDisclosure);
        Assert.Equal(["lantern-documents"], opts.AllowedIndexes);
        Assert.True(opts.AllowDocumentRead);
        Assert.Equal("", opts.ExternalBaseUrl);
        Assert.True(opts.Security.RequireHttpsForRemoteClients);
        Assert.True(opts.RateLimiting.Enabled);
        Assert.Equal(60, opts.RateLimiting.RequestsPerMinute);
        Assert.Equal(4, opts.RateLimiting.MaxConcurrentRequests);
        Assert.Equal(262144, opts.Limits.MaxRequestBodyBytes);
        Assert.Equal(50, opts.Limits.MaxSearchResultsPerQuery);
        Assert.Equal(5, opts.Limits.MaxQueriesPerRequest);
        Assert.Equal(30, opts.Limits.RequestTimeoutSeconds);
        Assert.True(opts.Diagnostics.EnableAuditLogging);
        Assert.False(opts.Diagnostics.LogQueryText);
        // Disabled mode does not enforce AllowedIndexes — no validation error expected.
        Assert.Null(opts.GetValidationError());
    }

    [Fact]
    public void FileCrawlingOptions_Binds()
    {
        IConfiguration cfg = LoadExample();
        FileCrawlingOptions opts = new();
        cfg.GetSection(FileCrawlingOptions.SectionName).Bind(opts);

        Assert.Equal(32, opts.QueueCapacity);
        Assert.False(opts.FollowDirectoryLinks);
    }

    [Fact]
    public void WebCrawlingOptions_Binds()
    {
        IConfiguration cfg = LoadExample();
        WebCrawlingOptions opts = new();
        cfg.GetSection(WebCrawlingOptions.SectionName).Bind(opts);

        Assert.Equal(30, opts.RequestTimeoutSeconds);
        Assert.Equal(5, opts.MaximumRedirects);
        Assert.Equal(10, opts.MaximumHtmlSizeMB);
        Assert.Equal(100_000, opts.MaximumPendingUrls);
        Assert.Equal(24, opts.RobotsRefreshHours);
    }

    [Fact]
    public void JobOptions_Binds()
    {
        IConfiguration cfg = LoadExample();
        JobOptions opts = new();
        cfg.GetSection(JobOptions.SectionName).Bind(opts);

        Assert.Equal(2, opts.MaximumConcurrentJobs);
        Assert.Equal(32, opts.QueueCapacity);
        Assert.Equal(2, opts.DispatcherPollIntervalSeconds);
        Assert.Equal(5, opts.ProgressPersistenceIntervalSeconds);
        Assert.Equal(90, opts.HistoryRetentionDays);
        Assert.Equal(30, opts.EventRetentionDays);
        Assert.Equal(1.0, opts.BackoffBaseSeconds);
    }

    [Fact]
    public void SecretStoreOptions_Binds()
    {
        IConfiguration cfg = LoadExample();
        SecretStoreOptions opts = new();
        cfg.GetSection(SecretStoreOptions.SectionName).Bind(opts);

        Assert.False(Path.IsPathRooted(opts.Directory),
            "SecretStore:Directory must not be a machine-specific absolute path in the example.");
    }

    [Fact]
    public void Storage_UsesDeploymentResolverDefaults()
    {
        IConfiguration cfg = LoadExample();
        Assert.Null(cfg["Storage:DatabasePath"]);
        Assert.Null(cfg["Storage:DataProtectionKeysPath"]);
        Assert.Null(cfg["SecretStore:Directory"]);
    }

    [Fact]
    public void Storage_DefaultPathsStayUnderThePortableRoot()
    {
        string root = Path.Combine(Path.GetTempPath(), $"lantern-portable-{Guid.NewGuid():N}");
        var deployment = DeploymentPathResolver.Resolve(root);
        Assert.Equal(Path.Combine(root, "data", "lantern", "lantern.db"), deployment.DatabaseFile);
        Assert.Equal(Path.Combine(root, "secrets", "data-protection"), deployment.DataProtectionDirectory);
    }

    // ── 5. No real credentials in example ───────────────────────────────────

    [Fact]
    public void Example_DoesNotContainRealCredentials()
    {
        string json = File.ReadAllText(ExampleFilePath);
        string lower = json.ToLowerInvariant();

        // Guard against accidentally committing real API keys or passwords.
        Assert.DoesNotContain("password", lower.Replace("\"password\": \"\"", "REDACTED"));
        Assert.DoesNotContain("programdata", lower);
        Assert.DoesNotContain("c:\\\\users", lower);
        Assert.DoesNotContain("/home/", lower);
        Assert.DoesNotContain("/root/", lower);
    }
}
