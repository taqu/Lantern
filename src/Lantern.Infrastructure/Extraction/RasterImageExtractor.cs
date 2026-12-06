using Lantern.Core.Extraction;

namespace Lantern.Infrastructure.Extraction;

public sealed class RasterImageExtractor : IDocumentExtractor
{
    public bool CanExtract(DocFormat format) => format == DocFormat.RasterImage;

    public async Task<ExtractedDocument> ExtractAsync(DocumentInput input, CancellationToken cancellationToken = default)
    {
        string path = input.FilePath ?? throw new ArgumentException("A raster image requires a file path.");
        using FileStream stream = File.OpenRead(path);
        byte[] header = new byte[12];
        int count = await stream.ReadAtLeastAsync(header, header.Length, false, cancellationToken);
        if (!HasImageSignature(header.AsSpan(0, count), Path.GetExtension(path).ToLowerInvariant()))
            throw new NotSupportedException("The file signature does not match its raster image extension.");

        return new ExtractedDocument
        {
            Title = Path.GetFileName(path),
            Blocks = [],
            Metadata = new ExtractedDocumentMetadata(Format: DocFormat.RasterImage)
        };
    }

    private static bool HasImageSignature(ReadOnlySpan<byte> header, string extension) => extension switch
    {
        ".png" => header.StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }),
        ".jpg" or ".jpeg" => header.StartsWith(new byte[] { 0xFF, 0xD8, 0xFF }),
        ".gif" => header.StartsWith("GIF87a"u8) || header.StartsWith("GIF89a"u8),
        ".webp" => header.Length >= 12 && header.StartsWith("RIFF"u8) && header[8..].StartsWith("WEBP"u8),
        _ => false
    };
}
