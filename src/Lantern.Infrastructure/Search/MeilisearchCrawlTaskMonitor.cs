using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Lantern.Core.Search;
using Meilisearch;
using Meilisearch.QueryParameters;
using Microsoft.Extensions.Logging;

namespace Lantern.Infrastructure.Search;

internal sealed class MeilisearchCrawlTaskMonitor(
    IMeilisearchClientFactory factory, MeilisearchOptions options, ILogger logger, string? chunkIndex)
{
    private readonly TimeSpan _pollInterval = TimeSpan.FromMilliseconds(Math.Max(100, options.TaskPollIntervalMilliseconds));
    private readonly TimeSpan _stallWindow = TimeSpan.FromSeconds(options.CrawlTaskNoProgressTimeoutSeconds);
    private readonly TimeSpan _unknownWindow = TimeSpan.FromSeconds(options.CrawlTaskUnobservableTimeoutSeconds);
    private readonly TimeSpan _outageWindow = TimeSpan.FromSeconds(options.CrawlTaskOutageTimeoutSeconds);
    private readonly object _gate = new();
    private readonly Dictionary<int, int> _outstanding = [];
    private Task<Snapshot>? _poll;
    private long _lastPoll;
    private Scheduler? _scheduler;
    private long _lastSchedulerPoll;

    public async Task WaitAsync(int uid, string operation, bool? passageTask, Func<string, Task> observeStatus, CancellationToken ct)
    {
        string? expectedIndex = passageTask switch { true => chunkIndex, false => options.IndexName, _ => null };
        lock (_gate)
        {
            if (_outstanding.Count == 0 && _poll?.IsCompleted == true)
                _poll = null;
            _outstanding[uid] = _outstanding.GetValueOrDefault(uid) + 1;
        }

        TaskResource? task = null;
        Batch? batch = null;
        int? queueHead = null;
        int? queueDepth = null;
        string? lastStatus = null;
        string? lastProgress = null;
        long lastProgressTick = Stopwatch.GetTimestamp();
        DateTimeOffset? lastProgressAt = null;
        long? outageStarted = null;

        string Describe(string category, string reason, string cancellation = "none")
        {
            DateTime now = DateTime.UtcNow;
            var queued = task is not null ? (task.StartedAt ?? now) - task.EnqueuedAt : (TimeSpan?)null;
            var active = task?.StartedAt is { } started ? now - started : (TimeSpan?)null;
            string preceding = queueHead is int head ? $"at least one (oldest UID {head})" : "unavailable";
            return $"Meilisearch {operation}, task {uid}, batch {batch?.Uid.ToString() ?? "unavailable"}, " +
                $"status {task?.Status.ToString() ?? "unknown"}, queue duration {queued?.ToString("c") ?? "unavailable"}, " +
                $"active duration {active?.ToString("c") ?? "unavailable"}, last observed progress {lastProgressAt?.ToString("O") ?? "unavailable"}, " +
                $"batch steps {batch?.Steps ?? "unavailable"}, preceding pending tasks {preceding}, " +
                $"visible scheduler queue depth {queueDepth?.ToString() ?? "unavailable"}, " +
                $"embedding request state unavailable, category {category}, cancellation source {cancellation}. {reason}";
        }

        try
        {
            while (true)
            {
                TimeSpan delay = _pollInterval;
                string status;
                try
                {
                    Snapshot snapshot = await GetSnapshot().WaitAsync(ct);
                    if (!snapshot.Uids.Contains(uid))
                    {
                        await Task.Delay(delay, ct);
                        continue;
                    }
                    if (!snapshot.Tasks.TryGetValue(uid, out TaskResource? observed))
                        throw new HttpRequestException("Meilisearch did not return the requested task.");

                    task = observed;
                    if (expectedIndex is not null && task.IndexUid != expectedIndex)
                        throw new IndexingTaskOutcomeUnknownException(
                            $"index_task_mismatch: Meilisearch task {uid} belongs to a different index.");
                    if (task.Status == TaskInfoStatus.Succeeded)
                    {
                        logger.LogDebug("Meilisearch task {TaskUid} succeeded. Queue duration {QueueTime}, execution {ExecutionTime}",
                            uid, task.StartedAt - task.EnqueuedAt, task.Duration);
                        return;
                    }
                    if (task.Status is TaskInfoStatus.Failed or TaskInfoStatus.Canceled)
                        throw new IndexingTaskTerminalException(
                            $"Meilisearch {operation}, task {uid}: {task.Status}. {MeilisearchIndexingService.DescribeCrawlTaskError(task)}",
                            task.Status == TaskInfoStatus.Canceled);

                    outageStarted = null;
                    Scheduler? scheduler = snapshot.Scheduler;
                    PendingTask? head = scheduler?.Head;
                    queueDepth = scheduler?.QueueDepth;
                    queueHead = task.Status == TaskInfoStatus.Enqueued && head?.Uid < uid ? head.Uid : null;
                    // v1.57 publishes one active batch. Its member tasks share its start time.
                    DateTime? relevantStart = task.Status == TaskInfoStatus.Processing ? task.StartedAt :
                        queueHead is not null ? head!.StartedAt : null;
                    batch = scheduler?.Batch is { } candidate && relevantStart == candidate.StartedAt ? candidate : null;
                    bool idleQueue = task.Status == TaskInfoStatus.Enqueued && scheduler is { Available: true, Batch: null }
                        && head is { StartedAt: null } && head.Uid <= uid;
                    bool observable = idleQueue || batch is { Steps: not null, Embedding: false };
                    string progress = $"{task.Status}/{queueHead}/{batch?.Uid}/{batch?.Steps}";
                    if (progress != lastProgress)
                    {
                        lastProgress = progress;
                        lastProgressTick = Stopwatch.GetTimestamp();
                        lastProgressAt = DateTimeOffset.UtcNow;
                        logger.LogDebug("{IndexingObservation}", Describe("progress", "Scheduler observation changed."));
                    }

                    TimeSpan window = observable ? _stallWindow : _unknownWindow;
                    if (Stopwatch.GetElapsedTime(lastProgressTick) >= window)
                    {
                        string category = observable ? "index_task_no_progress" : "index_task_progress_unknown";
                        string reason = idleQueue ? "The scheduler reports pending work and no visible active batch." :
                            observable ? "The relevant batch has reported the same stage and counters throughout the observation window." :
                            "The scheduler or active stage cannot show whether work is advancing. Check the task and embedding service logs.";
                        throw new IndexingTaskOutcomeUnknownException($"{category}: {Describe(category, reason)}");
                    }
                    status = task.Status.ToString();
                }
                catch (Exception ex) when (!ct.IsCancellationRequested && IsTransient(ex))
                {
                    outageStarted ??= Stopwatch.GetTimestamp();
                    string reason = ErrorName(ex);
                    if (Stopwatch.GetElapsedTime(outageStarted.Value) >= _outageWindow)
                        throw new IndexingTaskOutcomeUnknownException(
                            $"index_task_unreachable: {Describe("infrastructure outage", reason)}", ex);
                    status = $"temporarily unknown ({reason})";
                    delay = ex is MeilisearchPollingException { RetryAfter: { } retry } && retry > delay
                        ? TimeSpan.FromTicks(Math.Min(retry.Ticks, _outageWindow.Ticks))
                        : TimeSpan.FromMilliseconds(Math.Max(500, delay.TotalMilliseconds));
                }

                if (status != lastStatus)
                {
                    lastStatus = status;
                    await observeStatus(status);
                }
                await Task.Delay(delay, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            logger.LogDebug("{IndexingObservation}", Describe("observation interrupted", "The task UID remains recoverable.", "caller token"));
            throw;
        }
        catch (Exception ex) when (ex is MeilisearchApiError or MeilisearchCommunicationError or HttpRequestException or JsonException)
        {
            throw new IndexingTaskOutcomeUnknownException(
                $"index_task_unreachable: {Describe("task API error", ErrorName(ex))}", ex);
        }
        finally
        {
            lock (_gate)
            {
                if (--_outstanding[uid] == 0)
                    _outstanding.Remove(uid);
            }
        }
    }

    private Task<Snapshot> GetSnapshot()
    {
        lock (_gate)
        {
            if (_poll is null || (_poll.IsCompleted && Stopwatch.GetElapsedTime(_lastPoll) >= _pollInterval))
            {
                _lastPoll = Stopwatch.GetTimestamp();
                _poll = PollAsync(_outstanding.Keys.ToArray());
            }
            return _poll;
        }
    }

    private async Task<Snapshot> PollAsync(int[] uids)
    {
        // This poll is shared. Canceling a waiter must not cancel requests used by other crawls.
        using var request = new CancellationTokenSource(TimeSpan.FromSeconds(
            Math.Min(Math.Max(1, options.HttpRequestTimeoutSeconds), options.CrawlTaskOutageTimeoutSeconds)));
        MeilisearchClient client = factory.GetIndexingClient();
        Dictionary<int, TaskResource> tasks = [];
        foreach (int[] page in uids.Chunk(100))
        {
            var result = await client.GetTasksAsync(new TasksQuery { Uids = [.. page], Limit = page.Length }, request.Token);
            foreach (TaskResource task in result.Results)
                tasks[task.Uid] = task;
        }

        if (tasks.Values.Any(task => task.Status is TaskInfoStatus.Enqueued or TaskInfoStatus.Processing)
            && (_scheduler is null || Stopwatch.GetElapsedTime(_lastSchedulerPoll) >= TimeSpan.FromMilliseconds(500)))
        {
            _lastSchedulerPoll = Stopwatch.GetTimestamp();
            _scheduler = await ReadSchedulerAsync(request.Token);
        }
        return new(uids, tasks, _scheduler);
    }

    private async Task<Scheduler> ReadSchedulerAsync(CancellationToken ct)
    {
        if (factory.GetIndexingHttpClient() is not { } http)
            return new(false, null, null, null);

        // Meilisearch orders task UIDs newest first by default. The oldest pending task
        // lets queued observers distinguish preceding work from newer background activity.
        try
        {
            using HttpResponseMessage response = await http.GetAsync("batches?statuses=processing&limit=1", ct);
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden)
                return new(false, null, null, null);
            response.EnsureSuccessStatusCode();
            JsonElement page = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            Batch? batch = null;
            if (page.GetProperty("results").GetArrayLength() > 0)
            {
                JsonElement active = page.GetProperty("results")[0];
                string? steps = active.TryGetProperty("progress", out var progress) && progress.ValueKind == JsonValueKind.Object
                    && progress.TryGetProperty("steps", out var counters) && counters.GetArrayLength() > 0 ? counters.GetRawText() : null;
                batch = new(active.GetProperty("uid").GetInt32(), active.GetProperty("startedAt").GetDateTime(),
                    steps, steps?.Contains("embedding", StringComparison.OrdinalIgnoreCase) == true);
            }
            // Fetch the oldest pending item without downloading the full scheduler queue.
            JsonElement oldest = await http.GetFromJsonAsync<JsonElement>(
                "tasks?statuses=enqueued,processing&reverse=true&limit=1", ct);
            PendingTask? head = null;
            if (oldest.GetProperty("results").GetArrayLength() > 0)
            {
                JsonElement item = oldest.GetProperty("results")[0];
                DateTime? startedAt = item.GetProperty("startedAt").ValueKind == JsonValueKind.String
                    ? item.GetProperty("startedAt").GetDateTime() : null;
                head = new(item.GetProperty("uid").GetInt32(), startedAt);
            }
            return new(true, head, batch, oldest.GetProperty("total").GetInt32());
        }
        catch (Exception ex) when (IsTransient(ex) || ex is HttpRequestException or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            logger.LogDebug("Meilisearch scheduler telemetry is unavailable ({Reason}).", ErrorName(ex));
            return new(false, null, null, null);
        }
    }

    private static string ErrorName(Exception error) => error is MeilisearchApiError api ? api.Code : error.GetType().Name;

    private static bool IsTransient(Exception error) => error switch
    {
        MeilisearchCommunicationError { InnerException: { } inner } => IsTransient(inner),
        OperationCanceledException or MeilisearchTimeoutError or IOException => true,
        HttpRequestException http => http.StatusCode is null || (int)http.StatusCode is 408 or 429 or >= 500,
        MeilisearchApiError api => api.Code is "task_not_found" or "too_many_requests" or "internal" or "service_unavailable",
        _ => false
    };

    private sealed record Snapshot(int[] Uids, Dictionary<int, TaskResource> Tasks, Scheduler? Scheduler);
    private sealed record Scheduler(bool Available, PendingTask? Head, Batch? Batch, int? QueueDepth);
    private sealed record PendingTask(int Uid, DateTime? StartedAt);
    private sealed record Batch(int Uid, DateTime StartedAt, string? Steps, bool Embedding);
}
