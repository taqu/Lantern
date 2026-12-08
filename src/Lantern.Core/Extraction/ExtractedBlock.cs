namespace Lantern.Core.Extraction;

/// <summary>
/// One structural unit of extracted text with its source provenance.
/// Location conventions follow <see cref="Lantern.Core.Search.DocumentSourceLocation"/>: every
/// position is one-based and null when unknown.
/// </summary>
/// <param name="StartLine">First original source line of the block (text formats only).</param>
/// <param name="EndLine">Last original source line of the block (text formats only).</param>
/// <param name="HeadingPath">Heading hierarchy containing the block, outermost first (including the block itself for headings).</param>
/// <param name="Anchor">An identifier that exists in the source web page for the block's section.</param>
/// <param name="PageLabel">The PDF page label of <paramref name="PageNumber"/>, when the document defines one.</param>
/// <param name="SlideTitle">Title of the slide the block belongs to.</param>
/// <param name="IsSpeakerNotes">True for slide speaker-notes text.</param>
/// <param name="LineMap">Source position of each '\n'-separated line of <paramref name="Text"/>, when known.</param>
public sealed record ExtractedBlock(
    BlockType Type,
    string Text,
    string? SectionTitle = null,
    int? PageNumber = null,
    int? SlideNumber = null,
    string? SheetName = null,
    int? StartOffset = null,
    int? EndOffset = null,
    int HeadingLevel = 0,
    int? StartLine = null,
    int? EndLine = null,
    IReadOnlyList<string>? HeadingPath = null,
    string? Anchor = null,
    string? PageLabel = null,
    string? SlideTitle = null,
    bool IsSpeakerNotes = false,
    BlockLineMap? LineMap = null);

/// <summary>
/// Maps each '\n'-separated line of an <see cref="ExtractedBlock"/>'s text to an original source
/// position: a one-based line for text formats, or a one-based worksheet row for worksheet blocks.
/// A position of 0 marks a line that does not come from the source (for example a synthetic
/// "[Sheet]" header). Optional column extents give the first and last populated one-based column
/// of each row. A map is only created when the mapping has been verified line by line.
/// </summary>
public sealed class BlockLineMap
{
    public BlockLineMap(IReadOnlyList<int> positions, IReadOnlyList<int>? firstColumns = null, IReadOnlyList<int>? lastColumns = null, bool verbatim = true)
    {
        if (firstColumns != null && firstColumns.Count != positions.Count) throw new ArgumentException("Column extents must match the line count.", nameof(firstColumns));
        if (lastColumns != null && lastColumns.Count != positions.Count) throw new ArgumentException("Column extents must match the line count.", nameof(lastColumns));
        Positions = positions;
        FirstColumns = firstColumns;
        LastColumns = lastColumns;
        Verbatim = verbatim;
    }

    /// <summary>One entry per line of the block text; 0 when the line has no source position.</summary>
    public IReadOnlyList<int> Positions { get; }
    public IReadOnlyList<int>? FirstColumns { get; }
    public IReadOnlyList<int>? LastColumns { get; }
    /// <summary>True when each block line reproduces its source line (so line numbers can be shown beside it).</summary>
    public bool Verbatim { get; }

    /// <summary>A block whose lines are consecutive source lines starting at <paramref name="startLine"/>.</summary>
    public static BlockLineMap Contiguous(int startLine, int lineCount)
    {
        int[] positions = new int[lineCount];
        for (int i = 0; i < lineCount; i++) positions[i] = startLine + i;
        return new BlockLineMap(positions);
    }

    /// <summary>Returns the map only when its line count matches the text; otherwise null (never a guessed mapping).</summary>
    public static BlockLineMap? IfMatches(BlockLineMap map, string text) =>
        map.Positions.Count == CountLines(text) ? map : null;

    public static int CountLines(string text)
    {
        int lines = 1;
        foreach (char c in text) if (c == '\n') lines++;
        return lines;
    }
}
