using Lantern.Core.Crawling;
using Lantern.Core.Search;
using Meilisearch;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Lantern.Infrastructure.Search;

/// <summary>
/// Background service that polls Meilisearch for the outcome of submitted document
/// upsert tasks and transitions <see cref="CrawlSyncStatus.IndexingPending"/> records
/// to <see cref="CrawlSyncStatus.Indexed"/> or <see cref="CrawlSyncStatus.Failed"/>.
/// </summary>
public sealed class MeilisearchTaskReconciliationService : BackgroundService
{
    private readonly ICrawlStateRepository _stateRepository;
    private readonly IMeilisearchClientFactory _clientFactory;
    private readonly IMeilisearchCredentialManager _credentialManager;
    private readonly MeilisearchOptions _options;
    private readonly ILogger<MeilisearchTaskReconciliationService> _logger;
    private readonly string? _chunkIndex;

    private const int BatchSize = 50;

    public MeilisearchTaskReconciliationService(
        ICrawlStateRepository stateRepository,
        IMeilisearchClientFactory clientFactory,
        IMeilisearchCredentialManager credentialManager,
        IOptions<MeilisearchOptions> options,
        ILogger<MeilisearchTaskReconciliationService> logger,
        IOptions<HybridSearchOptions>? hybridOptions = null)
    {
        _stateRepository = stateRepository;
        _clientFactory = clientFactory;
        _credentialManager = credentialManager;
        _options = options.Value;
        _logger = logger;
        _chunkIndex = hybridOptions?.Value.ChunkIndexName;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Wait for Meilisearch credentials before attempting any task queries
        while (!_credentialManager.IsReady && !stoppingToken.IsCancellationRequested)
            await Task.Delay(500, stoppingToken);

        if (stoppingToken.IsCancellationRequested) return;

        MeilisearchClient client = _clientFactory.GetIndexingClient();

        // Run an immediate reconciliation pass on startup to handle tasks that were pending
        // before the previous shutdown, then continue at the regular interval.
        await RunReconciliationPassAsync(client, stoppingToken);

        using PeriodicTimer timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(1, _options.TaskReconciliationIntervalSeconds)));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await RunReconciliationPassAsync(client, stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task RunReconciliationPassAsync(MeilisearchClient client, CancellationToken ct)
    {
        try
        {
            long afterId = 0;
            while (true)
            {
                IReadOnlyList<FileState> pending = await _stateRepository.FindPendingIndexingAsync(BatchSize, ct, afterId);
                if (pending.Count == 0) return;
                afterId = pending[^1].Id;
                foreach (FileState file in pending)
                    await ReconcileAsync(client, file, ct);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Task reconciliation pass encountered an unexpected error");
        }
    }

    private async Task ReconcileAsync(MeilisearchClient client, FileState file, CancellationToken ct)
    {
        int uid = file.PendingMeilisearchTaskUid!.Value;
        try
        {
            TaskResource task = await client.GetTaskAsync(uid, ct);
            string? expectedIndex = file.IndexingStage switch
            {
                FileIndexingStage.Parent => _options.IndexName,
                FileIndexingStage.Prune or FileIndexingStage.Passages => _chunkIndex,
                _ => null
            };
            if (expectedIndex != null && task.IndexUid != expectedIndex)
            {
                await _stateRepository.RecordPendingIndexingObservationAsync(file.Id, uid,
                    "Outcome unknown. The task belongs to a different index.", ct);
                return;
            }

            CrawlSyncStatus? status = task.Status switch
            {
                TaskInfoStatus.Succeeded when file.IndexingStage is FileIndexingStage.Parent or FileIndexingStage.Prune => CrawlSyncStatus.ParentIndexed,
                TaskInfoStatus.Succeeded => CrawlSyncStatus.Indexed,
                TaskInfoStatus.Failed => CrawlSyncStatus.Failed,
                TaskInfoStatus.Canceled => CrawlSyncStatus.IndexingCanceled,
                _ => null
            };
            if (status is null)
            {
                await _stateRepository.RecordPendingIndexingObservationAsync(file.Id, uid, $"Last observed Meilisearch status: {task.Status}.", ct);
                return;
            }
            string? error = task.Status == TaskInfoStatus.Succeeded ? null :
                $"Meilisearch task {uid} {task.Status}. {MeilisearchIndexingService.DescribeCrawlTaskError(task)}";
            if (await _stateRepository.TryResolvePendingIndexingAsync(file.Id, uid, error, ct, status))
                _logger.LogInformation("Meilisearch task {TaskUid} for document {DocumentId} finished: {Status}", uid, file.DocumentId, task.Status);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            string reason = ex is MeilisearchApiError api ? api.Code : ex.GetType().Name;
            await _stateRepository.RecordPendingIndexingObservationAsync(file.Id, uid,
                $"Outcome unknown ({reason}). The original task will be checked again.", ct);
            _logger.LogWarning("Could not observe Meilisearch task {TaskUid} for document {DocumentId}: {Reason}", uid, file.DocumentId, reason);
        }
    }
}
