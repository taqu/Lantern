using Lantern.Core.Administration;
using Lantern.Core.Crawling;
using Lantern.Core.DocumentAccess;
using Lantern.Core.DocumentPreview;
using Lantern.Core.Extraction;
using Lantern.Core.Jobs;
using Lantern.Core.Mcp;
using Lantern.Core.Search;
using Lantern.Infrastructure.DocumentAccess;
using Lantern.Infrastructure.DocumentPreview;
using Lantern.Infrastructure.Extraction;
using Lantern.Infrastructure.Mcp;
using Lantern.Infrastructure.Persistence;
using Lantern.Infrastructure.Search;
using Lantern.Infrastructure.Secrets;
using Meilisearch;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Lantern.Infrastructure;

/// <summary>
/// Extension methods for registering Lantern infrastructure services.
/// </summary>
public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddLanternInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<MeilisearchOptions>(
            configuration.GetSection(MeilisearchOptions.SectionName));
        services.Configure<ChunkingOptions>(
            configuration.GetSection(ChunkingOptions.SectionName));
        services.AddOptions<HybridSearchOptions>()
            .Bind(configuration.GetSection(HybridSearchOptions.SectionName))
            .Validate(o => o.GetValidationError() == null, "Invalid HybridSearch configuration: RankingScoreThreshold must be between 0.0 and 1.0.");
        services.Configure<SecretStoreOptions>(
            configuration.GetSection(SecretStoreOptions.SectionName));
        services.Configure<DocumentAccessOptions>(
            configuration.GetSection(DocumentAccessOptions.SectionName));
        services.AddOptions<DocumentPreviewOptions>()
            .Bind(configuration.GetSection(DocumentPreviewOptions.SectionName))
            .Validate(o => o.GetValidationError() == null, "Invalid DocumentPreview configuration.")
            .ValidateOnStart();
        services.AddOptions<MatchingPassageOptions>()
            .Bind(configuration.GetSection(MatchingPassageOptions.SectionName))
            .Validate(o => o.GetValidationError() == null, "Invalid MatchingPassages configuration.")
            .ValidateOnStart();
        services.AddOptions<McpOptions>()
            .Bind(configuration.GetSection(McpOptions.SectionName))
            .Validate(o => o.GetValidationError() == null, "Invalid Mcp configuration.");

        services.AddSingleton<ISecretStore, FileSecretStore>();
        services.AddSingleton<IMeilisearchCredentialManager>(sp => new MeilisearchCredentialManager(
            sp.GetRequiredService<IOptions<MeilisearchOptions>>().Value,
            sp.GetRequiredService<IMasterKeyAccessor>(),
            sp.GetRequiredService<ISecretStore>(),
            sp.GetRequiredService<ILogger<MeilisearchCredentialManager>>()));
        services.AddSingleton<IMeilisearchClientFactory>(sp => new MeilisearchClientFactory(
            sp.GetRequiredService<IOptions<MeilisearchOptions>>().Value,
            sp.GetRequiredService<IMeilisearchCredentialManager>()));
        // NOTE: MeilisearchCredentialBootstrapper is registered by the host
        // (Program.cs) *after* the Meilisearch process manager so that the
        // managed server is already accepting requests before provisioning.

        services.AddSingleton(sp => new MeilisearchIndexingService(
            sp.GetRequiredService<IMeilisearchClientFactory>(),
            sp.GetRequiredService<IOptions<MeilisearchOptions>>().Value,
            sp.GetRequiredService<ILogger<MeilisearchIndexingService>>(),
            sp.GetRequiredService<IOptions<HybridSearchOptions>>().Value));
        services.AddSingleton<IDocumentIndexingService>(sp => sp.GetRequiredService<MeilisearchIndexingService>());
        services.AddSingleton<ISearchEngineHealthService>(sp => new MeilisearchHealthService(
            sp.GetRequiredService<IMeilisearchClientFactory>(),
            sp.GetRequiredService<IOptions<MeilisearchOptions>>().Value));

        services.AddSingleton<IDocumentAccessService, DocumentAccessService>();
        services.AddSingleton<Lantern.Core.Desktop.IDesktopSourceResolver, Lantern.Infrastructure.Desktop.DesktopSourceResolver>();
        services.AddSingleton<IDocumentContentStore, MeilisearchDocumentContentStore>();
        services.AddSingleton<IDocumentPreviewService, DocumentPreviewService>();
        services.AddSingleton<IMcpTokenService, McpTokenService>();
        services.AddSingleton<McpFeatureService>();
        // Document-scoped passage retrieval is provided by the search engine integration itself.
        services.AddSingleton<IDocumentPassageSearch>(sp =>
            sp.GetRequiredService<ISearchService>() as IDocumentPassageSearch ?? new UnavailablePassageSearch());
        services.AddSingleton<IMatchingPassageService, MatchingPassageService>();

        services.AddSingleton<ISearchService>(sp =>
        {
            MeilisearchOptions options = sp.GetRequiredService<IOptions<MeilisearchOptions>>().Value;
            ILogger<MeilisearchSearchService> logger = sp.GetRequiredService<ILogger<MeilisearchSearchService>>();
            HybridSearchOptions hybridOptions = sp.GetRequiredService<IOptions<HybridSearchOptions>>().Value;
            DocumentAccessOptions docAccessOptions = sp.GetRequiredService<IOptions<DocumentAccessOptions>>().Value;
            IDocumentAccessService docAccess = sp.GetRequiredService<IDocumentAccessService>();
            return new MeilisearchSearchService(
                sp.GetRequiredService<IMeilisearchClientFactory>(), options, logger,
                sp.GetRequiredService<IDocumentIndexingService>(), hybridOptions,
                docAccessOptions, docAccess,
                sp.GetRequiredService<Microsoft.EntityFrameworkCore.IDbContextFactory<LanternDbContext>>());
        });

        services.AddOptions<SimilarDocumentOptions>()
            .Bind(configuration.GetSection(SimilarDocumentOptions.SectionName))
            .Validate(o => o.GetValidationError() == null, "Invalid SimilarDocuments configuration.")
            .ValidateOnStart();
        services.AddSingleton<ISimilarDocumentService, SimilarDocumentService>();

        services.AddOptions<SearchAssistanceOptions>()
            .Bind(configuration.GetSection(SearchAssistanceOptions.SectionName))
            .Validate(o => o.GetValidationError() == null, "Invalid Search:Assistance configuration.")
            .ValidateOnStart();
        services.AddSingleton<ISearchSuggestionService>(sp =>
        {
            HybridSearchOptions hybridOpts = sp.GetRequiredService<IOptions<HybridSearchOptions>>().Value;
            ILogger<SearchSuggestionService> logger = sp.GetRequiredService<ILogger<SearchSuggestionService>>();
            return new SearchSuggestionService(
                sp.GetRequiredService<IMeilisearchClientFactory>(), hybridOpts, logger);
        });

        services.AddSingleton<ITextChunkingService, TextChunkingService>();
        services.AddSingleton<IChunkIndexingService, MeilisearchChunkIndexingService>();
        services.AddSingleton<EmbedderConfigurationService>();
        services.AddHostedService<MeilisearchTaskReconciliationService>();

        services.Configure<SearchDiagnosticsOptions>(
            configuration.GetSection(SearchDiagnosticsOptions.SectionName));
        services.AddSingleton<ISearchDiagnosticsService, MeilisearchSearchDiagnosticsService>();

        // Document extraction services
        services.Configure<ExtractionOptions>(configuration.GetSection(ExtractionOptions.SectionName));
        services.AddSingleton<DocumentFormatDetector>();
        services.AddSingleton<IDocumentExtractor, PlainTextExtractor>();
        services.AddSingleton<IDocumentExtractor, MarkdownExtractor>();
        services.AddSingleton<IDocumentExtractor, HtmlExtractor>();
        services.AddSingleton<IDocumentExtractor, PdfExtractor>();
        services.AddSingleton<IDocumentExtractor, DocxExtractor>();
        services.AddSingleton<IDocumentExtractor, DocExtractor>();
        services.AddSingleton<IDocumentExtractor, XlsxExtractor>();
        services.AddSingleton<IDocumentExtractor, XlsExtractor>();
        services.AddSingleton<IDocumentExtractor, PptxExtractor>();
        services.AddSingleton<IDocumentExtractor, PptExtractor>();
        services.AddSingleton<IDocumentExtractor, OdtExtractor>();
        services.AddSingleton<IDocumentExtractor, OdsExtractor>();
        services.AddSingleton<IDocumentExtractor, OdpExtractor>();
        services.AddSingleton<IDocumentExtractor, GeneralTextExtractor>();
        services.AddSingleton<IDocumentExtractor, RasterImageExtractor>();
        services.AddSingleton<EncodingDetector>();
        services.AddSingleton<DocumentExtractionDispatcher>();
        services.AddSingleton<StructureAwareChunker>();
        services.AddSingleton<IDocumentProcessingService, DocumentProcessingService>();

        services.AddSingleton<ICrawlStateRepository, CrawlStateRepository>();
        services.AddSingleton<ICrawlerJobRepository, CrawlerJobRepository>();
        services.AddSingleton<ICrawlerScheduleRepository, CrawlerScheduleRepository>();
        services.AddSingleton<ICrawledUrlStateRepository, CrawledUrlStateRepository>();
        services.AddSingleton<ISearchCategoryRepository, SearchCategoryRepository>();
        services.AddSingleton<ICrawlerCategoryResolver, CrawlerCategoryResolver>();

        return services;
    }
}
