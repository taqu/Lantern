using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;
using Lantern.Core.Crawling;
using Lantern.Core.Jobs;
using Lantern.Core.Search;
using Lantern.Crawling.Files;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Lantern.Crawling;

public sealed class FileCrawler(
    DirectoryEnumerator enumerator,
    FileSynchronizationService syncService,
    DeletionReconciler reconciler,
    IOptions<FileCrawlingOptions> options,
    ILogger<FileCrawler> logger) : IFileCrawler
{
    private readonly ConcurrentDictionary<Guid, byte> _activeCrawlers = new();

    public Task<FileCrawlResult> CrawlAsync(FileCrawlerConfiguration configuration, CancellationToken cancellationToken = default) =>
        CrawlAsync(configuration, cancellationToken, null);

    public async Task<FileCrawlResult> CrawlAsync(
        FileCrawlerConfiguration configuration,
        CancellationToken cancellationToken,
        Func<JobProgress, CancellationToken, Task>? reportProgress)
    {
        configuration.Validate();
        if (!_activeCrawlers.TryAdd(configuration.CrawlerId, 0))
            throw new InvalidOperationException("This file crawler already has an active execution.");
        try
        {
            return await RunAsync(configuration, cancellationToken, reportProgress);
        }
        finally
        {
            _activeCrawlers.TryRemove(configuration.CrawlerId, out _);
        }
    }

    private async Task<FileCrawlResult> RunAsync(FileCrawlerConfiguration configuration, CancellationToken cancellationToken,
        Func<JobProgress, CancellationToken, Task>? reportProgress)
    {
        Guid scanId = Guid.NewGuid();
        DateTimeOffset startedAt = DateTimeOffset.UtcNow;
        ConcurrentBag<string> errors = new ConcurrentBag<string>();

        int discovered = 0, unchanged = 0, indexed = 0, updated = 0, failed = 0, skipped = 0, canceled = 0;
        int active = 0, peakActive = 0, peakQueued = 0, deletedFiles = 0;
        bool unresolved = false;
        object counters = new();
        var readiness = new Lazy<Task>(() => syncService.WaitForReadinessAsync(cancellationToken));

        logger.LogInformation("Crawl {ScanId} starting for crawler {CrawlerId} at {RootPath}",
            scanId, configuration.CrawlerId, configuration.RootPath);

        // Normalize root path
        string canonicalRoot;
        try { canonicalRoot = DocumentIdentity.FilePath(configuration.RootPath); }
        catch (Exception ex)
        {
            logger.LogError(ex, "Invalid root path {RootPath}", configuration.RootPath);
            return BuildResult(configuration.CrawlerId, scanId, CrawlStatus.Failed,
                startedAt, 0, 0, 0, 0, 0, 0, 0, [ex.Message]);
        }

        // Check root accessibility
        if (!Directory.Exists(canonicalRoot))
        {
            string msg = $"Root path does not exist or is unavailable: {canonicalRoot}";
            logger.LogError("{Message}", msg);
            return BuildResult(configuration.CrawlerId, scanId, CrawlStatus.Failed,
                startedAt, 0, 0, 0, 0, 0, 0, 0, [msg]);
        }

        FileFilter filter = new FileFilter(configuration);
        EnumerationState enumState = new EnumerationState();

        BoundedChannelOptions channelOptions = new BoundedChannelOptions(options.Value.QueueCapacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleWriter = true,
            SingleReader = false
        };
        Channel<(DiscoveredFile File, long EnqueuedAt)> channel =
            Channel.CreateBounded<(DiscoveredFile, long)>(channelOptions);

        int Completed() => indexed + updated + unchanged + failed + skipped + canceled;
        JobProgress Snapshot()
        {
            lock (counters)
                return new JobProgress
                {
                    DiscoveredFiles = discovered, ProcessedFiles = indexed + updated, IndexedFiles = indexed,
                    UnchangedFiles = unchanged, FailedFiles = failed, SkippedFiles = skipped, CanceledFiles = canceled,
                    QueuedFiles = discovered - active - Completed(), ActiveFiles = active
                };
        }

        using CancellationTokenSource progressFinished = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        async Task ReportAsync()
        {
            if (reportProgress == null) return;
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
            try
            {
                while (await timer.WaitForNextTickAsync(progressFinished.Token))
                    await reportProgress(Snapshot(), progressFinished.Token);
            }
            catch (OperationCanceledException) when (progressFinished.IsCancellationRequested) { }
            catch (Exception ex) { logger.LogWarning(ex, "Could not record progress for crawl {ScanId}", scanId); }
        }
        Task reporting = ReportAsync();

        // Producer: stream files into channel
        Task producerTask = Task.Run(async () =>
        {
            try
            {
                await foreach (DiscoveredFile file in enumerator.EnumerateAsync(canonicalRoot, filter, enumState, cancellationToken))
                {
                    lock (counters)
                    {
                        discovered++;
                        peakQueued = Math.Max(peakQueued, discovered - active - Completed());
                    }
                    await channel.Writer.WriteAsync((file, Stopwatch.GetTimestamp()), cancellationToken);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
            catch (Exception ex)
            {
                enumState.RootFailure = ex;
                errors.Add($"Enumeration error: {ex.Message}");
                logger.LogError(ex, "Enumeration failed for {Root}", canonicalRoot);
            }
            finally
            {
                channel.Writer.Complete();
            }
        }, CancellationToken.None);

        // Consumers: process files with bounded concurrency
        Task[] workers = Enumerable.Range(0, configuration.MaxConcurrentFiles).Select(_ =>
            Task.Run(async () =>
            {
                await foreach (var (file, enqueuedAt) in channel.Reader.ReadAllAsync(CancellationToken.None))
                {
                    if (cancellationToken.IsCancellationRequested) break;
                    lock (counters)
                    {
                        active++;
                        peakActive = Math.Max(peakActive, active);
                    }
                    string documentId = DocumentIdentity.Generate("file", configuration.CrawlerId.ToString(), file.CanonicalPath);
                    FileSyncOutcome? outcome = null;
                    string? error = null;
                    try
                    {
                        logger.LogDebug("Crawl {ScanId} document {DocumentId} dequeued after {QueueMs} ms",
                            scanId, documentId, Stopwatch.GetElapsedTime(enqueuedAt).TotalMilliseconds);
                        (outcome, error) = await syncService.SyncAsync(
                            file, configuration.CrawlerId, scanId, cancellationToken,
                            configuration.IndexingJobId, () => readiness.Value);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
                    catch (Exception ex)
                    {
                        outcome = FileSyncOutcome.Failed;
                        error = $"document_processing_error: {ex.GetType().Name}";
                    }
                    lock (counters)
                    {
                        active--;
                        switch (outcome)
                        {
                            case FileSyncOutcome.Unchanged: unchanged++; break;
                            case FileSyncOutcome.Indexed: indexed++; break;
                            case FileSyncOutcome.Updated: updated++; break;
                            case FileSyncOutcome.Skipped: skipped++; break;
                            case FileSyncOutcome.Unresolved: unresolved = true; failed++; break;
                            case FileSyncOutcome.Failed: failed++; break;
                            case null: canceled++; break;
                        }
                    }
                    if (error != null && outcome != FileSyncOutcome.Skipped)
                        errors.Add($"{documentId}: {error}");
                    logger.LogDebug("Crawl {ScanId} document {DocumentId} finished with {Outcome}. {Reason}",
                        scanId, documentId, outcome?.ToString() ?? "Canceled", error);
                }
            })).ToArray();

        await producerTask;
        await Task.WhenAll(workers);
        await progressFinished.CancelAsync();
        await reporting;
        if (!cancellationToken.IsCancellationRequested && configuration.IndexingJobId is Guid jobId)
        {
            try
            {
                (IReadOnlyList<string> outstandingErrors, bool outstandingUnresolved) =
                    await syncService.ObserveRemainingJobTasksAsync(jobId, scanId, cancellationToken);
                unresolved |= outstandingUnresolved;
                foreach (string error in outstandingErrors) errors.Add(error);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        }

        bool wasCanceled = cancellationToken.IsCancellationRequested;
        if (wasCanceled)
        {
            canceled += discovered - Completed();
            logger.LogInformation("Crawl {ScanId} canceled", scanId);
            return Result(CrawlStatus.Canceled);
        }

        if (enumState.RootFailure != null)
        {
            logger.LogError("Crawl {ScanId} failed due to root enumeration failure", scanId);
            return Result(CrawlStatus.Failed);
        }

        foreach (string dirError in enumState.DirectoryErrors)
            errors.Add(dirError);

        if (enumState.Completed && enumState.DirectoryErrors.Count == 0 && !unresolved)
        {
            try
            {
                (deletedFiles, List<string> reconcileErrors, bool deletionUnresolved) = await reconciler.ReconcileAsync(
                    configuration.CrawlerId, scanId, configuration.IndexingJobId, cancellationToken);
                unresolved |= deletionUnresolved;
                foreach (string e in reconcileErrors) errors.Add(e);
                if (cancellationToken.IsCancellationRequested)
                    return Result(CrawlStatus.Canceled);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return Result(CrawlStatus.Canceled);
            }
        }

        CrawlStatus status = unresolved ? CrawlStatus.IndexingUnresolved
            : errors.IsEmpty ? CrawlStatus.Completed : CrawlStatus.CompletedWithErrors;
        return Result(status);

        FileCrawlResult Result(CrawlStatus finalStatus)
        {
            double elapsed = (DateTimeOffset.UtcNow - startedAt).TotalSeconds;
            logger.LogInformation(
                "Crawl {ScanId} {Status}. Discovered {Discovered}, completed {Completed}, indexed {Indexed}, updated {Updated}, unchanged {Unchanged}, skipped {Skipped}, failed {Failed}, canceled {Canceled}, deleted {Deleted}, elapsed {ElapsedSeconds}s, {DocumentsPerSecond} documents/s, peak queued {PeakQueued}, peak active {PeakActive}",
                scanId, finalStatus, discovered, Completed(), indexed, updated, unchanged, skipped, failed, canceled,
                deletedFiles, elapsed, Completed() / Math.Max(0.001, elapsed), peakQueued, peakActive);

            return BuildResult(configuration.CrawlerId, scanId, finalStatus,
                startedAt, discovered, indexed + updated, indexed, unchanged, skipped, failed, deletedFiles, [.. errors], canceled);
        }
    }

    private static FileCrawlResult BuildResult(
        Guid crawlerId, Guid scanId, CrawlStatus status, DateTimeOffset startedAt,
        int discovered, int processed, int newlyIndexed, int unchanged,
        int skipped, int failed, int deleted, IReadOnlyList<string> errors, int canceled = 0) =>
        new()
        {
            CrawlerId = crawlerId,
            ScanId = scanId,
            Status = status,
            DiscoveredFiles = discovered,
            ProcessedFiles = processed,
            IndexedFiles = newlyIndexed,
            UnchangedFiles = unchanged,
            SkippedFiles = skipped,
            FailedFiles = failed,
            CanceledFiles = canceled,
            DeletedFiles = deleted,
            StartedAt = startedAt,
            FinishedAt = DateTimeOffset.UtcNow,
            Errors = errors
        };
}
