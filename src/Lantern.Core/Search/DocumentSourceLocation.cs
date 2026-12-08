using System.Text.Json.Serialization;

namespace Lantern.Core.Search;

/// <summary>
/// The primary kind of position a <see cref="DocumentSourceLocation"/> describes.
/// Serialized as its name in the search index and in API responses.
/// </summary>
[JsonConverter(typeof(SourceLocationKindConverter))]
public enum SourceLocationKind
{
    Unknown,
    /// <summary>One-based physical PDF page range (StartPage–EndPage).</summary>
    PdfPage,
    /// <summary>One-based slide range in presentation order (StartSlide–EndSlide).</summary>
    PresentationSlide,
    /// <summary>A worksheet, optionally narrowed to one-based rows and columns.</summary>
    SpreadsheetRange,
    /// <summary>One-based original source line range (StartLine–EndLine).</summary>
    TextLineRange,
    /// <summary>A logical heading hierarchy without physical pagination (Word, OpenDocument text).</summary>
    DocumentSection,
    /// <summary>A heading hierarchy, optionally with an anchor, in an indexed web page.</summary>
    WebSection,
}

/// <summary>
/// Structured source location of an indexed passage (UX-6).
///
/// Conventions: every position is one-based and every range is inclusive; a missing value is
/// <c>null</c> (never 0). Page numbers are physical PDF page indexes (the first page is 1) and
/// are kept separate from the printed <see cref="PageLabel"/>. Rows and columns are original
/// worksheet coordinates. Lines are original source lines, counting LF, CRLF and CR as one line
/// break each, before any whitespace normalization.
///
/// Values are produced only by the extraction pipeline from real source structure and are never
/// inferred from chunk order, chunk identifiers or snippet positions. Localized display text is
/// produced at the presentation boundary by <see cref="SourceLocationFormatter"/> and is never
/// stored.
/// </summary>
public sealed record DocumentSourceLocation
{
    /// <summary>Upper bound for any one-based position; larger values are rejected as invalid.</summary>
    public const int MaxPosition = 10_000_000;
    /// <summary>Excel's column limit (XFD); OpenDocument extraction is capped well below it.</summary>
    public const int MaxColumn = 16_384;
    public const int MaxHeadingDepth = 12;
    public const int MaxTextLength = 300;
    public const int MaxAnchorLength = 200;

    [JsonPropertyName("kind")] public SourceLocationKind Kind { get; init; }

    [JsonPropertyName("startPage"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? StartPage { get; init; }
    [JsonPropertyName("endPage"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? EndPage { get; init; }
    /// <summary>The document-defined printed page label (for example "vii" or "7"), when it differs from the physical number.</summary>
    [JsonPropertyName("pageLabel"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? PageLabel { get; init; }

    [JsonPropertyName("startSlide"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? StartSlide { get; init; }
    [JsonPropertyName("endSlide"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? EndSlide { get; init; }
    [JsonPropertyName("slideTitle"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? SlideTitle { get; init; }
    /// <summary>True when the passage comes from the slide's speaker notes rather than visible slide content.</summary>
    [JsonPropertyName("speakerNotes"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? SpeakerNotes { get; init; }

    [JsonPropertyName("sheetName"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? SheetName { get; init; }
    [JsonPropertyName("startRow"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? StartRow { get; init; }
    [JsonPropertyName("endRow"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? EndRow { get; init; }
    [JsonPropertyName("startColumn"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? StartColumn { get; init; }
    [JsonPropertyName("endColumn"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? EndColumn { get; init; }

    [JsonPropertyName("startLine"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? StartLine { get; init; }
    [JsonPropertyName("endLine"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? EndLine { get; init; }

    /// <summary>Heading hierarchy from the outermost heading to the section containing the start of the passage.</summary>
    [JsonPropertyName("headingPath"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<string>? HeadingPath { get; init; }
    /// <summary>An identifier that exists in the original web page (an element id or named anchor). Never generated from heading text.</summary>
    [JsonPropertyName("anchor"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Anchor { get; init; }

    /// <summary>Compatibility accessor for the first physical page.</summary>
    [JsonIgnore] public int? PageNumber => StartPage;
    /// <summary>Compatibility accessor for the first slide.</summary>
    [JsonIgnore] public int? SlideNumber => StartSlide;

    /// <summary>
    /// Returns a copy containing only valid values with <see cref="Kind"/> recomputed from them, or
    /// null when nothing usable remains. Stored metadata is untrusted (it may be legacy, partial or
    /// tampered with), so it is always passed through this method before use.
    /// </summary>
    public DocumentSourceLocation? Validate()
    {
        (int? startPage, int? endPage) = Range(StartPage, EndPage);
        (int? startSlide, int? endSlide) = Range(StartSlide, EndSlide);
        (int? startLine, int? endLine) = Range(StartLine, EndLine);
        string? sheet = CleanText(SheetName);
        (int? startRow, int? endRow) = sheet == null ? (null, null) : Range(StartRow, EndRow);
        (int? startColumn, int? endColumn) = sheet == null || startRow == null ? (null, null) : Range(StartColumn, EndColumn, MaxColumn);
        string? pageLabel = startPage == null ? null : CleanText(PageLabel, 40);
        if (pageLabel != null && pageLabel == startPage.ToString()) pageLabel = null;
        string? slideTitle = startSlide == null ? null : CleanText(SlideTitle);
        bool? notes = startSlide != null && SpeakerNotes == true ? true : null;

        List<string>? headings = null;
        if (HeadingPath is { Count: > 0 })
        {
            foreach (string? heading in HeadingPath.Take(MaxHeadingDepth))
            {
                string? clean = CleanText(heading);
                if (clean != null) (headings ??= []).Add(clean);
            }
        }
        string? anchor = IsValidAnchor(Anchor) ? Anchor : null;

        SourceLocationKind kind =
            startPage != null ? SourceLocationKind.PdfPage :
            startSlide != null ? SourceLocationKind.PresentationSlide :
            sheet != null ? SourceLocationKind.SpreadsheetRange :
            startLine != null ? SourceLocationKind.TextLineRange :
            headings != null || anchor != null ? (Kind == SourceLocationKind.WebSection || anchor != null ? SourceLocationKind.WebSection : SourceLocationKind.DocumentSection) :
            SourceLocationKind.Unknown;
        if (kind == SourceLocationKind.Unknown) return null;

        return new DocumentSourceLocation
        {
            Kind = kind,
            StartPage = startPage,
            EndPage = endPage,
            PageLabel = pageLabel,
            StartSlide = startSlide,
            EndSlide = endSlide,
            SlideTitle = slideTitle,
            SpeakerNotes = notes,
            SheetName = sheet,
            StartRow = startRow,
            EndRow = endRow,
            StartColumn = startColumn,
            EndColumn = endColumn,
            StartLine = startLine,
            EndLine = endLine,
            HeadingPath = headings,
            Anchor = anchor,
        };
    }

    /// <summary>
    /// Converts the flat fields written before UX-6 (schema version 0) into a structured location.
    /// Only semantics that were reliable in every earlier release are kept: one-based physical PDF
    /// pages, one-based slide numbers, worksheet names, and line ranges. Legacy line ranges on
    /// worksheet passages were worksheet rows (legacy .xls extraction) and are converted to rows.
    /// </summary>
    public static DocumentSourceLocation? FromLegacy(int? pageNumber, int? slideNumber, string? sheetName, int? startLine, int? endLine)
    {
        bool sheet = !string.IsNullOrWhiteSpace(sheetName);
        // Legacy ranges were only meaningful with both ends present; a lone start is discarded.
        if (endLine == null) startLine = null;
        return new DocumentSourceLocation
        {
            StartPage = pageNumber,
            EndPage = pageNumber,
            StartSlide = slideNumber,
            EndSlide = slideNumber,
            SheetName = sheetName,
            StartRow = sheet ? startLine : null,
            EndRow = sheet ? endLine : null,
            StartLine = sheet ? null : startLine,
            EndLine = sheet ? null : endLine,
        }.Validate();
    }

    /// <summary>
    /// Resolves the location of a stored passage: records written with schema version 1 or later use
    /// their structured location (validated, and absent when the extractor recorded none); legacy
    /// records without a version fall back to <see cref="FromLegacy"/>.
    /// </summary>
    public static DocumentSourceLocation? Resolve(DocumentSourceLocation? stored, int? version,
        int? pageNumber, int? slideNumber, string? sheetName, int? startLine, int? endLine) =>
        version is >= 1 ? stored?.Validate() : FromLegacy(pageNumber, slideNumber, sheetName, startLine, endLine);

    /// <summary>Compatibility factory for callers written against the UX-5 flat model.</summary>
    public static DocumentSourceLocation? From(int? pageNumber, int? slideNumber, string? sheetName, int? startLine, int? endLine)
        => FromLegacy(pageNumber, slideNumber, sheetName, startLine, endLine);

    /// <summary>English display label, for example "Page 9", "Slide 79 · 間接光の概要" or "Lines 128–146".</summary>
    public string? ToLabel() => SourceLocationFormatter.Format(this, SourceLocationFormatter.English);

    private static (int?, int?) Range(int? start, int? end, int max = MaxPosition)
    {
        if (start is not int s || s < 1 || s > max) return (null, null);
        int e = end ?? s;
        if (e < s || e > max) return (null, null);
        return (s, e);
    }

    private static string? CleanText(string? value, int max = MaxTextLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        string trimmed = value.Trim();
        if (trimmed.Any(char.IsControl))
            trimmed = new string(trimmed.Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
        if (trimmed.Length == 0) return null;
        return trimmed.Length <= max ? trimmed : trimmed[..max];
    }

    /// <summary>
    /// An anchor is accepted only when it can be appended to a URL fragment unchanged: no whitespace,
    /// control characters, quotes, angle brackets or '#', and a bounded length.
    /// </summary>
    public static bool IsValidAnchor(string? anchor) =>
        !string.IsNullOrEmpty(anchor)
        && anchor.Length <= MaxAnchorLength
        && anchor.All(c => !char.IsWhiteSpace(c) && !char.IsControl(c) && c is not ('"' or '\'' or '<' or '>' or '#' or '`' or '\\'));
}

/// <summary>
/// Maps a run of lines in an indexed passage to original source positions: content line
/// <see cref="ContentLine"/> (zero-based, counting '\n' in the stored passage text) through
/// <see cref="ContentLine"/> + <see cref="LineCount"/> − 1 correspond to one-based source
/// positions <see cref="SourceStart"/> onward. For worksheet passages the source positions are
/// rows; otherwise they are lines. Present only when the passage text reproduces those source
/// lines verbatim (apart from trailing whitespace), so a line-number gutter can be drawn exactly.
/// </summary>
public readonly record struct SourceLineSpan(int ContentLine, int LineCount, int SourceStart)
{
    public const int MaxSpans = 256;

    /// <summary>Serializes spans as a flat [contentLine, lineCount, sourceStart, …] array for compact index storage.</summary>
    public static int[]? Pack(IReadOnlyList<SourceLineSpan>? spans)
    {
        if (spans is not { Count: > 0 } || spans.Count > MaxSpans) return null;
        int[] packed = new int[spans.Count * 3];
        for (int i = 0; i < spans.Count; i++)
        {
            packed[i * 3] = spans[i].ContentLine;
            packed[i * 3 + 1] = spans[i].LineCount;
            packed[i * 3 + 2] = spans[i].SourceStart;
        }
        return packed;
    }

    /// <summary>
    /// Restores spans from stored data, returning null unless every span is well formed, spans are
    /// in ascending, non-overlapping content order, and every position is within bounds.
    /// </summary>
    public static IReadOnlyList<SourceLineSpan>? Unpack(int[]? packed, int contentLineCount)
    {
        if (packed is not { Length: > 0 } || packed.Length % 3 != 0 || packed.Length / 3 > MaxSpans) return null;
        List<SourceLineSpan> spans = new(packed.Length / 3);
        int nextFree = 0;
        for (int i = 0; i < packed.Length; i += 3)
        {
            int content = packed[i], count = packed[i + 1], source = packed[i + 2];
            if (content < nextFree || count < 1 || source < 1) return null;
            if ((long)content + count > contentLineCount) return null;
            if ((long)source + count - 1 > DocumentSourceLocation.MaxPosition) return null;
            spans.Add(new SourceLineSpan(content, count, source));
            nextFree = content + count;
        }
        return spans;
    }

    /// <summary>Returns the source position of each content line (null for lines without one, such as blank separators).</summary>
    public static int?[] ToLineNumbers(IReadOnlyList<SourceLineSpan> spans, int contentLineCount)
    {
        int?[] numbers = new int?[contentLineCount];
        foreach (SourceLineSpan span in spans)
            for (int i = 0; i < span.LineCount && span.ContentLine + i < contentLineCount; i++)
                numbers[span.ContentLine + i] = span.SourceStart + i;
        return numbers;
    }
}

/// <summary>
/// Serializes <see cref="SourceLocationKind"/> by name and reads unknown names or numbers as
/// <see cref="SourceLocationKind.Unknown"/>, so an unexpected stored value never breaks a search
/// response (the kind is recomputed by <see cref="DocumentSourceLocation.Validate"/> anyway).
/// </summary>
public sealed class SourceLocationKindConverter : JsonConverter<SourceLocationKind>
{
    public override SourceLocationKind Read(ref System.Text.Json.Utf8JsonReader reader, Type typeToConvert, System.Text.Json.JsonSerializerOptions options)
    {
        if (reader.TokenType == System.Text.Json.JsonTokenType.String
            && Enum.TryParse(reader.GetString(), ignoreCase: false, out SourceLocationKind kind)
            && Enum.IsDefined(kind) && !int.TryParse(reader.GetString(), out _))
            return kind;
        reader.Skip();
        return SourceLocationKind.Unknown;
    }

    public override void Write(System.Text.Json.Utf8JsonWriter writer, SourceLocationKind value, System.Text.Json.JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}
