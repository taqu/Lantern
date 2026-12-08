namespace Lantern.Web.DocumentPreview;

/// <summary>
/// Serializes preview loads for one panel: starting a new load cancels the previous one, and a
/// response is only applied when it belongs to the latest load. This prevents a slow response
/// for a previously selected document from replacing the current selection.
/// Not thread-safe; use from the component's synchronization context.
/// </summary>
public sealed class PreviewRequestGate : IDisposable
{
    private CancellationTokenSource? _cts;
    private int _generation;

    public int Generation => _generation;

    /// <summary>Cancels any in-flight load and starts a new one.</summary>
    public PreviewTicket Begin()
    {
        CancelCurrent();
        _cts = new CancellationTokenSource();
        return new PreviewTicket(++_generation, _cts.Token);
    }

    public bool IsCurrent(PreviewTicket ticket) => ticket.Generation == _generation && !ticket.Token.IsCancellationRequested;

    /// <summary>Cancels any in-flight load; its response will be discarded.</summary>
    public void Invalidate()
    {
        CancelCurrent();
        _generation++;
    }

    /// <summary>
    /// Runs <paramref name="load"/> under a new ticket. Returns null when the load was cancelled
    /// or superseded before it completed.
    /// </summary>
    public async Task<T?> RunAsync<T>(Func<CancellationToken, Task<T>> load) where T : class
    {
        PreviewTicket ticket = Begin();
        try
        {
            T result = await load(ticket.Token);
            return IsCurrent(ticket) ? result : null;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    public void Dispose() => CancelCurrent();

    private void CancelCurrent()
    {
        if (_cts == null) return;
        _cts.Cancel();
        _cts.Dispose();
        _cts = null;
    }
}

public readonly record struct PreviewTicket(int Generation, CancellationToken Token);
