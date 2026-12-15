using System.Collections.Concurrent;
using System.Text.Json;
using Meilisearch;

namespace Lantern.IntegrationTests;

internal sealed class MeilisearchTestSession : IAsyncDisposable
{
    private readonly ConcurrentQueue<(string IndexUid, int TaskUid)> _creations = new();
    private readonly HttpClient _http;

    public MeilisearchTestSettings Settings { get; }
    public MeilisearchClient Client { get; }
    public HttpClient Http => _http;

    public MeilisearchTestSession() : this(MeilisearchTestSettings.Load(), new HttpClientHandler()) { }

    internal MeilisearchTestSession(MeilisearchTestSettings settings, HttpMessageHandler transport)
    {
        Settings = settings;
        _http = new HttpClient(new MeilisearchMessageHandler(new IndexCreationHandler(transport, _creations)))
        {
            BaseAddress = settings.Endpoint,
            Timeout = TimeSpan.FromSeconds(settings.TimeoutSeconds)
        };
        Client = new MeilisearchClient(_http, settings.ApiKey);
    }

    public string NewIndexUid(string name) => $"{Settings.IndexPrefix}-{name}-{Guid.NewGuid():N}";

    public async Task WaitForSuccessAsync(TaskInfo task, CancellationToken cancellationToken = default)
    {
        TaskResource result = await WaitAsync(task.TaskUid, cancellationToken);
        AssertSucceeded(task.TaskUid, result);
    }

    public async ValueTask DisposeAsync()
    {
        List<Exception> errors = [];
        using (_http)
        using (CancellationTokenSource deadline = new(TimeSpan.FromSeconds(Settings.TimeoutSeconds)))
        {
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
            throw new AggregateException("Meilisearch test cleanup failed.", errors);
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
