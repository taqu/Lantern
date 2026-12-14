namespace Lantern.Core.Search;

/// <summary>Tracks startup verification when Lantern hosts the REST embedder.</summary>
public sealed class HybridSearchReadiness
{
    private readonly object _gate = new();
    private volatile TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public bool IsReady => _ready.Task.IsCompleted;

    public Task WaitAsync(TimeSpan timeout, CancellationToken ct) => _ready.Task.WaitAsync(timeout, ct);

    public void SetReady(bool ready)
    {
        lock (_gate)
        {
            if (ready)
                _ready.TrySetResult();
            else if (IsReady)
                _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }
}
