using Lantern.Core.Extraction;
using Lantern.Core.Search;

namespace Lantern.Infrastructure.Extraction;

/// <summary>
/// Tracks the heading hierarchy while an extractor walks a document in order. Entering a heading
/// closes every open heading at the same or a deeper level, so repeated heading names under
/// different parents keep distinct paths.
/// </summary>
internal sealed class HeadingTracker
{
    private readonly List<(int Level, string Text, string? Anchor)> _stack = [];
    private IReadOnlyList<string>? _path;

    public void Enter(int level, string text, string? anchor = null)
    {
        level = Math.Clamp(level, 1, 9);
        while (_stack.Count > 0 && _stack[^1].Level >= level) _stack.RemoveAt(_stack.Count - 1);
        if (_stack.Count >= DocumentSourceLocation.MaxHeadingDepth) _stack.RemoveAt(_stack.Count - 1);
        string clean = text.Replace('\n', ' ').Replace('\r', ' ').Trim();
        _stack.Add((level, clean, DocumentSourceLocation.IsValidAnchor(anchor) ? anchor : null));
        _path = null;
    }

    /// <summary>Headings from the outermost to the innermost open heading, or null before the first heading.</summary>
    public IReadOnlyList<string>? Path => _stack.Count == 0 ? null : _path ??= _stack.Select(h => h.Text).ToArray();

    /// <summary>The anchor of the innermost open heading that has one (an enclosing section's real anchor), or null.</summary>
    public string? Anchor
    {
        get
        {
            for (int i = _stack.Count - 1; i >= 0; i--)
                if (_stack[i].Anchor != null) return _stack[i].Anchor;
            return null;
        }
    }
}

internal static class SourceLineMapper
{
    /// <summary>
    /// Maps each line of <paramref name="normalized"/> (the result of
    /// <see cref="TextNormalizer.NormalizeAll"/>) to its one-based line in the original text, or 0 for
    /// blank lines. <paramref name="lineEndingNormalized"/> must be the original text after
    /// <see cref="TextNormalizer.Normalize"/> only, which converts every LF, CRLF and CR line break
    /// into one LF and therefore keeps the original line numbering. Every non-blank line is matched
    /// against the original in order; if any line does not match, null is returned instead of a guess.
    /// </summary>
    public static int[]? MapNormalizedLines(string lineEndingNormalized, string normalized)
    {
        string[] original = lineEndingNormalized.Split('\n');
        string[] lines = normalized.Split('\n');
        int[] map = new int[lines.Length];
        int cursor = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            if (line.Length == 0) continue;
            while (cursor < original.Length && original[cursor].TrimEnd().Length == 0) cursor++;
            if (cursor >= original.Length) return null;
            string source = original[cursor].TrimEnd();
            // NormalizeAll trims only the leading whitespace of the whole text (its first line).
            bool matches = source == line || (cursor == FirstNonBlank(original) && source.TrimStart() == line);
            if (!matches) return null;
            map[i] = cursor + 1;
            cursor++;
        }
        return map;
    }

    private static int FirstNonBlank(string[] lines)
    {
        for (int i = 0; i < lines.Length; i++) if (lines[i].Trim().Length > 0) return i;
        return -1;
    }

    /// <summary>Returns the 0-based line index of <paramref name="offset"/> in <paramref name="text"/>.</summary>
    public static int LineIndexAt(string text, int offset) => text.AsSpan(0, Math.Clamp(offset, 0, text.Length)).Count('\n');
}

/// <summary>
/// Builds a verified <see cref="BlockLineMap"/> for a worksheet block whose text is a header line
/// followed by one line (or more, when a cell contains line breaks) per populated row, normalized
/// with <see cref="TextNormalizer.NormalizeAll"/>. Each row's line count is computed with the same
/// normalization; if the totals disagree with the final text, no map is produced.
/// </summary>
internal sealed class SheetLineMapBuilder
{
    private readonly List<int> _positions = [];
    private readonly List<int> _first = [];
    private readonly List<int> _last = [];

    /// <summary>Adds lines that have no source row (headers, truncation markers).</summary>
    public void AddSyntheticLines(int count)
    {
        for (int i = 0; i < count; i++) { _positions.Add(0); _first.Add(0); _last.Add(0); }
    }

    /// <summary>Adds a row. <paramref name="rowText"/> is the raw row text; columns are one-based (0 when unknown).</summary>
    public void AddRow(int row, string rowText, int firstColumn, int lastColumn)
    {
        int lines = BlockLineMap.CountLines(TextNormalizer.CollapseBlankLines(TextNormalizer.TrimLineEnds(TextNormalizer.Normalize(rowText))));
        int first = firstColumn is > 0 and <= DocumentSourceLocation.MaxColumn ? firstColumn : 0;
        int last = lastColumn >= first && lastColumn <= DocumentSourceLocation.MaxColumn ? lastColumn : 0;
        for (int i = 0; i < lines; i++) { _positions.Add(row); _first.Add(first); _last.Add(last); }
    }

    public BlockLineMap? Build(string finalText) =>
        _positions.Count == BlockLineMap.CountLines(finalText)
            ? new BlockLineMap(_positions.ToArray(), _first.ToArray(), _last.ToArray())
            : null;
}
