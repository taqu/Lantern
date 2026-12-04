namespace Lantern.Core.Search;

public sealed record SearchHistoryEntry(
    string Query,
    string SearchMode,
    string? Category,
    DateTimeOffset LastUsedAt);
