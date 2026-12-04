using System.Buffers.Binary;
using System.Text;
using Lantern.Core.Extraction;
using Lantern.Core.Search;
using Lantern.Infrastructure.Extraction;
using Lantern.Infrastructure.Search;
using Microsoft.Extensions.Options;
using OpenMcdf;

namespace Lantern.IntegrationTests.SourceLocations;

/// <summary>Chunking regression tests: provenance follows exactly the text each chunk contains.</summary>
[Trait("Category", "Component")]
public sealed class ChunkProvenanceTests
{
    private static IReadOnlyList<SearchChunk> Chunk(IReadOnlyList<ExtractedBlock> blocks, ChunkingOptions? options = null, string sourceType = "file")
    {
        IOptions<ChunkingOptions> opts = Options.Create(options ?? new ChunkingOptions());
        return new StructureAwareChunker(new TextChunkingService(opts), opts).Chunk("doc", "Title", "file:///x", ".txt", "src", sourceType, blocks);
    }

    private static ExtractedBlock Lines(string text, int start) =>
        new(BlockType.PlainText, text, StartLine: start, EndLine: start + BlockLineMap.CountLines(text) - 1,
            LineMap: BlockLineMap.Contiguous(start, BlockLineMap.CountLines(text)));

    [Fact]
    public void CombinedBlocksKeepDiscontinuousSpansInsteadOfOneMisleadingRange()
    {
        // Two blocks from lines 10–11 and 40–41 end up in one chunk.
        IReadOnlyList<SearchChunk> chunks = Chunk([Lines("a\nb", 10), Lines("c\nd", 40)]);
        SearchChunk chunk = Assert.Single(chunks);
        Assert.Equal((10, 41), (chunk.SourceLocation!.StartLine, chunk.SourceLocation.EndLine));
        IReadOnlyList<SourceLineSpan> spans = SourceLineSpan.Unpack(chunk.SourceSpans, chunk.Content.Split('\n').Length)!;
        Assert.Equal([new SourceLineSpan(0, 2, 10), new SourceLineSpan(3, 2, 40)], spans);
        Assert.Equal([10, 11, null, 40, 41], SourceLineSpan.ToLineNumbers(spans, 5));
    }

    [Fact]
    public void EachChunkGetsTheLocationOfItsOwnBlocksNotTheFirstOrLastBlockOfTheDocument()
    {
        // Small chunk sizes force one chunk per block.
        ChunkingOptions small = new() { TargetTokens = 2, MaxTokens = 4 };
        IReadOnlyList<SearchChunk> chunks = Chunk([Lines("alpha block", 3), Lines("beta block", 7), Lines("gamma block", 12)], small);
        Assert.Equal([3, 7, 12], chunks.Select(c => c.SourceLocation!.StartLine!.Value));
        Assert.Equal([3, 7, 12], chunks.Select(c => c.StartLine!.Value));
    }

    [Fact]
    public void PagesAndSlidesAreChunkBoundariesSoEveryChunkHasOnePage()
    {
        ExtractedBlock[] blocks =
        [
            new(BlockType.Paragraph, "end of page nine", PageNumber: 9),
            new(BlockType.Paragraph, "start of page ten", PageNumber: 10),
        ];
        IReadOnlyList<SearchChunk> chunks = Chunk(blocks);
        Assert.Equal([9, 10], chunks.Select(c => c.SourceLocation!.StartPage!.Value));
        Assert.All(chunks, c => Assert.Equal(c.SourceLocation!.StartPage, c.SourceLocation.EndPage));
    }

    [Fact]
    public void OversizedBlocksAreSplitWithAccurateLineRangesFromOffsets()
    {
        // 40 lines of ~30 characters; with MaxTokens 60 (≈180 characters) the block is split.
        string text = string.Join("\n", Enumerable.Range(0, 40).Select(i => $"line {i + 100:000} with some text."));
        ChunkingOptions small = new() { TargetTokens = 40, MaxTokens = 60 };
        IReadOnlyList<SearchChunk> chunks = Chunk([Lines(text, 100)], small);
        Assert.True(chunks.Count > 1);
        foreach (SearchChunk chunk in chunks)
        {
            // Each piece's range covers exactly the line numbers written inside its own text.
            int[] written = System.Text.RegularExpressions.Regex.Matches(chunk.Content, @"line (\d{3})").Select(m => int.Parse(m.Groups[1].Value)).ToArray();
            Assert.Equal((written.Min(), written.Max()), (chunk.SourceLocation!.StartLine!.Value, chunk.SourceLocation.EndLine!.Value));
            Assert.Null(chunk.SourceSpans); // joined text is not verbatim: no line gutter, only the range
        }
    }

    [Fact]
    public void ChunkTextAndIdentityDoNotDependOnLocationMetadata()
    {
        ExtractedBlock plain = new(BlockType.PlainText, "same text");
        ExtractedBlock located = Lines("same text", 50) with { HeadingPath = ["H"], PageLabel = "iv" };
        SearchChunk a = Assert.Single(Chunk([plain]));
        SearchChunk b = Assert.Single(Chunk([located]));
        Assert.Equal((a.Id, a.Content, a.SectionTitle, a.Title), (b.Id, b.Content, b.SectionTitle, b.Title));
    }

    [Fact]
    public void WorksheetTransitionsStartNewChunksWithTheirOwnSheet()
    {
        ExtractedBlock[] blocks =
        [
            new(BlockType.Table, "r1", SheetName: "One", LineMap: new BlockLineMap([1], [1], [1])),
            new(BlockType.Table, "r5", SheetName: "Two", LineMap: new BlockLineMap([5], [2], [3])),
        ];
        IReadOnlyList<SearchChunk> chunks = Chunk(blocks);
        Assert.Equal(["One · A1", "Two · B5:C5"], chunks.Select(c => c.SourceLocation!.ToLabel()!));
    }

    [Fact]
    public void SpeakerNotesAreMarkedOnlyWhenTheWholePassageIsNotes()
    {
        IReadOnlyList<SearchChunk> mixed = Chunk([
            new(BlockType.Paragraph, "slide text", SlideNumber: 3),
            new(BlockType.Paragraph, "note text", SlideNumber: 3, IsSpeakerNotes: true)]);
        Assert.Null(Assert.Single(mixed).SourceLocation!.SpeakerNotes);
        IReadOnlyList<SearchChunk> notes = Chunk([new(BlockType.Paragraph, "note text", SlideNumber: 3, IsSpeakerNotes: true)]);
        Assert.True(Assert.Single(notes).SourceLocation!.SpeakerNotes);
    }

    [Fact]
    public void BlocksWithoutLocationsProduceNoLocation()
    {
        SearchChunk chunk = Assert.Single(Chunk([new(BlockType.Paragraph, "no provenance")]));
        Assert.Null(chunk.SourceLocation);
        Assert.Equal(SourceLocationSchema.CurrentVersion, chunk.SourceLocationVersion);
    }
}

/// <summary>Legacy .ppt presentation order from the persist directory ([MS-PPT]).</summary>
[Trait("Category", "Component")]
public sealed class PptSlideOrderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lantern-ppt-order-" + Guid.NewGuid().ToString("N"));
    public PptSlideOrderTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private static byte[] Record(ushort type, byte[] body, bool container, ushort instance = 0)
    {
        byte[] bytes = new byte[8 + body.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, (ushort)((instance << 4) | (container ? 0x0F : 0)));
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(2), type);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), (uint)body.Length);
        body.CopyTo(bytes, 8);
        return bytes;
    }

    private static byte[] U32(params uint[] values)
    {
        byte[] b = new byte[values.Length * 4];
        for (int i = 0; i < values.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(i * 4), values[i]);
        return b;
    }

    private static byte[] Slide(string text) => Record(0x03EE, Record(0x0FA0, Encoding.Unicode.GetBytes(text), false), true);

    /// <summary>
    /// Stream layout: [slide "second" (persist 3)] [slide "first" (persist 2)] [Document (persist 1)
    /// whose slide list says persist 2, then 3] [PersistDirectory] [UserEdit]. Record order is the
    /// reverse of presentation order.
    /// </summary>
    private string BuildPpt()
    {
        List<byte> stream = [];
        int secondOffset = stream.Count; stream.AddRange(Slide("second slide text"));
        int firstOffset = stream.Count; stream.AddRange(Slide("first slide text"));
        byte[] slideList = [.. Record(0x03F3, U32(2, 0, 0, 0, 0), false), .. Record(0x03F3, U32(3, 0, 0, 0, 0), false)];
        int documentOffset = stream.Count; stream.AddRange(Record(0x03E8, Record(0x0FF0, slideList, true, instance: 0), true));
        int directoryOffset = stream.Count;
        stream.AddRange(Record(0x1772, U32((3u << 20) | 1u, (uint)documentOffset, (uint)firstOffset, (uint)secondOffset), false));
        int editOffset = stream.Count;
        stream.AddRange(Record(0x0FF5, U32(0, 0, 0, (uint)directoryOffset, 1, 4, 0), false)); // lastSlideId, ver, lastEdit=0, dir, docPersistId=1

        string path = Path.Combine(_dir, "order.ppt");
        using RootStorage storage = RootStorage.Create(path);
        using (CfbStream doc = storage.CreateStream("PowerPoint Document")) doc.Write(stream.ToArray());
        byte[] currentUser = Record(0x0FF6, U32(20, 0xE391C05F, (uint)editOffset, 0, 0), false);
        using (CfbStream user = storage.CreateStream("Current User")) user.Write(currentUser);
        return path;
    }

    [Fact]
    public async Task SlideNumbersFollowThePresentationSlideListNotRecordOrder()
    {
        ExtractedDocument doc = await new PptExtractor().ExtractAsync(DocumentInput.FromFile(BuildPpt()));
        Assert.Equal(1, Assert.Single(doc.Blocks, b => b.Text == "first slide text").SlideNumber);
        Assert.Equal(2, Assert.Single(doc.Blocks, b => b.Text == "second slide text").SlideNumber);
    }

    [Fact]
    public async Task WithoutAPersistDirectoryTheStreamOrderFallbackIsUsed()
    {
        // Fixtures without a Current User stream keep the pre-UX-6 numbering (stream order).
        string path = Path.Combine(_dir, "plain.ppt");
        using (RootStorage storage = RootStorage.Create(path))
        using (CfbStream doc = storage.CreateStream("PowerPoint Document"))
            doc.Write([.. Slide("a"), .. Slide("b")]);
        ExtractedDocument result = await new PptExtractor().ExtractAsync(DocumentInput.FromFile(path));
        Assert.Equal([1, 2], result.Blocks.Select(b => b.SlideNumber!.Value));
    }
}
