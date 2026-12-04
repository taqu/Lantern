using Lantern.Core.Search;

namespace Lantern.Core.DocumentPreview;

/// <summary>
/// Conservative application-side highlighting for preview passages.
/// <para>
/// Meilisearch only returns highlight markers for the cropped search snippet, so passages
/// shown in the preview panel are highlighted here instead: every case-insensitive literal
/// occurrence of a whitespace-separated query term (two or more characters) is marked.
/// This is a reading aid, not engine ranking evidence: it does not apply typo tolerance,
/// stemming, synonyms or semantic matching, and a highlighted term did not necessarily
/// contribute to the ranking. Passages that matched semantically may have no highlights.
/// </para>
/// </summary>
public static class PreviewHighlighter
{
    public const int MaxTerms = 10;
    public const int MaxTermLength = 100;

    private static readonly char[] Separators =
        [' ', '\t', '\r', '\n', '　', '"', '“', '”', '「', '」'];

    public static IReadOnlyList<string> ExtractTerms(string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) return [];
        string[] raw = query.Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        bool single = raw.Length == 1;
        List<string> terms = [];
        foreach (string term in raw)
        {
            if (term.Length > MaxTermLength) continue;
            if (term.Length < 2 && !single) continue;
            if (term.Any(char.IsControl)) continue;
            if (terms.Contains(term, StringComparer.OrdinalIgnoreCase)) continue;
            terms.Add(term);
            if (terms.Count == MaxTerms) break;
        }
        return terms;
    }

    public static IReadOnlyList<SnippetSegment> Highlight(string text, string? query) =>
        Highlight(text, ExtractTerms(query));

    public static IReadOnlyList<SnippetSegment> Highlight(string text, IReadOnlyList<string> terms)
    {
        if (string.IsNullOrEmpty(text)) return [];
        if (terms.Count == 0) return [new SnippetSegment(text, false)];

        List<(int Start, int End)> ranges = [];
        foreach (string term in terms)
        {
            int pos = 0;
            while (pos < text.Length)
            {
                int found = text.IndexOf(term, pos, StringComparison.OrdinalIgnoreCase);
                if (found < 0) break;
                ranges.Add((found, found + term.Length));
                pos = found + term.Length;
            }
        }
        if (ranges.Count == 0) return [new SnippetSegment(text, false)];

        ranges.Sort((a, b) => a.Start != b.Start ? a.Start.CompareTo(b.Start) : b.End.CompareTo(a.End));
        List<SnippetSegment> segments = [];
        int cursor = 0;
        int i = 0;
        while (i < ranges.Count)
        {
            int start = ranges[i].Start;
            int end = ranges[i].End;
            i++;
            while (i < ranges.Count && ranges[i].Start <= end)
            {
                end = Math.Max(end, ranges[i].End);
                i++;
            }
            if (start < cursor) start = cursor;
            if (start > cursor) segments.Add(new SnippetSegment(text[cursor..start], false));
            if (end > start) segments.Add(new SnippetSegment(text[start..end], true));
            cursor = Math.Max(cursor, end);
        }
        if (cursor < text.Length) segments.Add(new SnippetSegment(text[cursor..], false));
        return segments;
    }
}
