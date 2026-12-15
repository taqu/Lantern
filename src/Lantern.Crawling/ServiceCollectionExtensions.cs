using Lantern.Core.Crawling;
using Lantern.Core.Jobs;
using Lantern.Crawling.Files;
using Lantern.Crawling.Jobs;
using Lantern.Crawling.Web;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Lantern.Crawling;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddLanternCrawling(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<FileCrawlingOptions>()
            .Bind(configuration.GetSection(FileCrawlingOptions.SectionName))
            .Validate(options => options.QueueCapacity > 0 && options.HybridReadinessTimeoutSeconds > 0,
                "FileCrawling queue capacity and hybrid readiness timeout must be positive.");
        services.Configure<JobOptions>(configuration.GetSection(JobOptions.SectionName));
        services.AddSingleton<DirectoryEnumerator>();
        services.AddSingleton<FileSynchronizationService>();
        services.AddSingleton<DeletionReconciler>();
        services.AddSingleton<IFileCrawler, FileCrawler>();
        services.Configure<WebCrawlingOptions>(configuration.GetSection(WebCrawlingOptions.SectionName));
        services.AddSingleton<CrawlBoundaryValidator>();
        services.AddSingleton<IWebCrawler, WebCrawler>();
        services.AddSingleton<CrawlerJobService>();
        services.AddSingleton<JobDispatcherService>();
        services.AddHostedService(sp => sp.GetRequiredService<JobDispatcherService>());
        services.AddSingleton<CrawlerSchedulerService>();
        services.AddHostedService(sp => sp.GetRequiredService<CrawlerSchedulerService>());
        services.AddSingleton<ISchedulerHealthService>(sp => sp.GetRequiredService<CrawlerSchedulerService>());
        services.AddHostedService<RetentionCleanupService>();
        return services;
    }
}
