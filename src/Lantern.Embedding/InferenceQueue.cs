using System.Threading.Channels;

namespace Lantern.Embedding;

public sealed record EmbeddingRequestItem(
    string Text,
    TaskCompletionSource<float[]> Result,
    CancellationToken CancellationToken)
{
    internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal string? TraceId { get; init; }
}

public sealed class InferenceQueue
{
    private readonly Channel<EmbeddingRequestItem> _channel;

    public InferenceQueue(int capacity)
    {
        _channel = Channel.CreateBounded<EmbeddingRequestItem>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        });
    }

    public ChannelReader<EmbeddingRequestItem> Reader => _channel.Reader;

    public ValueTask EnqueueAsync(EmbeddingRequestItem item, CancellationToken cancellationToken) =>
        _channel.Writer.WriteAsync(item, cancellationToken);

    public void Complete() => _channel.Writer.Complete();
}
