namespace Lantern.Core.Search;

/// <summary>Tracks indexing configuration and the semantic query probe independently.</summary>
public sealed class HybridSearchReadiness
{
    private readonly object _gate = new();
    private volatile bool _queryReady;
    private TaskCompletionSource _setupChanged = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private string _setupPhase = "waiting for Meilisearch credentials";
    private Task? _setupOperation;
    private string? _setupFailure;
    private volatile bool _indexingConfigured;

    public bool IsReady => _queryReady;
    public bool IsIndexingConfigured => _indexingConfigured;

    public void ReportIndexingSetup(string phase, Task? operation = null, string? failure = null)
    {
        lock (_gate)
        {
            _setupPhase = phase;
            _setupOperation = operation;
            _setupFailure = failure;
            SignalSetupChanged();
        }
    }

    public void CompleteIndexingSetup()
    {
        lock (_gate)
        {
            _indexingConfigured = true;
            SignalSetupChanged();
        }
    }

    public async Task WaitForIndexingSetupAsync(TimeSpan noProgress, CancellationToken ct)
    {
        while (true)
        {
            Task changed;
            Task? operation;
            string phase;
            lock (_gate)
            {
                if (_indexingConfigured) return;
                if (_setupFailure is not null)
                    throw new IndexingTaskTerminalException($"embedder_setup_failed: {_setupFailure}", canceled: false);
                changed = _setupChanged.Task;
                operation = _setupOperation;
                phase = _setupPhase;
            }

            try
            {
                // A submitted settings task has its own remote progress monitor.
                if (operation is not null && !operation.IsCompleted)
                {
                    await Task.WhenAny(changed, operation).WaitAsync(ct);
                    if (operation.Exception?.InnerException is IndexingTaskOutcomeUnknownException unknown)
                        throw unknown;
                }
                else
                    await changed.WaitAsync(noProgress, ct);
            }
            catch (TimeoutException ex) when (ex is not IndexingTaskOutcomeUnknownException)
            {
                if (changed.IsCompleted) continue;
                throw new IndexingTaskOutcomeUnknownException(
                    $"embedder_setup_no_progress: {phase}. Check Lantern embedder setup logs.", ex);
            }
        }
    }

    private void SignalSetupChanged()
    {
        _setupChanged.TrySetResult();
        _setupChanged = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public void SetReady(bool ready) => _queryReady = ready;
}
