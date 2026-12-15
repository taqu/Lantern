using System.Text.Json.Nodes;
using Lantern.Core.Search;
using Meilisearch;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Lantern.Infrastructure.Search;

public sealed class EmbedderConfigurationService
{
    private readonly IMeilisearchClientFactory _clientFactory;
    private MeilisearchClient _client = null!;
    private readonly HybridSearchOptions _options;
    private readonly MeilisearchOptions _documentOptions;
    private readonly ILogger<EmbedderConfigurationService> _logger;
    private readonly IDocumentIndexingService _taskMonitor;
    private int? _pendingTaskUid;

    public EmbedderConfigurationService(
        IMeilisearchClientFactory clientFactory,
        IOptions<HybridSearchOptions> options,
        IOptions<MeilisearchOptions> documentOptions,
        ILogger<EmbedderConfigurationService> logger,
        IDocumentIndexingService? taskMonitor = null)
    {
        _clientFactory = clientFactory;
        _options = options.Value;
        _documentOptions = documentOptions.Value;
        _logger = logger;
        _taskMonitor = taskMonitor ?? new MeilisearchIndexingService(clientFactory, _documentOptions,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<MeilisearchIndexingService>.Instance);
    }

    private void EnsureClient()
    {
        if (null == _client)
        {
            _client = _clientFactory.GetIndexingClient();
        }
    }
    private const string EmbedderDocumentTemplate = "{{doc.title}}\n{{doc.sectionTitle}}\n{{doc.content}}";
    internal const int EmbedderDimensions = 384;

    private async Task<bool> IsAlreadyConfiguredAsync(Meilisearch.Index index, string embedderName, string embedUrl, CancellationToken cancellationToken)
    {
        try
        {
            Dictionary<string, Embedder>? current = await index.GetEmbeddersAsync(cancellationToken);
            if (current == null || !current.TryGetValue(embedderName, out Embedder? existing)) return false;
            if (!(existing.Source == EmbedderSource.Rest
                && existing.Url == embedUrl
                && existing.Dimensions == EmbedderDimensions
                && existing.DocumentTemplate == EmbedderDocumentTemplate
                && existing.DocumentTemplateMaxBytes == 8192
                && JsonNode.DeepEquals(System.Text.Json.JsonSerializer.SerializeToNode(existing.Request),
                    new JsonObject { ["text"] = "{{text}}" })
                && JsonNode.DeepEquals(System.Text.Json.JsonSerializer.SerializeToNode(existing.Response),
                    new JsonObject { ["embedding"] = "{{embedding}}" })))
                return false;

            // Also verify distribution config matches
            var desiredDist = _options.Distribution;
            if (desiredDist == null)
                return existing.Distribution == null
                    || (existing.Distribution.Mean == 0.0 && existing.Distribution.Sigma == 0.0);
            return existing.Distribution != null
                && existing.Distribution.Mean == desiredDist.Mean
                && existing.Distribution.Sigma == desiredDist.Sigma;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Could not read current embedder configuration; will re-apply");
            return false;
        }
    }

    public async Task ConfigureEmbedderAsync(string embedUrl, CancellationToken cancellationToken = default,
        Action<int, Task>? observeOperation = null)
    {
        string indexName = _options.ChunkIndexName;
        string embedderName = _options.EmbedderName;

        _logger.LogInformation("Configuring REST embedder '{EmbedderName}' on index '{IndexName}'", embedderName, indexName);

        EnsureClient();
        Meilisearch.Index index = _client.Index(indexName);

        if (_pendingTaskUid is null && await IsAlreadyConfiguredAsync(index, embedderName, embedUrl, cancellationToken))
        {
            _logger.LogInformation(
                "REST embedder '{EmbedderName}' on index '{IndexName}' is already configured with matching URL and dimensions; skipping update to avoid re-embedding.",
                embedderName, indexName);
            return;
        }

        Embedder embedder = new Embedder
        {
            Source = EmbedderSource.Rest,
            Url = embedUrl,
            Dimensions = EmbedderDimensions,
            Request = new Dictionary<string, object> { ["text"] = "{{text}}" },
            Response = new Dictionary<string, object> { ["embedding"] = "{{embedding}}" },
            DocumentTemplate = EmbedderDocumentTemplate,
            DocumentTemplateMaxBytes = 8192
        };
        if (_options.Distribution is { } dist)
        {
            embedder.Distribution = new EmbedderDistribution(dist.Mean, dist.Sigma);
            _logger.LogInformation(
                "Applying score distribution calibration: mean={Mean}, sigma={Sigma}", dist.Mean, dist.Sigma);
        }
        Dictionary<string, Embedder> embedders = new Dictionary<string, Embedder> { [embedderName] = embedder };

        try
        {
            int uid = _pendingTaskUid ??= (await index.UpdateEmbeddersAsync(embedders, cancellationToken)).TaskUid;
            _logger.LogInformation("Waiting for embedder settings task {TaskUid}", uid);
            Task observation = _taskMonitor.WaitForCrawlTaskAsync(uid, "configure REST embedder", true, status =>
            {
                _logger.LogDebug("Embedder settings task {TaskUid} is {Status}", uid, status);
                return Task.CompletedTask;
            }, cancellationToken);
            observeOperation?.Invoke(uid, observation);
            await observation;
            _pendingTaskUid = null;
            _logger.LogInformation("Embedder '{EmbedderName}' configured on index '{IndexName}'", embedderName, indexName);
        }
        catch (MeilisearchApiError ex) when (ex.Code is "missing_authorization_header" or "invalid_api_key")
        {
            throw new MeilisearchAuthenticationException(ex);
        }
        catch (Exception ex)
        {
            if (ex is IndexingTaskTerminalException)
                _pendingTaskUid = null;
            _logger.LogError(ex, "Failed to configure embedder '{EmbedderName}' on index '{IndexName}'", embedderName, indexName);
            throw;
        }
    }

    public async Task VerifyConnectionAsync(CancellationToken cancellationToken)
    {
        await _clientFactory.GetSearchClient().Index(_options.ChunkIndexName).SearchAsync<object>("test", new SearchQuery
        {
            Limit = 1,
            Hybrid = new HybridSearch { Embedder = _options.EmbedderName, SemanticRatio = 1 }
        }, cancellationToken);
    }
}
