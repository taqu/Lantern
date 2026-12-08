namespace Lantern.Core.Search;

public sealed record SearchSuggestion(
    string Text,
    SearchSuggestionKind Kind,
    string? Category = null);
