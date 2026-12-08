namespace Lantern.Core.Search;

public sealed class IndexingTaskOutcomeUnknownException(string message, Exception? inner = null)
    : TimeoutException(message, inner);

public sealed class IndexingTaskTerminalException(string message, bool canceled)
    : InvalidOperationException(message)
{
    public bool Canceled { get; } = canceled;
}
