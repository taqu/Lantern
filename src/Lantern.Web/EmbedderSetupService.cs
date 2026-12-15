using Lantern.Core.Search;
using Lantern.Embedding;
using Lantern.Infrastructure.Search;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Lantern.Web;

/// <summary>
/// Waits for the embedding model to load, then configures the REST embedder on
/// the Meilisearch chunk index so that hybrid search queries can execute.
/// Runs once in the background after startup and does not block the web host.
/// </summary>
internal sealed class EmbedderSetupService : BackgroundService
{
    private readonly EmbedderConfigurationService _embedderConfig;
    private readonly IChunkIndexingService _chunkIndexing;
    private readonly EmbeddingServiceStatus _embeddingStatus;
    private readonly IMeilisearchCredentialManager _credentialManager;
    private readonly EmbeddingOptions _embeddingOptions;
    private readonly ILogger<EmbedderSetupService> _logger;
    private readonly HybridSearchReadiness _readiness;

    public EmbedderSetupService(
        EmbedderConfigurationService embedderConfig,
        IChunkIndexingService chunkIndexing,
        EmbeddingServiceStatus embeddingStatus,
        IMeilisearchCredentialManager credentialManager,
        IOptions<EmbeddingOptions> embeddingOptions,
        HybridSearchReadiness readiness,
        ILogger<EmbedderSetupService> logger)
    {
        _embedderConfig = embedderConfig;
        _chunkIndexing = chunkIndexing;
        _embeddingStatus = embeddingStatus;
        _credentialManager = credentialManager;
        _embeddingOptions = embeddingOptions.Value;
        _logger = logger;
        _readiness = readiness;
    }

    protected override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        try
        {
            // 1. Wait for Meilisearch credentials
            while (!_credentialManager.IsReady && !cancellationToken.IsCancellationRequested)
                await Task.Delay(500, cancellationToken);
            if (cancellationToken.IsCancellationRequested) return;

            // 2. Wait for embedding model to load
            _readiness.ReportIndexingSetup("loading the embedding model");
            while (_embeddingStatus.Status == ModelStatus.NotLoaded || _embeddingStatus.Status == ModelStatus.Loading)
            {
                if (cancellationToken.IsCancellationRequested) return;
                await Task.Delay(500, cancellationToken);
            }
            if (_embeddingStatus.Status == ModelStatus.Failed)
            {
                _logger.LogWarning("Embedding model failed to load; hybrid search embedder not configured. {Message}",
                    _embeddingStatus.Message);
                _readiness.ReportIndexingSetup("loading the embedding model", failure: "The embedding model failed to load. Check Lantern embedding logs.");
                return;
            }

            // 3. Ensure chunk index exists (retry on transient Meilisearch errors)
            _readiness.ReportIndexingSetup("initializing the Meilisearch chunk index");
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    await _chunkIndexing.EnsureIndexAsync(cancellationToken);
                    break;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "Failed to initialize chunk index; retrying in 30 s.");
                    await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
                }
            }
            if (cancellationToken.IsCancellationRequested) return;

            // 4. Wait for the embedding HTTP server to begin listening
            _readiness.ReportIndexingSetup("waiting for the embedding HTTP server");
            await _embeddingStatus.Listening.WaitAsync(cancellationToken);
            if (cancellationToken.IsCancellationRequested) return;
            string embedUrl = _embeddingOptions.Endpoint.AbsoluteUri;

            // 5. Configure the REST embedder on the Meilisearch chunk index.
            _readiness.ReportIndexingSetup("configuring the Meilisearch REST embedder");
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    await _embedderConfig.ConfigureEmbedderAsync(embedUrl, cancellationToken, (uid, operation) =>
                        _readiness.ReportIndexingSetup($"observing Meilisearch embedder settings task {uid}", operation));
                    break;
                }
                catch (Exception ex) when (ex is not (OperationCanceledException or IndexingTaskTerminalException))
                {
                    _logger.LogError(ex, "Failed to configure Meilisearch embedder; retrying in 30 s.");
                    await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
                }
            }
            if (cancellationToken.IsCancellationRequested) return;
            _readiness.CompleteIndexingSetup();

            // 6. Periodic semantic probe for search health
            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
            do
            {
                try
                {
                    await _embedderConfig.VerifyConnectionAsync(cancellationToken);
                    if (!_readiness.IsReady)
                        _logger.LogInformation("Meilisearch semantic query succeeded. Hybrid search ready.");
                    _readiness.SetReady(true);
                }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                {
                    _readiness.SetReady(false);
                    if (IsRejectedUriError(ex))
                        _logger.LogError(
                            "EmbeddingNetworkPolicyRejected: Meilisearch cannot reach the REST embedding " +
                            "server because its SSRF protection has rejected the loopback URI. " +
                            "Start Meilisearch with --experimental-allowed-ip-networks 127.0.0.0/8 " +
                            "(or MEILI_EXPERIMENTAL_ALLOWED_IP_NETWORKS=127.0.0.0/8). " +
                            "Embedding endpoint: {EmbedUrl}",
                            _embeddingOptions.Endpoint.AbsoluteUri);
                    else
                        _logger.LogWarning(ex, "Meilisearch semantic query probe failed.");
                }
            } while (await timer.WaitForNextTickAsync(cancellationToken));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (IndexingTaskTerminalException ex)
        {
            _logger.LogError("Embedder setup failed. {Reason}", ex.Message);
            _readiness.ReportIndexingSetup("initializing the embedder", failure: ex.Message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled error in embedder setup service.");
            _readiness.ReportIndexingSetup("initializing the embedder", failure: "Embedder setup stopped. Check Lantern embedder setup logs.");
        }
    }

    private static bool IsRejectedUriError(Exception ex)
    {
        string msg = ex.Message;
        return msg.Contains("Rejected URI", StringComparison.OrdinalIgnoreCase)
            || msg.Contains("bad uri", StringComparison.OrdinalIgnoreCase);
    }

    public override void Dispose()
    {
        _readiness.SetReady(false);
        base.Dispose();
    }
}
