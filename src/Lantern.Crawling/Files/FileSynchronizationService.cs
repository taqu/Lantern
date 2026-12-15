using System.Diagnostics;
using Lantern.Core.Administration;
using Lantern.Core.Crawling;
using Lantern.Core.DocumentAccess;
using Lantern.Core.Extraction;
using Lantern.Core.Search;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Lantern.Crawling.Files;

public sealed class FileSynchronizationService(
    IDocumentProcessingService processingService,
    IDocumentIndexingService documentIndexing,
    IChunkIndexingService chunkIndexing,
    ICrawlStateRepository stateRepository,
    ICrawlerCategoryResolver categoryResolver,
    ILogger<FileSynchronizationService> logger,
    HybridSearchReadiness? readiness = null,
    IOptions<FileCrawlingOptions>? options = null)
{
    public async Task<(FileSyncOutcome Outcome, string? Error)> SyncAsync(
        DiscoveredFile file,
        Guid crawlerId,
        Guid scanId,
        CancellationToken cancellationToken,
        Guid? jobId = null)
    {
        bool verifyHybrid = chunkIndexing.CanVerifyCrawlChunks;
        FileState? existing = await stateRepository.FindAsync(crawlerId, file.CanonicalPath, cancellationToken);
        bool wasPending = existing?.PendingMeilisearchTaskUid is not null;
        if (existing is
            {
                PendingMeilisearchTaskUid: not null,
                SyncStatus: CrawlSyncStatus.IndexingPending or CrawlSyncStatus.WaitingForEmbeddingReadiness
            })
        {
            if (existing.SyncStatus == CrawlSyncStatus.WaitingForEmbeddingReadiness)
                existing.IndexingStage = FileIndexingStage.Parent;
            existing.SyncStatus = CrawlSyncStatus.IndexingPending;
            existing.IndexingJobId = jobId;
            existing.LastSeenScanId = scanId;
            await stateRepository.SaveAsync(existing, cancellationToken);
            try
            {
                bool wasNew = existing.LastIndexedAt is null;
                await ObserveAsync(existing, cancellationToken);
                if (!verifyHybrid && existing.SyncStatus == CrawlSyncStatus.Indexed &&
                    existing.FileSize == file.FileSize && existing.LastWriteTimeUtc == file.LastWriteTimeUtc)
                    return (wasNew ? FileSyncOutcome.Indexed : FileSyncOutcome.Updated, null);
            }
            catch (IndexingTaskTerminalException ex)
            {
                return (FileSyncOutcome.Failed, $"index_task_terminal: {ex.Message}");
            }
            catch (IndexingTaskOutcomeUnknownException ex)
            {
                return (FileSyncOutcome.Unresolved, ex.Message);
            }
        }
        bool sameFingerprint = existing is not null && existing.FileSize == file.FileSize &&
            existing.LastWriteTimeUtc == file.LastWriteTimeUtc;
        bool previouslyIndexed = existing?.SyncStatus == CrawlSyncStatus.Indexed;
        if (!verifyHybrid && previouslyIndexed && sameFingerprint)
        {
            existing!.LastSeenScanId = scanId;
            await stateRepository.SaveAsync(existing, cancellationToken);
            return (FileSyncOutcome.Unchanged, null);
        }

        bool resumePassages = existing?.SyncStatus == CrawlSyncStatus.ParentIndexed && sameFingerprint;
        bool isNew = existing?.LastIndexedAt is null;
        string documentId = DocumentIdentity.Generate("file", crawlerId.ToString(), file.CanonicalPath);
        using var scope = logger.BeginScope("Crawl {ScanId} document {DocumentId}", scanId, documentId);
        string fileName = Path.GetFileName(file.CanonicalPath);
        string uri = new Uri(file.CanonicalPath).AbsoluteUri;

        DocumentInput input = DocumentInput.FromFile(file.CanonicalPath);
        DocumentProcessingResult result;
        long extractionStarted = Stopwatch.GetTimestamp();
        try
        {
            result = await processingService.ProcessAsync(
                input, documentId, fileName, uri, crawlerId.ToString(), "file", cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            string error = $"extraction_exception: {ex.GetType().Name}";
            await PersistOutcomeAsync(existing, file, crawlerId, documentId, scanId, error, cancellationToken);
            return (FileSyncOutcome.Failed, error);
        }
        logger.LogDebug("Extraction and chunking took {ExtractionMs} ms", Stopwatch.GetElapsedTime(extractionStarted).TotalMilliseconds);
        cancellationToken.ThrowIfCancellationRequested();

        if (!result.Success)
        {
            var (skip, diagnostic) = result.FailureCategory switch
            {
                ExtractionFailureCategory.UnsupportedFormat => (true, "unsupported_format: No extractor supports this file."),
                ExtractionFailureCategory.FileTooLarge => (true, "file_size_limit: The file exceeds the extraction size limit."),
                ExtractionFailureCategory.ResourceLimitExceeded => (true, "extraction_resource_limit: The document exceeds an extraction resource limit."),
                ExtractionFailureCategory.EncryptedDocument => (true, "encrypted_document: The document requires a password for extraction."),
                ExtractionFailureCategory.NoExtractableText => (true, "no_extractable_text: The document has no searchable text."),
                ExtractionFailureCategory.InvalidDocument => (false, "invalid_document: The extractor could not read the document structure."),
                ExtractionFailureCategory.ExtractionTimeout => (false, "extraction_timeout: Extraction did not complete."),
                _ => (false, "extraction_failed: The extractor failed while reading the document.")
            };
            await PersistOutcomeAsync(existing, file, crawlerId, documentId, scanId, diagnostic, cancellationToken,
                skip ? CrawlSyncStatus.Skipped : CrawlSyncStatus.Failed);
            return (skip ? FileSyncOutcome.Skipped : FileSyncOutcome.Failed, diagnostic);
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
        string[] categoryIds = await categoryResolver.GetCategoryKeysAsync(crawlerId, cancellationToken);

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
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            string error = $"normalization_failed: {ex.GetType().Name}";
            await PersistOutcomeAsync(existing, file, crawlerId, documentId, scanId, error, cancellationToken);
            return (FileSyncOutcome.Failed, error);
        }

        var chunks = (result.Chunks ?? []).Select(chunk => chunk.WithDocumentMetadata(doc)).ToArray();

        FileState state = existing ?? new FileState { CrawlerId = crawlerId, CanonicalPath = file.CanonicalPath };
        state.DocumentId = documentId;
        state.FileSize = file.FileSize;
        state.LastWriteTimeUtc = file.LastWriteTimeUtc;
        state.LastSeenScanId = scanId;
        state.IndexingJobId = jobId;
        state.SourceLocationVersion = SourceLocationSchema.CurrentVersion;

        try
        {
            bool parentConfirmed = verifyHybrid && sameFingerprint
                ? await documentIndexing.VerifyCrawlParentAsync(doc, cancellationToken)
                : resumePassages;
            logger.LogDebug("Crawl {ScanId} document {DocumentId} existing parent matches {ParentConfirmed}; source fingerprint matches {SameFingerprint}",
                scanId, documentId, parentConfirmed, sameFingerprint);
            if (!parentConfirmed)
            {
                long submissionStarted = Stopwatch.GetTimestamp();
                int parentTaskUid = await documentIndexing.SubmitUpsertAsync(doc, cancellationToken);
                logger.LogDebug("Parent submission {TaskUid} took {SubmissionMs} ms",
                    parentTaskUid, Stopwatch.GetElapsedTime(submissionStarted).TotalMilliseconds);
                await TrackAndObserveAsync(state, parentTaskUid, FileIndexingStage.Parent, cancellationToken);
            }
            else if (!previouslyIndexed)
            {
                state.SyncStatus = CrawlSyncStatus.ParentIndexed;
            }

            if (readiness?.IsIndexingConfigured == false)
            {
                logger.LogDebug("Crawl {ScanId} document {DocumentId} waiting for embedder configuration at {MonitoringStartedAt}",
                    scanId, documentId, DateTimeOffset.UtcNow);
                await readiness.WaitForIndexingSetupAsync(
                    TimeSpan.FromSeconds(options?.Value.HybridReadinessTimeoutSeconds ?? 90), cancellationToken);
            }

            bool passagesConfirmed = verifyHybrid && sameFingerprint && parentConfirmed &&
                await chunkIndexing.VerifyCrawlChunksAsync(documentId, chunks, cancellationToken);
            if (!passagesConfirmed)
            {
                int? chunkTaskUid = await chunkIndexing.ReplaceCrawlChunksAsync(documentId, chunks,
                    uid => TrackAndObserveAsync(state, uid, FileIndexingStage.Prune, cancellationToken),
                    uid => TrackAndObserveAsync(state, uid, FileIndexingStage.PartialPassages, cancellationToken), cancellationToken);
                if (chunkTaskUid is int uid)
                    await TrackAndObserveAsync(state, uid, verifyHybrid ? FileIndexingStage.PassagesAwaitingVerification : FileIndexingStage.Passages,
                        cancellationToken);
                if (verifyHybrid && !await chunkIndexing.VerifyCrawlChunksAsync(documentId, chunks, cancellationToken))
                    throw new IndexingTaskTerminalException(
                        $"chunk_verification_failed: Document {documentId} is missing current passages or valid vectors after indexing. Check Meilisearch chunk and embedder settings.", false);
            }
            else if (parentConfirmed && previouslyIndexed && !wasPending && sizeAfter == file.FileSize && lwAfter == file.LastWriteTimeUtc)
            {
                state.LastError = null;
                await stateRepository.SaveAsync(state, cancellationToken);
                return (FileSyncOutcome.Unchanged, null);
            }
        }
        catch (IndexingTaskOutcomeUnknownException ex)
        {
            state.LastError = ex.Message;
            await stateRepository.SaveAsync(state, CancellationToken.None);
            return (FileSyncOutcome.Unresolved, ex.Message);
        }
        catch (IndexingTaskTerminalException ex)
        {
            if (state.SyncStatus is CrawlSyncStatus.ParentIndexed or CrawlSyncStatus.Indexed)
            {
                state.SyncStatus = CrawlSyncStatus.ParentIndexed;
                state.LastError = ex.Message;
                await stateRepository.SaveAsync(state, CancellationToken.None);
            }
            return (FileSyncOutcome.Failed, $"index_task_terminal: {ex.Message}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            if (state.PendingMeilisearchTaskUid is int acceptedUid)
            {
                string pendingError = $"index_checkpoint_failed: Meilisearch task {acceptedUid} was accepted. {ex.GetType().Name}";
                state.LastError = pendingError;
                try { await stateRepository.SaveAsync(state, CancellationToken.None); }
                catch (Exception checkpointError)
                {
                    logger.LogWarning("Could not record accepted task {TaskUid} for document {DocumentId}: {ExceptionType}",
                        acceptedUid, documentId, checkpointError.GetType().Name);
                }
                return (FileSyncOutcome.Unresolved, pendingError);
            }
            bool uncertain = ex is TimeoutException or OperationCanceledException or HttpRequestException;
            string error = uncertain
                ? $"index_request_unconfirmed: {ex.GetType().Name}. Check Meilisearch task history for document {documentId}."
                : $"index_request_failed: {ex.GetType().Name}";
            if (state.SyncStatus != CrawlSyncStatus.ParentIndexed)
                await PersistOutcomeAsync(state, file, crawlerId, documentId, scanId, error, cancellationToken);
            else
            {
                state.LastError = error;
                await stateRepository.SaveAsync(state, cancellationToken);
            }
            return (uncertain ? FileSyncOutcome.Unresolved : FileSyncOutcome.Failed, error);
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
            state.SyncStatus = CrawlSyncStatus.Indexed;
        }

        await stateRepository.SaveAsync(state, cancellationToken);
        return (isNew ? FileSyncOutcome.Indexed : FileSyncOutcome.Updated, null);
    }

    internal async Task TrackAndObserveAsync(FileState state, int uid, string stage, CancellationToken ct)
    {
        state.PendingMeilisearchTaskUid = uid;
        state.IndexingStage = stage;
        state.IndexingTaskSubmittedAt = DateTimeOffset.UtcNow;
        state.SyncStatus = CrawlSyncStatus.IndexingPending;
        state.LastError = null;
        // Record an accepted UID even when cancellation arrives with the response.
        await stateRepository.SaveAsync(state, CancellationToken.None);
        logger.LogDebug("Crawl {ScanId} document {DocumentId} is waiting for Meilisearch task {TaskUid} at stage {IndexingStage}. Checkpoint submission {SubmittedAt}, monitoring started {MonitoringStartedAt}",
            state.LastSeenScanId, state.DocumentId, uid, stage, state.IndexingTaskSubmittedAt, DateTimeOffset.UtcNow);
        await ObserveAsync(state, ct);
    }

    internal async Task<(IReadOnlyList<string> Errors, bool Unresolved)> ObserveRemainingJobTasksAsync(Guid jobId, Guid scanId, CancellationToken ct)
    {
        var errors = new List<string>();
        bool unresolved = false;
        foreach (FileState state in await stateRepository.GetJobIndexingStatesAsync(jobId, ct))
        {
            if (state.LastSeenScanId == scanId || state.SyncStatus != CrawlSyncStatus.IndexingPending ||
                state.PendingMeilisearchTaskUid is null)
                continue;
            try { await ObserveAsync(state, ct); }
            catch (Exception ex) when (ex is IndexingTaskTerminalException or IndexingTaskOutcomeUnknownException)
            {
                errors.Add(ex.Message);
                unresolved |= ex is IndexingTaskOutcomeUnknownException;
            }
        }
        return (errors, unresolved);
    }

    internal async Task ObserveAsync(FileState state, CancellationToken ct)
    {
        int uid = state.PendingMeilisearchTaskUid!.Value;
        string operation = state.IndexingStage ?? FileIndexingStage.Passages;
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                bool? passageTask = FileIndexingStage.IsPassageTask(state.IndexingStage);
                await documentIndexing.WaitForCrawlTaskAsync(uid, operation, passageTask, async status =>
                {
                    string message = $"Last observed Meilisearch status: {status}.";
                    if (state.LastError == message) return;
                    logger.LogDebug("Crawl {ScanId} document {DocumentId} observed Meilisearch task {TaskUid} at {Status}",
                        state.LastSeenScanId, state.DocumentId, uid, status);
                    state.LastError = message;
                    await stateRepository.SaveAsync(state, CancellationToken.None);
                }, ct);
                state.SyncStatus = FileIndexingStage.ConfirmedStatus(state.IndexingStage);
                if (state.SyncStatus == CrawlSyncStatus.Indexed)
                    state.LastIndexedAt = DateTimeOffset.UtcNow;
                state.LastError = null;
                break;
            }
            catch (IndexingTaskTerminalException ex)
            {
                state.SyncStatus = ex.Canceled ? CrawlSyncStatus.IndexingCanceled : CrawlSyncStatus.Failed;
                state.LastError = $"index_task_terminal: {ex.Message}";
                await SaveTerminalStateAsync(state, uid);
                throw;
            }
            catch (IndexingTaskOutcomeUnknownException ex)
            {
                state.LastError = ex.Message;
                await stateRepository.SaveAsync(state, CancellationToken.None);
                throw;
            }
            catch (Exception ex) when (ex is TimeoutException or HttpRequestException)
            {
                state.LastError = $"Outcome unknown. {ex.Message}";
                await stateRepository.SaveAsync(state, CancellationToken.None);
                if (attempt >= 2)
                    throw new IndexingTaskOutcomeUnknownException($"index_task_unreachable: Meilisearch task {uid} remains unresolved.", ex);
                logger.LogDebug("Retrying observation of Meilisearch task {TaskUid}, attempt {Retry}", uid, attempt + 1);
                await Task.Delay(TimeSpan.FromMilliseconds((250 << attempt) + Random.Shared.Next(125)), ct);
            }
        }
        await SaveTerminalStateAsync(state, uid);
    }

    private async Task SaveTerminalStateAsync(FileState state, int uid)
    {
        state.PendingMeilisearchTaskUid = null;
        try { await stateRepository.SaveAsync(state, CancellationToken.None); }
        catch
        {
            state.PendingMeilisearchTaskUid = uid;
            state.SyncStatus = CrawlSyncStatus.IndexingPending;
            throw;
        }
    }

    private async Task PersistOutcomeAsync(
        FileState? existing,
        DiscoveredFile file,
        Guid crawlerId,
        string documentId,
        Guid scanId,
        string? error,
        CancellationToken cancellationToken,
        CrawlSyncStatus status = CrawlSyncStatus.Failed)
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
        state.SyncStatus = status;
        state.PendingMeilisearchTaskUid = null;
        state.LastError = error;
        try { await stateRepository.SaveAsync(state, cancellationToken); } catch (Exception ex) { logger.LogError(ex, "Could not persist failure state for {Path}", file.CanonicalPath); }
    }
}
