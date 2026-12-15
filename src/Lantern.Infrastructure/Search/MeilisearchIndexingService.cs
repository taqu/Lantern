using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using Lantern.Core.Search;
using Meilisearch;
using Meilisearch.QueryParameters;
using Microsoft.Extensions.Logging;

namespace Lantern.Infrastructure.Search;

public sealed class MeilisearchIndexingService : IDocumentIndexingService
{
    private readonly IMeilisearchClientFactory _clientFactory;
    private MeilisearchClient? _client;
    private readonly MeilisearchOptions _options;
    private readonly ILogger<MeilisearchIndexingService> _logger;
    private readonly string? _chunkIndex;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _initialized;

    public MeilisearchIndexingService(IMeilisearchClientFactory clientFactory, MeilisearchOptions options, ILogger<MeilisearchIndexingService> logger,
        HybridSearchOptions? hybridOptions = null)
    {
        if (string.IsNullOrWhiteSpace(options.IndexName) || options.MaxDocumentsPerBatch <= 0 ||
            options.MaxPayloadBytesPerBatch < 2 || options.TaskTimeoutSeconds <= 0 ||
            options.CrawlTaskNoProgressTimeoutSeconds <= 0)
        {
            throw new ArgumentException("Invalid Meilisearch indexing options.", nameof(options));
        }
        _clientFactory = clientFactory;
        _options = options;
        _logger = logger;
        _chunkIndex = hybridOptions?.ChunkIndexName;
    }

    public async Task WaitAsync(int taskUid, string operation, CancellationToken cancellationToken = default)
    {
        if (_client == null) _client = _clientFactory.GetIndexingClient();
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(_options.TaskTimeoutSeconds));
        TaskResource result;
        try
        {
            result = await _client.WaitForTaskAsync(taskUid, timeoutMs: _options.TaskTimeoutSeconds * 1000d,
                intervalMs: Math.Max(100, _options.TaskPollIntervalMilliseconds), cancellationToken: deadline.Token);
        }
        catch (MeilisearchApiError ex) when (ex.Code is "missing_authorization_header" or "invalid_api_key") { throw new MeilisearchAuthenticationException(ex); }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"Meilisearch {operation}, task {taskUid}: the {_options.TaskTimeoutSeconds}-second observation window expired.", ex);
        }
        catch (MeilisearchTimeoutError ex) { throw new TimeoutException($"Meilisearch {operation}, task {taskUid} timed out.", ex); }
        if (result.Status != TaskInfoStatus.Succeeded)
            throw new InvalidOperationException($"Meilisearch {operation}, task {taskUid}: {result.Status}; {System.Text.Json.JsonSerializer.Serialize(result.Error)}");
    }

    public async Task<bool> VerifyCrawlParentAsync(SearchDocument expected, CancellationToken cancellationToken)
    {
        try
        {
            var index = _clientFactory.GetIndexingClient().Index(_options.IndexName);
            var actual = await index.GetDocumentAsync<SearchDocument>(expected.Id, cancellationToken: cancellationToken);
            return actual.Title == expected.Title && actual.Content == expected.Content &&
                actual.ModifiedAt == expected.ModifiedAt && actual.Size == expected.Size &&
                actual.Extension == expected.Extension && actual.MimeType == expected.MimeType &&
                actual.CategoryIds.SequenceEqual(expected.CategoryIds) && actual.SectionTitles.SequenceEqual(expected.SectionTitles);
        }
        catch (MeilisearchApiError ex) when (ex.Code is "document_not_found" or "index_not_found")
        {
            return false;
        }
    }

    public async Task WaitForCrawlTaskAsync(int taskUid, string operation, bool? passageTask,
        Func<string, Task> observeStatus, CancellationToken cancellationToken)
    {
        MeilisearchClient client = _clientFactory.GetIndexingClient();
        string? expectedIndex = passageTask switch { true => _chunkIndex, false => _options.IndexName, _ => null };
        TimeSpan noProgress = TimeSpan.FromSeconds(_options.CrawlTaskNoProgressTimeoutSeconds);
        TimeSpan pollInterval = TimeSpan.FromMilliseconds(Math.Max(100, _options.TaskPollIntervalMilliseconds));
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(noProgress);
        string? lastStatus = null;
        int? previousFinishedUid = null;
        string? previousBatchProgress = null;
        long lastQueueCheck = 0;
        int consecutiveErrors = 0;
        int totalRetries = 0;
        try
        {
            while (true)
            {
                TimeSpan delay = pollInterval;
                try
                {
                    TaskResource result = await client.GetTaskAsync(taskUid, deadline.Token);
                    if (expectedIndex != null && result.IndexUid != expectedIndex)
                        throw new IndexingTaskOutcomeUnknownException(
                            $"index_task_mismatch: Meilisearch task {taskUid} belongs to a different index.");
                    if (result.Status == TaskInfoStatus.Succeeded)
                    {
                        _logger.LogDebug("Meilisearch task {TaskUid} {Status}. Enqueued at {EnqueuedAt}, started at {StartedAt}, finished at {FinishedAt}, queue duration {RemoteQueueTime}, execution {RemoteExecutionTime}, observation retries {Retries}",
                            taskUid, result.Status, result.EnqueuedAt, result.StartedAt, result.FinishedAt,
                            result.StartedAt - result.EnqueuedAt, result.Duration, totalRetries);
                        return;
                    }
                    if (result.Status is TaskInfoStatus.Failed or TaskInfoStatus.Canceled)
                        throw new IndexingTaskTerminalException(
                            $"Meilisearch {operation}, task {taskUid}: {result.Status}. {DescribeCrawlTaskError(result)}",
                            result.Status == TaskInfoStatus.Canceled);

                    string status = result.Status.ToString();
                    if (status != lastStatus)
                    {
                        lastStatus = status;
                        deadline.CancelAfter(noProgress);
                        await observeStatus(status);
                    }
                    if (Stopwatch.GetElapsedTime(lastQueueCheck) >= TimeSpan.FromSeconds(Math.Min(5, noProgress.TotalSeconds / 4)))
                    {
                        lastQueueCheck = Stopwatch.GetTimestamp();
                        string? batchProgress = await ReadActiveBatchProgressAsync(deadline.Token);
                        if (batchProgress is not null && batchProgress != previousBatchProgress)
                        {
                            previousBatchProgress = batchProgress;
                            deadline.CancelAfter(noProgress);
                            _logger.LogDebug("Observed Meilisearch batch progress while waiting for task {TaskUid}: {BatchProgress}",
                                taskUid, batchProgress);
                        }
                        if (result.Status == TaskInfoStatus.Enqueued)
                        {
                            var finished = await client.GetTasksAsync(new TasksQuery
                            {
                                From = taskUid,
                                Limit = 1,
                                Statuses = [TaskInfoStatus.Succeeded, TaskInfoStatus.Failed, TaskInfoStatus.Canceled]
                            }, deadline.Token);
                            TaskResource? latest = finished.Results.FirstOrDefault();
                            if (latest is not null && (previousFinishedUid is null || latest.Uid > previousFinishedUid))
                            {
                                if (previousFinishedUid is not null || latest.FinishedAt >= result.EnqueuedAt)
                                    deadline.CancelAfter(noProgress);
                                previousFinishedUid = latest.Uid;
                            }
                        }
                    }
                    if (consecutiveErrors != 0)
                        await observeStatus(status);
                    consecutiveErrors = 0;
                }
                catch (Exception ex) when (!deadline.IsCancellationRequested && IsTransientObservationError(ex))
                {
                    consecutiveErrors = Math.Min(consecutiveErrors + 1, 10);
                    totalRetries++;
                    string reason = ex is MeilisearchApiError api ? api.Code : ex.GetType().Name;
                    await observeStatus($"temporarily unknown ({reason})");
                    double maximumDelay = Math.Min(15_000, pollInterval.TotalMilliseconds * (1 << consecutiveErrors));
                    delay = TimeSpan.FromMilliseconds(maximumDelay * (0.5 + Random.Shared.NextDouble() / 2));
                    if (ex is MeilisearchPollingException { RetryAfter: { } retryAfter } && retryAfter > delay)
                        delay = retryAfter > noProgress ? noProgress : retryAfter;
                    _logger.LogDebug("Retrying observation of Meilisearch task {TaskUid} after {Reason} in {DelayMs} ms",
                        taskUid, reason, delay.TotalMilliseconds);
                }
                await Task.Delay(delay, deadline.Token);
            }
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new IndexingTaskOutcomeUnknownException(
                $"index_task_no_progress: Meilisearch {operation}, task {taskUid}, last status {lastStatus ?? "unknown"}. " +
                $"No observable progress for {noProgress.TotalSeconds} seconds. Check active batches and the embedding service.", ex);
        }
        catch (Exception ex) when (ex is MeilisearchTimeoutError or HttpRequestException or MeilisearchApiError or IOException or System.Text.Json.JsonException)
        {
            string reason = ex is MeilisearchApiError api ? api.Code : ex.GetType().Name;
            throw new IndexingTaskOutcomeUnknownException($"index_task_unreachable: Meilisearch {operation}, task {taskUid}: outcome unknown ({reason}).", ex);
        }
    }

    private async Task<string?> ReadActiveBatchProgressAsync(CancellationToken ct)
    {
        if (_clientFactory.GetIndexingHttpClient() is not { } http) return null;
        using HttpResponseMessage response = await http.GetAsync("batches?statuses=processing&limit=1", ct);
        if (response.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Forbidden)
            return null;
        response.EnsureSuccessStatusCode();
        JsonElement page = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        if (!page.TryGetProperty("results", out var results) || results.GetArrayLength() == 0) return null;
        JsonElement batch = results[0];
        // Step counters and names encode progress. Other fields can change just because time passed.
        return batch.TryGetProperty("progress", out var progress) && progress.ValueKind == JsonValueKind.Object &&
            progress.TryGetProperty("steps", out var steps)
            ? $"{batch.GetProperty("uid")} {steps.GetRawText()}"
            : batch.GetProperty("uid").GetRawText();
    }

    private static bool IsTransientObservationError(Exception error) => error switch
    {
        OperationCanceledException or MeilisearchTimeoutError or IOException => true,
        HttpRequestException http => http.StatusCode is null || (int)http.StatusCode is 408 or 429 or >= 500,
        MeilisearchApiError api => api.Code is "task_not_found" or "too_many_requests" or "internal" or "service_unavailable",
        _ => false
    };

    internal static string DescribeCrawlTaskError(TaskResource task)
    {
        string? code = task.Error?.GetValueOrDefault("code")?.ToString();
        if (code is not { Length: > 0 and <= 100 } ||
            code.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '_'))
            return "Check this task in Meilisearch for details.";
        return code == "vector_embedding_error"
            ? $"{code}. Check the index embedder configuration and embedding service logs."
            : $"{code}. Check this task in Meilisearch for details.";
    }

    private async Task EnsureCompatiblePrimaryKeyAsync(Meilisearch.Index index, string name, CancellationToken ct)
    {
        if (index.PrimaryKey == "id") return;
        if (!string.IsNullOrEmpty(index.PrimaryKey))
            throw new InvalidOperationException($"Index '{name}' exists with incompatible primary key '{index.PrimaryKey}'.");

        // Primary key is unset in the metadata DTO. Re-fetch current metadata to confirm
        // the index still exists and get its latest state before attempting any writes.
        Meilisearch.Index current;
        try
        {
            current = await _client!.GetIndexAsync(name, ct);
        }
        catch (MeilisearchApiError ex) when (ex.Code is "missing_authorization_header" or "invalid_api_key")
        {
            throw new MeilisearchAuthenticationException(ex);
        }
        catch (MeilisearchApiError ex) when (ex.Code == "index_not_found")
        {
            throw new InvalidOperationException(
                $"Index '{name}' disappeared between creation and primary-key assignment. " +
                $"Meilisearch error code: {ex.Code}", ex);
        }

        if (current.PrimaryKey == "id") return;
        if (!string.IsNullOrEmpty(current.PrimaryKey))
            throw new InvalidOperationException(
                $"Index '{name}' primary key was concurrently set to '{current.PrimaryKey}'; expected 'id'.");

        // Index exists with no primary key set. Check whether it is safe to assign one.
        // Use _client!.Index() for a live SDK-managed reference, not the deserialized DTO.
        IndexStats stats;
        try
        {
            stats = await _client!.Index(name).GetStatsAsync();
        }
        catch (MeilisearchApiError ex) when (ex.Code is "missing_authorization_header" or "invalid_api_key")
        {
            throw new MeilisearchAuthenticationException(ex);
        }
        catch (MeilisearchApiError ex) when (ex.Code == "index_not_found")
        {
            throw new InvalidOperationException(
                $"Index '{name}' was confirmed to exist but returned index_not_found when fetching stats. " +
                $"Unexpected Meilisearch state. Code: {ex.Code}", ex);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new InvalidOperationException(
                $"Index '{name}' has no primary key set but fetching its statistics failed. " +
                "Cannot safely assign primary key 'id' without knowing whether the index contains documents. " +
                $"Underlying error ({ex.GetType().Name}): {ex.Message}", ex);
        }

        if (stats.NumberOfDocuments > 0)
            throw new InvalidOperationException(
                $"Index '{name}' has an unset primary key and contains {stats.NumberOfDocuments} document(s). " +
                "Cannot safely assign primary key 'id'. Set the primary key manually in Meilisearch before crawling.");

        TaskInfo setPkTask = await _client!.UpdateIndexAsync(name, "id", ct);
        TaskResource setPkResult = await WaitForTaskRawAsync(setPkTask.TaskUid, "set primary key", ct);
        if (setPkResult.Status != TaskInfoStatus.Succeeded)
            throw new InvalidOperationException(
                $"Index '{name}': failed to set primary key: task {setPkTask.TaskUid} {setPkResult.Status}; {System.Text.Json.JsonSerializer.Serialize(setPkResult.Error)}");
        _logger.LogInformation("Assigned primary key 'id' on index '{Name}' that had no primary key set", name);
    }

    // Maximum seconds to wait for the one-time embedder reset on the parent index.
    // Meilisearch must delete vector data for all existing documents, which can be slow
    // on large indexes. This only runs once per index lifetime (when a stale embedder is found).
    private const int EmbedderResetTimeoutSeconds = 300;

    internal static readonly string[] SearchableAttributes = ["title", "fileName", "sectionTitles", "content"];
    private static readonly HashSet<string> _desiredFilterableAttributeNames = new(StringComparer.Ordinal) { "sourceId", "sourceType", "extension", "mimeType", "categoryIds" };
    private static readonly HashSet<string> _desiredSortableAttributeNames = new(StringComparer.Ordinal) { "modifiedAt", "indexedAt", "size" };

    private async Task<bool> IsSettingsAlreadyAppliedAsync(Meilisearch.Index index, string name, CancellationToken ct)
    {
        try
        {
            Settings current = await index.GetSettingsAsync(ct);
            if (!SearchableAttributes.SequenceEqual(current.SearchableAttributes ?? [], StringComparer.Ordinal))
                return false;
            HashSet<string> currentFilterable = new(
                (current.FilterableAttributes ?? []).Select(f => f.Attribute ?? ""),
                StringComparer.Ordinal);
            if (!currentFilterable.SetEquals(_desiredFilterableAttributeNames))
                return false;
            HashSet<string> currentSortable = new(current.SortableAttributes ?? [], StringComparer.Ordinal);
            if (!currentSortable.SetEquals(_desiredSortableAttributeNames))
                return false;
            string[] displayed = (current.DisplayedAttributes ?? []).ToArray();
            if (displayed.Length != 1 || displayed[0] != "*")
                return false;
            return true;
        }
        catch (MeilisearchApiError ex) when (ex.Code is "missing_authorization_header" or "invalid_api_key")
        {
            throw new MeilisearchAuthenticationException(ex);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Could not read current settings on parent index '{Name}'; will re-apply", name);
            return false;
        }
    }

    private async Task ConfigureAsync(string name, CancellationToken ct)
    {
        if (null == _client)
        {
            _client = _clientFactory.GetIndexingClient();
            if (null == _client)
            {
                throw new Exception("cannot get indexing client");
            }
        }
        Meilisearch.Index index = await EnsureIndexCreatedAsync(name, ct);
        await EnsureCompatiblePrimaryKeyAsync(index, name, ct);
        if (await IsSettingsAlreadyAppliedAsync(index, name, ct))
        {
            _logger.LogInformation("Parent index '{Name}' settings are already up to date; skipping UpdateSettingsAsync", name);
        }
        else
        {
            TaskInfo task = await index.UpdateSettingsAsync(new Settings
            {
                SearchableAttributes = SearchableAttributes,
                FilterableAttributes = new FilterableAttribute[] { "sourceId", "sourceType", "extension", "mimeType", "categoryIds" },
                SortableAttributes = new[] { "modifiedAt", "indexedAt", "size" },
                DisplayedAttributes = new[] { "*" }
            }, ct);
            await WaitAsync(task.TaskUid, "configure index", ct);
            _logger.LogInformation("Parent index '{Name}' settings updated (task {TaskUid})", name, task.TaskUid);
        }
        await EnsureNoEmbeddersAsync(name, ct);
    }

    // The parent document index is keyword-only; hybrid search embeddings belong on the chunk index.
    // If a stale embedder was accidentally configured here, remove it so document upserts do not
    // trigger embedding inference and cause task timeouts.
    private async Task EnsureNoEmbeddersAsync(string name, CancellationToken ct)
    {
        Dictionary<string, Embedder>? embedders;
        try
        {
            embedders = await _client!.Index(name).GetEmbeddersAsync(ct);
        }
        catch (MeilisearchApiError ex) when (ex.Code is "missing_authorization_header" or "invalid_api_key")
        {
            throw new MeilisearchAuthenticationException(ex);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Could not check embedders on parent index '{Name}'; skipping reset", name);
            return;
        }

        if (embedders == null || embedders.Count == 0) return;

        _logger.LogWarning(
            "Parent index '{Name}' has {Count} embedder(s) configured ({Names}); removing them. " +
            "Embeddings belong on the chunk index only. This reset may take several minutes on large indexes.",
            name, embedders.Count, string.Join(", ", embedders.Keys));

        TaskInfo resetTask;
        try
        {
            resetTask = await _client!.Index(name).ResetEmbeddersAsync(ct);
        }
        catch (MeilisearchApiError ex) when (ex.Code is "missing_authorization_header" or "invalid_api_key")
        {
            throw new MeilisearchAuthenticationException(ex);
        }

        _logger.LogInformation("Submitted embedder reset task {TaskUid} on parent index '{Name}'; waiting up to {Seconds}s",
            resetTask.TaskUid, name, EmbedderResetTimeoutSeconds);

        TaskResource result = await WaitForTaskRawAsync(resetTask.TaskUid, "reset parent embedders",
            EmbedderResetTimeoutSeconds, ct);
        if (result.Status != TaskInfoStatus.Succeeded)
            throw new InvalidOperationException(
                $"Parent index '{name}': embedder reset task {resetTask.TaskUid} {result.Status}; " +
                $"{System.Text.Json.JsonSerializer.Serialize(result.Error)}");

        _logger.LogInformation("Embedder(s) removed from parent index '{Name}'; index is now keyword-only", name);
    }

    private async Task<Meilisearch.Index> EnsureIndexCreatedAsync(string name, CancellationToken ct)
    {
        // Check existence first to avoid unnecessary creation attempts
        try
        {
            return await _client!.GetIndexAsync(name, ct);
        }
        catch (MeilisearchApiError ex) when (ex.Code is "missing_authorization_header" or "invalid_api_key")
        {
            throw new MeilisearchAuthenticationException(ex);
        }
        catch (MeilisearchApiError ex) when (ex.Code == "index_not_found")
        {
            // Fall through to create
            _ = ex;
        }

        TaskInfo createTask = await _client!.CreateIndexAsync(name, "id", ct);
        TaskResource createResult = await WaitForTaskRawAsync(createTask.TaskUid, "create index", ct);

        if (createResult.Status == TaskInfoStatus.Succeeded)
        {
            Meilisearch.Index created = await _client.GetIndexAsync(name, ct);
            if (string.IsNullOrEmpty(created.PrimaryKey))
                _logger.LogWarning(
                    "Index '{Name}' was created with primaryKey='id' but GetIndexAsync returned null PrimaryKey. " +
                    "EnsureCompatiblePrimaryKeyAsync will attempt to recover.", name);
            return created;
        }

        // Concurrent startup may have already created the index — treat this as benign
        if (createResult.Error != null && createResult.Error.TryGetValue("code", out string? code) && code == "index_already_exists")
        {
            _logger.LogInformation("Index '{Name}' was already created concurrently; verifying compatibility", name);
            Meilisearch.Index existing;
            try
            {
                existing = await _client.GetIndexAsync(name, ct);
            }
            catch (MeilisearchApiError ex) when (ex.Code is "missing_authorization_header" or "invalid_api_key")
            {
                throw new MeilisearchAuthenticationException(ex);
            }
            await EnsureCompatiblePrimaryKeyAsync(existing, name, ct);
            return existing;
        }

        throw new InvalidOperationException(
            $"Meilisearch create index task {createTask.TaskUid}: {createResult.Status}; {System.Text.Json.JsonSerializer.Serialize(createResult.Error)}");
    }

    private Task<TaskResource> WaitForTaskRawAsync(int taskUid, string operation, CancellationToken cancellationToken)
        => WaitForTaskRawAsync(taskUid, operation, _options.TaskTimeoutSeconds, cancellationToken);

    private async Task<TaskResource> WaitForTaskRawAsync(int taskUid, string operation, int timeoutSeconds, CancellationToken cancellationToken)
    {
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        try
        {
            return await _client!.WaitForTaskAsync(taskUid, timeoutMs: timeoutSeconds * 1000d,
                intervalMs: 100, cancellationToken: deadline.Token);
        }
        catch (MeilisearchApiError ex) when (ex.Code is "missing_authorization_header" or "invalid_api_key")
        {
            throw new MeilisearchAuthenticationException(ex);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"Meilisearch {operation}, task {taskUid} did not finish within {timeoutSeconds} seconds.", ex);
        }
        catch (MeilisearchTimeoutError ex)
        {
            throw new TimeoutException($"Meilisearch {operation}, task {taskUid} timed out.", ex);
        }
    }

    private async Task InitializeAsync(CancellationToken ct)
    {
        if (_initialized) return;
        await ConfigureAsync(_options.IndexName, ct);
        _initialized = true;
    }

    public async Task EnsureIndexAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try { await InitializeAsync(cancellationToken); } finally { _gate.Release(); }
    }

    public async Task UpsertAsync(SearchDocument document, CancellationToken cancellationToken = default)
    {
        // The batch payload cap groups documents. A single extracted document may exceed it.
        int taskUid = await SubmitUpsertAsync(document, cancellationToken);
        await WaitAsync(taskUid, "upsert document", cancellationToken);
    }

    public async Task<int> SubmitUpsertAsync(SearchDocument document, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await InitializeAsync(cancellationToken);
            SearchDocument normalized = DocumentNormalizer.Normalize(document);
            try
            {
                TaskInfo task = await _client!.Index(_options.IndexName).AddDocumentsAsync(new[] { normalized }, "id", cancellationToken);
                _logger.LogInformation("Submitted parent document upsert task {TaskUid} for {DocumentId}", task.TaskUid, normalized.Id);
                return task.TaskUid;
            }
            catch (MeilisearchApiError ex) when (ex.Code is "missing_authorization_header" or "invalid_api_key")
            {
                throw new MeilisearchAuthenticationException(ex);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task PopulateAsync(string name, IEnumerable<SearchDocument> documents, CancellationToken ct)
    {
        if (null == _client)
        {
            return;
        }
        foreach (IReadOnlyList<SearchDocument> batch in DocumentBatcher.Split(documents.Select(DocumentNormalizer.Normalize), _options.MaxDocumentsPerBatch, _options.MaxPayloadBytesPerBatch))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                TaskInfo task = await _client!.Index(name).AddDocumentsAsync(batch, "id", ct);
                await WaitAsync(task.TaskUid, "upsert documents", ct);
            }
            catch (MeilisearchApiError ex) when (ex.Code is "missing_authorization_header" or "invalid_api_key") { throw new MeilisearchAuthenticationException(ex); }
        }
    }

    public async Task UpsertBatchAsync(IEnumerable<SearchDocument> documents, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(documents);
        await _gate.WaitAsync(cancellationToken);
        try { await InitializeAsync(cancellationToken); await PopulateAsync(_options.IndexName, documents, cancellationToken); } finally { _gate.Release(); }
    }

    public Task DeleteAsync(string documentId, CancellationToken cancellationToken = default) => DeleteBatchAsync(new[] { documentId }, cancellationToken);

    public async Task DeleteAsync(string documentId, Func<int, Task> observe, CancellationToken cancellationToken)
    {
        await EnsureIndexAsync(cancellationToken);
        TaskInfo task = await _client!.Index(_options.IndexName).DeleteOneDocumentAsync(documentId, cancellationToken);
        await observe(task.TaskUid);
    }

    public async Task DeleteBatchAsync(IEnumerable<string> documentIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(documentIds);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await InitializeAsync(cancellationToken);
            IEnumerable<string> ids = documentIds.Select(id => { ArgumentException.ThrowIfNullOrWhiteSpace(id); return id; });
            foreach (IReadOnlyList<string> batch in DocumentBatcher.Split(ids, _options.MaxDocumentsPerBatch, _options.MaxPayloadBytesPerBatch))
            {
                TaskInfo task = await _client!.Index(_options.IndexName).DeleteDocumentsAsync(batch, cancellationToken);
                await WaitAsync(task.TaskUid, "delete documents", cancellationToken);
            }
        }
        finally { _gate.Release(); }
    }

    public async Task RebuildAsync(IEnumerable<SearchDocument> documents, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(documents);
        await _gate.WaitAsync(cancellationToken);
        string temporary = $"{_options.IndexName}-rebuild-{Guid.NewGuid():N}";
        bool promotionSubmitted = false;
        bool promotionConfirmed = false;
        try
        {
            await ConfigureAsync(temporary, cancellationToken);
            await PopulateAsync(temporary, documents, cancellationToken);
            await InitializeAsync(cancellationToken);
            // Once submitted, a timeout/cancellation leaves promotion outcome uncertain.
            // Retain the temporary index in that case; it may hold the old active data.
            cancellationToken.ThrowIfCancellationRequested();
            promotionSubmitted = true;
            TaskInfo swap = await _client!.SwapIndexesAsync(new List<IndexSwap> { new(_options.IndexName, temporary) }, cancellationToken);
            await WaitAsync(swap.TaskUid, "promote rebuilt index", cancellationToken);
            promotionConfirmed = true;
        }
        finally
        {
            try
            {
                if (!promotionSubmitted || promotionConfirmed)
                {
                    TaskInfo cleanup = await _client!.DeleteIndexAsync(temporary, CancellationToken.None);
                    await WaitAsync(cleanup.TaskUid, "remove temporary index", CancellationToken.None);
                }
                else _logger.LogWarning("Rebuild promotion outcome uncertain; retained index {Index} for inspection", temporary);
            }
            catch (Exception ex) { _logger.LogWarning(ex, "Could not clean up rebuild index {Index}", temporary); }
            finally { _gate.Release(); }
        }
    }
}
