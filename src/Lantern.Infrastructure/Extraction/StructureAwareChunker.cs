using System.Text;
using Lantern.Core.Extraction;
using Lantern.Core.Search;
using Microsoft.Extensions.Options;

namespace Lantern.Infrastructure.Extraction;

/// <summary>
/// Splits extracted blocks into indexable chunks. Page, slide and worksheet changes always start a
/// new chunk. Chunk text, boundaries and identities are unchanged by UX-6; in addition every chunk
/// now records the source provenance of exactly the text it contains (see <see cref="ChunkProvenance"/>).
/// </summary>
public sealed class StructureAwareChunker
{
    private readonly ITextChunkingService _textChunker;
    private readonly ChunkingOptions _defaultOptions;

    public StructureAwareChunker(ITextChunkingService textChunker, IOptions<ChunkingOptions> options)
    {
        _textChunker = textChunker;
        _defaultOptions = options.Value;
    }

    public IReadOnlyList<SearchChunk> Chunk(
        string documentId,
        string title,
        string uri,
        string? extension,
        string? sourceId,
        string? sourceType,
        IReadOnlyList<ExtractedBlock> blocks,
        ChunkingOptions? options = null)
    {
        ChunkingOptions opts = options ?? _defaultOptions;
        if (blocks.Count == 0) return [];

        List<SearchChunk> chunks = new List<SearchChunk>();
        int chunkIndex = 0;

        // Group blocks so page/slide/sheet boundaries prevent merging
        List<List<ExtractedBlock>> groups = GroupBlocks(blocks);

        foreach (List<ExtractedBlock> group in groups)
        {
            List<SearchChunk> groupChunks = ChunkGroup(
                documentId, title, uri, extension, sourceId, sourceType,
                group, opts, ref chunkIndex);
            chunks.AddRange(groupChunks);
        }

        return chunks;
    }

    // Group blocks so that page/slide/sheet boundaries prevent merging
    private static List<List<ExtractedBlock>> GroupBlocks(IReadOnlyList<ExtractedBlock> blocks)
    {
        List<List<ExtractedBlock>> groups = new List<List<ExtractedBlock>>();
        List<ExtractedBlock> current = new List<ExtractedBlock>();

        for (int i = 0; i < blocks.Count; i++)
        {
            ExtractedBlock block = blocks[i];
            if (current.Count > 0)
            {
                ExtractedBlock prev = current[^1];
                // Start new group on page/slide/sheet boundary change
                bool newPage = block.PageNumber.HasValue && prev.PageNumber.HasValue && block.PageNumber != prev.PageNumber;
                bool newSlide = block.SlideNumber.HasValue && prev.SlideNumber.HasValue && block.SlideNumber != prev.SlideNumber;
                bool newSheet = block.SheetName != null && prev.SheetName != null && block.SheetName != prev.SheetName;

                if (newPage || newSlide || newSheet)
                {
                    groups.Add(current);
                    current = [];
                }
            }
            current.Add(block);
        }
        if (current.Count > 0) groups.Add(current);
        return groups;
    }

    private List<SearchChunk> ChunkGroup(
        string documentId, string title, string uri, string? extension,
        string? sourceId, string? sourceType,
        List<ExtractedBlock> group, ChunkingOptions opts, ref int chunkIndex)
    {
        List<SearchChunk> chunks = new List<SearchChunk>();

        // Extract group metadata from first block
        int? pageNumber = group.FirstOrDefault()?.PageNumber;
        int? slideNumber = group.FirstOrDefault()?.SlideNumber;
        string? sheetName = group.FirstOrDefault()?.SheetName;
        string? currentSection = null;

        StringBuilder buffer = new StringBuilder();
        string? bufferSection = null;
        int? bufferStartLine = null;
        int? bufferEndLine = null;
        // Provenance of the text appended to the buffer: each block with the buffer line it starts on.
        List<(ExtractedBlock Block, int Line)> bufferBlocks = [];

        // Use a local (non-ref) counter so local function can capture it
        int localChunkIndex = chunkIndex;

        void AppendBlock(ExtractedBlock block, string text)
        {
            bufferBlocks.Add((block, CountNewlines(buffer)));
            buffer.Append(text);
        }

        void FlushBuffer()
        {
            string raw = buffer.ToString();
            string content = raw.Trim();
            if (string.IsNullOrEmpty(content))
            {
                bufferBlocks.Clear();
                return;
            }

            ChunkProvenance provenance = ChunkProvenance.FromBlocks(bufferBlocks, LeadingNewlines(raw), CountNewlinesIn(content) + 1, sourceType == "web");
            string chunkId = ChunkIdentity.Generate(documentId, localChunkIndex);
            chunks.Add(new SearchChunk
            {
                Id = chunkId,
                DocumentId = documentId,
                SourceId = sourceId ?? "",
                SourceType = sourceType ?? "file",
                Title = title,
                Content = content,
                ChunkIndex = localChunkIndex++,
                SectionTitle = bufferSection,
                PageNumber = pageNumber,
                SlideNumber = slideNumber,
                SheetName = sheetName,
                Uri = uri,
                Extension = extension,
                StartLine = provenance.LegacyStartLine ?? bufferStartLine,
                EndLine = provenance.LegacyEndLine ?? bufferEndLine,
                SourceLocation = provenance.Location,
                SourceLocationVersion = SourceLocationSchema.CurrentVersion,
                SourceSpans = SourceLineSpan.Pack(provenance.Spans),
            });
            buffer.Clear();
            bufferBlocks.Clear();
            bufferSection = null;
            bufferStartLine = null;
            bufferEndLine = null;
        }

        foreach (ExtractedBlock block in group)
        {
            if (block.Type == BlockType.Heading)
            {
                currentSection = block.Text;
                // Headings are short - include inline rather than separate chunks
                if (buffer.Length == 0)
                {
                    AppendBlock(block, block.Text);
                    bufferSection = currentSection;
                }
                else
                {
                    buffer.AppendLine();
                    AppendBlock(block, block.Text);
                    buffer.AppendLine();
                }
                continue;
            }

            string blockText = block.Text;
            if (string.IsNullOrWhiteSpace(blockText)) continue;

            // Update section from block if it has one
            if (block.SectionTitle != null) currentSection = block.SectionTitle;
            // Update location metadata from block
            if (block.PageNumber.HasValue) pageNumber = block.PageNumber;
            if (block.SlideNumber.HasValue) slideNumber = block.SlideNumber;
            if (block.SheetName != null) sheetName = block.SheetName;
            // Track line range across buffer
            if (block.StartLine.HasValue && bufferStartLine == null) bufferStartLine = block.StartLine;
            if (block.EndLine.HasValue) bufferEndLine = block.EndLine;

            int blockTokens = _textChunker.CountTokens(blockText);

            if (blockTokens > opts.MaxTokens)
            {
                // Flush current buffer first
                FlushBuffer();
                // Split oversized block using text chunker
                IReadOnlyList<TextChunk> subChunks = _textChunker.Chunk(blockText, opts);
                foreach (TextChunk sc in subChunks)
                {
                    ChunkProvenance provenance = ChunkProvenance.FromBlockRange(block, sc.StartOffset, sc.EndOffset, sourceType == "web");
                    string subId = ChunkIdentity.Generate(documentId, localChunkIndex);
                    chunks.Add(new SearchChunk
                    {
                        Id = subId,
                        DocumentId = documentId,
                        SourceId = sourceId ?? "",
                        SourceType = sourceType ?? "file",
                        Title = title,
                        Content = sc.Content,
                        ChunkIndex = localChunkIndex++,
                        SectionTitle = currentSection ?? sc.SectionTitle,
                        PageNumber = pageNumber,
                        SlideNumber = slideNumber,
                        SheetName = sheetName,
                        Uri = uri,
                        Extension = extension,
                        StartOffset = sc.StartOffset,
                        EndOffset = sc.EndOffset,
                        StartLine = provenance.LegacyStartLine,
                        EndLine = provenance.LegacyEndLine,
                        SourceLocation = provenance.Location,
                        SourceLocationVersion = SourceLocationSchema.CurrentVersion,
                    });
                }
                // The buffer restarts after the split block; its line range must not leak into the next chunk.
                bufferStartLine = null;
                bufferEndLine = null;
                continue;
            }

            int currentTokens = buffer.Length > 0 ? _textChunker.CountTokens(buffer.ToString()) : 0;
            if (currentTokens + blockTokens > opts.MaxTokens && buffer.Length > 0)
            {
                FlushBuffer();
                bufferSection = currentSection;
                bufferStartLine = block.StartLine;
                bufferEndLine = block.EndLine;
            }

            if (buffer.Length == 0)
            {
                bufferSection = currentSection;
                bufferStartLine = block.StartLine;
                bufferEndLine = block.EndLine;
            }
            else
            {
                buffer.AppendLine();
                buffer.AppendLine();
            }
            AppendBlock(block, blockText);

            int totalTokens = _textChunker.CountTokens(buffer.ToString());
            if (totalTokens >= opts.TargetTokens)
                FlushBuffer();
        }

        FlushBuffer();
        // Write back the updated index to the ref parameter
        chunkIndex = localChunkIndex;
        return chunks;
    }

    private static int CountNewlines(StringBuilder buffer)
    {
        int count = 0;
        foreach (ReadOnlyMemory<char> chunk in buffer.GetChunks())
            count += chunk.Span.Count('\n');
        return count;
    }

    private static int CountNewlinesIn(string text) => text.AsSpan().Count('\n');

    private static int LeadingNewlines(string raw)
    {
        int count = 0;
        for (int i = 0; i < raw.Length && char.IsWhiteSpace(raw[i]); i++)
            if (raw[i] == '\n') count++;
        return count;
    }
}

/// <summary>
/// Source provenance of one chunk, computed only from the blocks whose text the chunk contains.
/// Pages, slides and worksheets come from the blocks themselves (a chunk never crosses a page,
/// slide or worksheet boundary); line and row ranges come from verified block line maps or block
/// line ranges; heading paths and anchors come from the block where the chunk starts.
/// </summary>
internal sealed record ChunkProvenance(
    DocumentSourceLocation? Location,
    IReadOnlyList<SourceLineSpan>? Spans,
    int? LegacyStartLine,
    int? LegacyEndLine)
{
    public static ChunkProvenance FromBlocks(IReadOnlyList<(ExtractedBlock Block, int Line)> blocks, int leadingNewlines, int contentLineCount, bool web)
    {
        Accumulator acc = new(web);
        List<SourceLineSpan> spans = [];
        bool spansValid = true;
        foreach ((ExtractedBlock block, int bufferLine) in blocks)
        {
            acc.AddBlock(block);
            int contentLine = bufferLine - leadingNewlines;
            BlockLineMap? map = block.LineMap;
            if (map == null)
            {
                acc.AddLines(block.StartLine, block.EndLine);
                continue;
            }
            for (int i = 0; i < map.Positions.Count; i++)
            {
                int position = map.Positions[i];
                if (position <= 0) continue;
                acc.AddPosition(position, map.FirstColumns?[i] ?? 0, map.LastColumns?[i] ?? 0);
                if (!map.Verbatim || !spansValid) continue;
                int line = contentLine + i;
                if (line < 0 || line >= contentLineCount) { spansValid = false; continue; }
                if (spans.Count > 0 && spans[^1] is var last && last.ContentLine + last.LineCount == line && last.SourceStart + last.LineCount == position)
                    spans[^1] = last with { LineCount = last.LineCount + 1 };
                else
                    spans.Add(new SourceLineSpan(line, 1, position));
            }
        }
        bool keepSpans = spansValid && spans.Count is > 0 and <= SourceLineSpan.MaxSpans;
        return acc.Build(keepSpans ? spans : null);
    }

    /// <summary>Provenance of a sub-chunk covering block text [start, end).</summary>
    public static ChunkProvenance FromBlockRange(ExtractedBlock block, int start, int end, bool web)
    {
        Accumulator acc = new(web);
        acc.AddBlock(block);
        if (block.LineMap is { } map && start >= 0 && end > start && end <= block.Text.Length)
        {
            int firstLine = block.Text.AsSpan(0, start).Count('\n');
            int lastLine = block.Text.AsSpan(0, end - 1).Count('\n');
            for (int i = firstLine; i <= lastLine && i < map.Positions.Count; i++)
                if (map.Positions[i] > 0)
                    acc.AddPosition(map.Positions[i], map.FirstColumns?[i] ?? 0, map.LastColumns?[i] ?? 0);
        }
        // Without a line map the sub-range cannot be located more precisely than the page, slide or sheet.
        return acc.Build(null);
    }

    private sealed class Accumulator(bool web)
    {
        private int? _startPage, _endPage, _startSlide, _endSlide;
        private string? _pageLabel, _slideTitle, _sheet;
        private bool _anyContent, _allNotes = true;
        private int? _first, _last, _firstColumn, _lastColumn;
        private IReadOnlyList<string>? _headings;
        private string? _anchor;
        private bool _headingTaken;

        public void AddBlock(ExtractedBlock block)
        {
            if (block.PageNumber is int page)
            {
                _startPage = _startPage is int sp ? Math.Min(sp, page) : page;
                _endPage = _endPage is int ep ? Math.Max(ep, page) : page;
                _pageLabel ??= block.PageLabel;
            }
            if (block.SlideNumber is int slide)
            {
                _startSlide = _startSlide is int ss ? Math.Min(ss, slide) : slide;
                _endSlide = _endSlide is int es ? Math.Max(es, slide) : slide;
                _slideTitle ??= block.SlideTitle;
            }
            _sheet ??= block.SheetName;
            if (block.Type != BlockType.Heading)
            {
                _anyContent = true;
                _allNotes &= block.IsSpeakerNotes;
            }
            if (!_headingTaken)
            {
                _headingTaken = true;
                _headings = block.HeadingPath;
                _anchor = block.Anchor;
            }
        }

        public void AddLines(int? start, int? end)
        {
            if (start is not int s || s < 1) return;
            int e = end is int x && x >= s ? x : s;
            _first = _first is int f ? Math.Min(f, s) : s;
            _last = _last is int l ? Math.Max(l, e) : e;
        }

        public void AddPosition(int position, int firstColumn, int lastColumn)
        {
            AddLines(position, position);
            if (firstColumn > 0) _firstColumn = _firstColumn is int fc ? Math.Min(fc, firstColumn) : firstColumn;
            if (lastColumn > 0) _lastColumn = _lastColumn is int lc ? Math.Max(lc, lastColumn) : lastColumn;
        }

        public ChunkProvenance Build(IReadOnlyList<SourceLineSpan>? spans)
        {
            bool sheet = _sheet != null;
            DocumentSourceLocation? location = new DocumentSourceLocation
            {
                StartPage = _startPage,
                EndPage = _endPage,
                // A printed label describes a single page; it is dropped for page ranges.
                PageLabel = _startPage == _endPage ? _pageLabel : null,
                StartSlide = _startSlide,
                EndSlide = _endSlide,
                SlideTitle = _startSlide == _endSlide ? _slideTitle : null,
                SpeakerNotes = _anyContent && _allNotes && _startSlide != null ? true : null,
                SheetName = _sheet,
                StartRow = sheet ? _first : null,
                EndRow = sheet ? _last : null,
                StartColumn = sheet ? _firstColumn : null,
                EndColumn = sheet ? _lastColumn : null,
                StartLine = sheet ? null : _first,
                EndLine = sheet ? null : _last,
                HeadingPath = _headings,
                Anchor = _anchor,
                Kind = _anchor != null || (_headings != null && web) ? SourceLocationKind.WebSection : SourceLocationKind.Unknown,
            }.Validate();
            return new ChunkProvenance(location, location == null ? null : spans,
                sheet ? null : _first, sheet ? null : _last);
        }

    }
}
