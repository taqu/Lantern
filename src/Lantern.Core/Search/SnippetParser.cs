namespace Lantern.Core.Search;

/// <summary>
/// Parses highlighted snippet text containing match markers into structured segments.
/// </summary>
public static class SnippetParser
{
    /// <summary>
    /// Splits <paramref name="text"/> at occurrences of <paramref name="matchStart"/> /
    /// <paramref name="matchEnd"/> markers and returns the resulting segments.
    /// Unclosed or mismatched markers are treated as plain text.
    /// Returns null when <paramref name="text"/> is null or empty.
    /// </summary>
    public static IReadOnlyList<SnippetSegment>? Parse(string? text, string matchStart, string matchEnd)
    {
        if (string.IsNullOrEmpty(text)) return null;
        if (!text.Contains(matchStart, StringComparison.Ordinal))
            return [new SnippetSegment(text, false)];

        var segments = new List<SnippetSegment>();
        int pos = 0;
        while (pos < text.Length)
        {
            int start = text.IndexOf(matchStart, pos, StringComparison.Ordinal);
            if (start < 0)
            {
                string tail = text[pos..];
                if (tail.Length > 0) segments.Add(new SnippetSegment(tail, false));
                break;
            }
            if (start > pos)
                segments.Add(new SnippetSegment(text[pos..start], false));

            int end = text.IndexOf(matchEnd, start + matchStart.Length, StringComparison.Ordinal);
            if (end < 0)
            {
                // Malformed: unclosed marker — treat remainder as plain text
                string rest = text[(start + matchStart.Length)..];
                if (rest.Length > 0) segments.Add(new SnippetSegment(rest, false));
                break;
            }

            string highlighted = text[(start + matchStart.Length)..end];
            if (highlighted.Length > 0) segments.Add(new SnippetSegment(highlighted, true));
            pos = end + matchEnd.Length;
        }

        return segments.Count > 0 ? segments : null;
    }
}
