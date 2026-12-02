namespace Lantern.Core.Search;

/// <summary>
/// A segment of a search snippet, either plain text or a highlighted match.
/// </summary>
public sealed record SnippetSegment(string Text, bool IsHighlighted);
