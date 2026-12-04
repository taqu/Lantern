namespace Lantern.Core.Search;

public interface ISearchSuggestionService
{
    Task<IReadOnlyList<SearchSuggestion>> GetSuggestionsAsync(
        string prefix,
        string? categoryKey,
        int limit,
        CancellationToken cancellationToken = default);
}
