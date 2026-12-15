using System.Collections.Concurrent;
using System.Text.Json;
using Meilisearch;
using Meilisearch.QueryParameters;

namespace Lantern.IntegrationTests;

internal sealed class MeilisearchTestSession : IAsyncDisposable
{
    private static readonly ConcurrentDictionary<Uri, Exception> UnusableEndpoints = new();
    private readonly ConcurrentQueue<(string IndexUid, int TaskUid)> _creations = new();
    private readonly HttpClient _http;
    private readonly HashSet<string> _generatedIndexes = new(StringComparer.Ordinal);
    private readonly bool _reconcilePendingTasks;
    private int _disposed;

    public MeilisearchTestSettings Settings { get; }
    public MeilisearchClient Client { get; }
    public HttpClient Http => _http;

    public MeilisearchTestSession() : this(MeilisearchTestSettings.Load(), new HttpClientHandler()) { }

    public MeilisearchTestSession(bool reconcilePendingTasks)
        : this(MeilisearchTestSettings.Load(), new HttpClientHandler(), reconcilePendingTasks) { }

    internal MeilisearchTestSession(MeilisearchTestSettings settings, HttpMessageHandler transport, bool reconcilePendingTasks = false)
    {
        if (UnusableEndpoints.TryGetValue(settings.Endpoint, out Exception? failure))
        {
            transport.Dispose();
            throw new InvalidOperationException(
                "Fixture cleanup failed on this isolated Meilisearch endpoint. Use a fresh instance before continuing the integration suite.", failure);
        }
        Settings = settings;
        _reconcilePendingTasks = reconcilePendingTasks;
        _http = new HttpClient(new MeilisearchMessageHandler(new IndexCreationHandler(transport, _creations)))
        {
            BaseAddress = settings.Endpoint,
            Timeout = TimeSpan.FromSeconds(settings.TimeoutSeconds)
        };
        Client = new MeilisearchClient(_http, settings.ApiKey);
    }

    public string NewIndexUid(string name)
    {
        string uid = $"{Settings.IndexPrefix}-{name}-{Guid.NewGuid():N}";
        lock (_generatedIndexes)
            _generatedIndexes.Add(uid);
        return uid;
    }

    public async Task WaitForSuccessAsync(TaskInfo task, CancellationToken cancellationToken = default)
    {
        TaskResource result = await WaitAsync(task.TaskUid, cancellationToken);
        AssertSucceeded(task.TaskUid, result);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        List<Exception> errors = [];
        using (_http)
        using (CancellationTokenSource deadline = new(TimeSpan.FromSeconds(Settings.TimeoutSeconds)))
        {
            if (_reconcilePendingTasks && _generatedIndexes.Count != 0)
            {
                try
                {
                    await ReconcilePendingTasksAsync(deadline.Token);
                    var creations = await Client.GetTasksAsync(new TasksQuery
                    {
                        IndexUids = [.. _generatedIndexes],
                        Types = [TaskInfoType.IndexCreation],
                        Statuses = [TaskInfoStatus.Succeeded],
                        Limit = Math.Max(1, _generatedIndexes.Count)
                    }, deadline.Token);
                    foreach (TaskResource task in creations.Results)
                    {
                        if (_generatedIndexes.Contains(task.IndexUid) && !_creations.Contains((task.IndexUid, task.Uid)))
                            _creations.Enqueue((task.IndexUid, task.Uid));
                    }
                }
                catch (Exception ex)
                {
                    errors.Add(new InvalidOperationException(
                        "Could not clear outstanding fixture tasks. Replace the isolated Meilisearch instance before using it again.", ex));
                }
            }
            while (_creations.TryDequeue(out (string IndexUid, int TaskUid) entry))
            {
                (string indexUid, int taskUid) = entry;
                try
                {
                    TaskResource creation = await WaitAsync(taskUid, deadline.Token);
                    if (creation.Status != TaskInfoStatus.Succeeded)
                        continue;

                    TaskInfo deletion = await Client.DeleteIndexAsync(indexUid, deadline.Token);
                    TaskResource result = await WaitAsync(deletion.TaskUid, deadline.Token);
                    if (result.Error?.GetValueOrDefault("code") != "index_not_found")
                        AssertSucceeded(deletion.TaskUid, result);
                }
                catch (MeilisearchApiError ex) when (ex.Code == "index_not_found")
                {
                    // An index explicitly deleted by the test is already clean.
                }
                catch (Exception ex)
                {
                    errors.Add(new InvalidOperationException($"Cleanup of Meilisearch index '{indexUid}' after creation task {taskUid} failed.", ex));
                }
            }
        }

        if (errors.Count > 0)
        {
            var failure = new AggregateException("Meilisearch test cleanup failed.", errors);
            if (_reconcilePendingTasks)
                UnusableEndpoints.TryAdd(Settings.Endpoint, failure);
            throw failure;
        }
    }

    private async Task ReconcilePendingTasksAsync(CancellationToken ct)
    {
        List<string> indexes;
        lock (_generatedIndexes)
            indexes = [.. _generatedIndexes];
        if (indexes.Count == 0)
            return;

        // Filter by exact fixture index names to find tasks even if the client lost
        // the submission response. Cancel only the UIDs returned by that query.
        List<TaskInfoStatus> unfinished = [TaskInfoStatus.Enqueued, TaskInfoStatus.Processing];
        while (true)
        {
            var outstanding = await Client.GetTasksAsync(new TasksQuery
            {
                IndexUids = indexes,
                Statuses = unfinished,
                Limit = 100
            }, ct);
            List<int> uids = outstanding.Results.Select(task => task.Uid).ToList();
            if (uids.Count == 0)
                return;

            var cancellation = await Client.CancelTasksAsync(new CancelTasksQuery
            {
                IndexUids = indexes,
                Uids = uids,
                Statuses = unfinished
            }, ct);
            await WaitForSuccessAsync(cancellation, ct);
            foreach (int uid in uids)
            {
                TaskResource result = await WaitAsync(uid, ct);
                Assert.Contains(result.Status, new[] { TaskInfoStatus.Succeeded, TaskInfoStatus.Failed, TaskInfoStatus.Canceled });
            }
        }
    }

    private async Task<TaskResource> WaitAsync(int taskUid, CancellationToken cancellationToken)
    {
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(Settings.TimeoutSeconds));
        return await Client.WaitForTaskAsync(taskUid, timeoutMs: Settings.TimeoutSeconds * 1000d,
            intervalMs: 100, cancellationToken: deadline.Token);
    }

    private static void AssertSucceeded(int taskUid, TaskResource result) =>
        Assert.True(result.Status == TaskInfoStatus.Succeeded,
            $"Meilisearch task {taskUid} ended in {result.Status}: {JsonSerializer.Serialize(result.Error)}");

    // Observe accepted creations made through either the SDK or a Lantern service.
    // Only a succeeded creation task establishes ownership, even when later setup fails.
    private sealed class IndexCreationHandler(
        HttpMessageHandler transport,
        ConcurrentQueue<(string IndexUid, int TaskUid)> creations) : DelegatingHandler(transport)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            HttpResponseMessage response = await base.SendAsync(request, cancellationToken);
            if (request.Method != HttpMethod.Post || response.StatusCode != System.Net.HttpStatusCode.Accepted ||
                request.RequestUri?.AbsolutePath.EndsWith("/indexes", StringComparison.Ordinal) != true)
                return response;

            // Buffer the JSON so the SDK can still read the original response body.
            try
            {
                using JsonDocument accepted = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));
                creations.Enqueue((accepted.RootElement.GetProperty("indexUid").GetString()!,
                    accepted.RootElement.GetProperty("taskUid").GetInt32()));
                return response;
            }
            catch
            {
                response.Dispose();
                throw;
            }
        }
    }
}
