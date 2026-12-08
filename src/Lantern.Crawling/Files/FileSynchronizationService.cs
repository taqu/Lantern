using Lantern.Core.Administration;
using Lantern.Core.Crawling;
using Lantern.Core.DocumentAccess;
using Lantern.Core.Extraction;
using Lantern.Core.Search;
using Microsoft.Extensions.Logging;

namespace Lantern.Crawling.Files;

public sealed class FileSynchronizationService(
    IDocumentProcessingService processingService,
    IDocumentIndexingService documentIndexing,
    IChunkIndexingService chunkIndexing,
    ICrawlStateRepository stateRepository,
    ICrawlerCategoryResolver categoryResolver,
    ILogger<FileSynchronizationService> logger,
    HybridSearchReadiness? readiness = null)
{
    private string[]? _categoryIds;
    private Guid _lastCrawlerIdForCategories = Guid.Empty;

    private async Task<string[]> GetCategoryIdsAsync(Guid crawlerId, CancellationToken cancellationToken)
    {
        if (_categoryIds != null && _lastCrawlerIdForCategories == crawlerId)
            return _categoryIds;
        _categoryIds = await categoryResolver.GetCategoryKeysAsync(crawlerId, cancellationToken);
        _lastCrawlerIdForCategories = crawlerId;
        return _categoryIds;
    }

    public async Task<(FileSyncOutcome Outcome, string? Error)> SyncAsync(
        DiscoveredFile file,
        Guid crawlerId,
        Guid scanId,
        CancellationToken cancellationToken,
        bool confirmIndexing = false,
        Guid? jobId = null)
    {
        FileState? existing = await stateRepository.FindAsync(crawlerId, file.CanonicalPath, cancellationToken);
        if (existing?.SyncStatus == CrawlSyncStatus.IndexingPending && existing.PendingMeilisearchTaskUid is not null &&
            (confirmIndexing || existing.IndexingStage is not null))
        {
            if (!confirmIndexing)
            {
                existing.LastSeenScanId = scanId;
                await stateRepository.SaveAsync(existing, cancellationToken);
                return (FileSyncOutcome.Unchanged, null);
            }

            existing.IndexingJobId = jobId;
            existing.LastSeenScanId = scanId;
            await stateRepository.SaveAsync(existing, cancellationToken);
            try
            {
                bool wasNew = existing.LastIndexedAt is null;
                await ObserveAsync(existing, cancellationToken);
                if (existing.SyncStatus == CrawlSyncStatus.Indexed &&
                    existing.FileSize == file.FileSize && existing.LastWriteTimeUtc == file.LastWriteTimeUtc)
                    return (wasNew ? FileSyncOutcome.Indexed : FileSyncOutcome.Updated, null);
            }
            catch (IndexingTaskTerminalException ex)
            {
                return (FileSyncOutcome.Failed, ex.Message);
            }
        }
        // Unchanged check — skip files that are fully indexed, have a pending task, or are deferred
        // while the embedder is still not ready (recovery happens automatically when it becomes ready).
        if (existing != null
            && existing.FileSize == file.FileSize
            && existing.LastWriteTimeUtc == file.LastWriteTimeUtc)
        {
            bool skip = existing.SyncStatus == CrawlSyncStatus.Indexed
                || (!confirmIndexing && existing.SyncStatus == CrawlSyncStatus.IndexingPending)
                || (existing.SyncStatus == CrawlSyncStatus.WaitingForEmbeddingReadiness && readiness?.IsReady != true);
            if (skip)
            {
                existing.LastSeenScanId = scanId;
                await stateRepository.SaveAsync(existing, cancellationToken);
                return (FileSyncOutcome.Unchanged, null);
            }
        }

        bool resumePassages = confirmIndexing && existing is { SyncStatus: CrawlSyncStatus.ParentIndexed }
            && existing.FileSize == file.FileSize && existing.LastWriteTimeUtc == file.LastWriteTimeUtc;
        bool isNew = existing?.LastIndexedAt is null;
        string documentId = DocumentIdentity.Generate("file", crawlerId.ToString(), file.CanonicalPath);
        string fileName = Path.GetFileName(file.CanonicalPath);
        string uri = new Uri(file.CanonicalPath).AbsoluteUri;

        DocumentInput input = DocumentInput.FromFile(file.CanonicalPath);
        DocumentProcessingResult result;
        try
        {
            result = await processingService.ProcessAsync(
                input, documentId, fileName, uri, crawlerId.ToString(), "file", cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Extraction threw for {Path}", file.CanonicalPath);
            await PersistFailureAsync(existing, file, crawlerId, documentId, scanId, ex.Message, cancellationToken);
            return (FileSyncOutcome.Failed, ex.Message);
        }

        if (!result.Success)
        {
            await PersistFailureAsync(existing, file, crawlerId, documentId, scanId, result.FailureMessage, cancellationToken);
            return (FileSyncOutcome.Failed, result.FailureMessage);
        }

        // Snapshot metadata before and after to detect mid-processing changes
        long sizeAfter;
        DateTimeOffset lwAfter;
        try
        {
            FileInfo info = new FileInfo(file.CanonicalPath);
            sizeAfter = info.Length;
            lwAfter = info.LastWriteTimeUtc;
        }
        catch
        {
            sizeAfter = file.FileSize;
            lwAfter = file.LastWriteTimeUtc;
        }

        ExtractedDocument extracted = result.Document!;
        string? extractedTitle = extracted.Metadata.Title;
        string title = !string.IsNullOrWhiteSpace(extractedTitle) ? extractedTitle : fileName;
        string[] categoryIds = await GetCategoryIdsAsync(crawlerId, cancellationToken);

        SearchDocument doc;
        try
        {
            doc = DocumentNormalizer.Normalize(new SearchDocument
            {
                SourceType = "file",
                SourceId = crawlerId.ToString(),
                Path = file.CanonicalPath,
                Title = title,
                Content = extracted.GetSearchableText(),
                SectionTitles = (result.Chunks ?? []).Select(chunk => chunk.SectionTitle).OfType<string>().Distinct().ToArray(),
                Extension = Path.GetExtension(file.CanonicalPath),
                MimeType = extracted.Metadata.Format == DocumentFormat.RasterImage
                    ? InlineContentTypes.GetContentType(Path.GetExtension(file.CanonicalPath))
                    : null,
                Size = file.FileSize,
                ModifiedAt = file.LastWriteTimeUtc,
                IndexedAt = DateTimeOffset.UtcNow,
                CategoryIds = categoryIds
            });
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Document normalization failed for {Path}", file.CanonicalPath);
            await PersistFailureAsync(existing, file, crawlerId, documentId, scanId, ex.Message, cancellationToken);
            return (FileSyncOutcome.Failed, ex.Message);
        }

        var chunks = (result.Chunks ?? []).Select(chunk => chunk.WithDocumentMetadata(doc));

        FileState state = existing ?? new FileState { CrawlerId = crawlerId, CanonicalPath = file.CanonicalPath };
        state.DocumentId = documentId;
        state.FileSize = file.FileSize;
        state.LastWriteTimeUtc = file.LastWriteTimeUtc;
        state.LastSeenScanId = scanId;
        state.IndexingJobId = jobId;
        state.SourceLocationVersion = SourceLocationSchema.CurrentVersion;

        int? parentTaskUid = null;
        try
        {
            if (!resumePassages)
            {
                parentTaskUid = await documentIndexing.SubmitUpsertAsync(doc, cancellationToken);
                if (confirmIndexing)
                    await TrackAndObserveAsync(state, parentTaskUid.Value, FileIndexingStage.Parent, cancellationToken);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Parent document indexing failed for {Path}", file.CanonicalPath);
            if (ex is not IndexingTaskTerminalException)
                await PersistFailureAsync(state, file, crawlerId, documentId, scanId, ex.Message, cancellationToken);
            return (FileSyncOutcome.Failed, ex.Message);
        }

        // Defer chunk indexing if the REST embedder is not yet verified. The parent document
        // is already submitted so keyword search remains functional for this file.
        if (readiness?.IsReady == false)
        {
            state.SyncStatus = confirmIndexing ? CrawlSyncStatus.ParentIndexed : CrawlSyncStatus.WaitingForEmbeddingReadiness;
            state.PendingMeilisearchTaskUid = confirmIndexing ? null : parentTaskUid;
            state.LastError = null;
            await stateRepository.SaveAsync(state, cancellationToken);
            logger.LogInformation(
                "Chunk indexing deferred for {Path}: waiting for embedding readiness", file.CanonicalPath);
            return (FileSyncOutcome.Deferred, null);
        }

        int? chunkTaskUid;
        try
        {
            chunkTaskUid = confirmIndexing
                ? await chunkIndexing.ReplaceDocumentChunksAsync(documentId, chunks,
                    uid => TrackAndObserveAsync(state, uid, FileIndexingStage.Prune, cancellationToken), cancellationToken)
                : await chunkIndexing.ReplaceDocumentChunksAsync(documentId, chunks, cancellationToken);
            if (confirmIndexing && chunkTaskUid is int uid)
                await TrackAndObserveAsync(state, uid, FileIndexingStage.Passages, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Chunk indexing failed for {Path}", file.CanonicalPath);
            if (ex is not IndexingTaskTerminalException)
                await PersistFailureAsync(state, file, crawlerId, documentId, scanId, ex.Message, cancellationToken);
            return (FileSyncOutcome.Failed, ex.Message);
        }

        // Only record the fingerprint that was valid when processing started; if file changed mid-flight, mark for retry
        state.LastIndexedAt = DateTimeOffset.UtcNow;
        state.SourceLocationVersion = SourceLocationSchema.CurrentVersion;
        state.LastError = null;

        if (sizeAfter != file.FileSize || lwAfter != file.LastWriteTimeUtc)
        {
            // File changed while we were processing it; mark for retry next scan
            state.SyncStatus = CrawlSyncStatus.PendingRetry;
            state.PendingMeilisearchTaskUid = null;
            logger.LogWarning("File changed during processing: {Path}", file.CanonicalPath);
        }
        else
        {
            state.SyncStatus = confirmIndexing ? CrawlSyncStatus.Indexed : CrawlSyncStatus.IndexingPending;
            // Prefer the chunk upsert task UID: that task calls the REST embedder and can fail
            // independently (e.g. Rejected URI). Fall back to parent task UID when hybrid search
            // is disabled or the document produced no chunks.
            state.PendingMeilisearchTaskUid = confirmIndexing ? null : chunkTaskUid ?? parentTaskUid;
        }

        await stateRepository.SaveAsync(state, cancellationToken);
        return (isNew ? FileSyncOutcome.Indexed : FileSyncOutcome.Updated, null);
    }

    private async Task TrackAndObserveAsync(FileState state, int uid, string stage, CancellationToken ct)
    {
        state.PendingMeilisearchTaskUid = uid;
        state.IndexingStage = stage;
        state.IndexingTaskSubmittedAt = DateTimeOffset.UtcNow;
        state.SyncStatus = CrawlSyncStatus.IndexingPending;
        state.LastError = null;
        // Record an accepted UID even when cancellation arrives with the response.
        await stateRepository.SaveAsync(state, CancellationToken.None);
        await ObserveAsync(state, ct);
    }

    internal async Task<IReadOnlyList<string>> ObserveRemainingJobTasksAsync(Guid jobId, Guid scanId, CancellationToken ct)
    {
        var errors = new List<string>();
        foreach (FileState state in await stateRepository.GetJobIndexingStatesAsync(jobId, ct))
        {
            if (state.LastSeenScanId == scanId || state.SyncStatus != CrawlSyncStatus.IndexingPending ||
                state.PendingMeilisearchTaskUid is null)
                continue;
            try { await ObserveAsync(state, ct); }
            catch (IndexingTaskTerminalException ex) { errors.Add(ex.Message); }
        }
        return errors;
    }

    private async Task ObserveAsync(FileState state, CancellationToken ct)
    {
        int uid = state.PendingMeilisearchTaskUid!.Value;
        string operation = state.IndexingStage switch
        {
            FileIndexingStage.Parent => "index document",
            FileIndexingStage.Prune => "remove obsolete document passages",
            _ => "index document passages"
        };
        int retryDelay = 2;
        while (true)
        {
            try
            {
                bool? passageTask = state.IndexingStage is null ? null : state.IndexingStage != FileIndexingStage.Parent;
                await documentIndexing.WaitForCrawlTaskAsync(uid, operation, passageTask, async status =>
                {
                    string message = $"Last observed Meilisearch status: {status}.";
                    if (state.LastError == message) return;
                    state.LastError = message;
                    await stateRepository.SaveAsync(state, CancellationToken.None);
                }, ct);
                state.SyncStatus = state.IndexingStage is FileIndexingStage.Parent or FileIndexingStage.Prune
                    ? CrawlSyncStatus.ParentIndexed : CrawlSyncStatus.Indexed;
                if (state.SyncStatus == CrawlSyncStatus.Indexed)
                    state.LastIndexedAt = DateTimeOffset.UtcNow;
                state.LastError = null;
                break;
            }
            catch (IndexingTaskTerminalException ex)
            {
                state.SyncStatus = ex.Canceled ? CrawlSyncStatus.IndexingCanceled : CrawlSyncStatus.Failed;
                state.LastError = ex.Message;
                state.PendingMeilisearchTaskUid = null;
                await stateRepository.SaveAsync(state, CancellationToken.None);
                throw;
            }
            catch (Exception ex) when (ex is TimeoutException or HttpRequestException)
            {
                state.LastError = $"Outcome unknown. {ex.Message}";
                await stateRepository.SaveAsync(state, CancellationToken.None);
                logger.LogWarning("Indexing task {TaskUid} is still awaiting confirmation: {Reason}", uid, ex.Message);
                await Task.Delay(TimeSpan.FromSeconds(retryDelay), ct);
                retryDelay = Math.Min(retryDelay * 2, 30);
            }
        }
        state.PendingMeilisearchTaskUid = null;
        await stateRepository.SaveAsync(state, CancellationToken.None);
    }

    private async Task PersistFailureAsync(
        FileState? existing,
        DiscoveredFile file,
        Guid crawlerId,
        string documentId,
        Guid scanId,
        string? error,
        CancellationToken cancellationToken)
    {
        // Preserve existing indexed state – only update scan tracking and error fields
        FileState state = existing ?? new FileState
        {
            CrawlerId = crawlerId,
            DocumentId = documentId,
            CanonicalPath = file.CanonicalPath,
            FileSize = file.FileSize,
            LastWriteTimeUtc = file.LastWriteTimeUtc
        };
        state.LastSeenScanId = scanId;
        state.SyncStatus = CrawlSyncStatus.Failed;
        state.PendingMeilisearchTaskUid = null;
        state.LastError = error;
        try { await stateRepository.SaveAsync(state, cancellationToken); } catch (Exception ex) { logger.LogError(ex, "Could not persist failure state for {Path}", file.CanonicalPath); }
    }
}
