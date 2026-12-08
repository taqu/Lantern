namespace Lantern.Core.DocumentPreview;

/// <summary>Extension-based preview format classification.</summary>
public static class PreviewFormats
{
    // Raster images the browser can render natively. SVG is deliberately excluded: it is active
    // content and must never be rendered from the Lantern origin.
    private static readonly HashSet<string> NativeImages = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".webp"
    };

    private static readonly HashSet<string> SourceCode = new(StringComparer.OrdinalIgnoreCase)
    {
        ".c", ".h", ".cc", ".cpp", ".cxx", ".hpp", ".hxx", ".inl",
        ".cs", ".fs", ".vb",
        ".hlsl", ".hlsli", ".fx", ".fxh", ".glsl", ".vert", ".frag", ".geom", ".comp", ".tesc", ".tese", ".shader", ".usf", ".ush", ".metal", ".wgsl",
        ".rs", ".go", ".py", ".pyi", ".java", ".kt", ".kts", ".scala", ".swift", ".m", ".mm",
        ".js", ".jsx", ".mjs", ".cjs", ".ts", ".tsx",
        ".css", ".scss", ".sass", ".less",
        ".json", ".jsonl", ".ndjson", ".xml", ".yaml", ".yml", ".toml", ".ini",
        ".csproj", ".fsproj", ".vbproj", ".sln", ".slnx", ".props", ".targets",
        ".sh", ".bash", ".ps1", ".psm1", ".bat", ".cmd", ".sql", ".lua", ".rb", ".php", ".pl", ".r",
        ".cmake", ".mk", ".gradle"
    };

    private static readonly HashSet<string> Tabular = new(StringComparer.OrdinalIgnoreCase)
    {
        ".xls", ".xlsx", ".ods", ".ots", ".csv", ".tsv"
    };

    public static bool IsPdf(string? extension) =>
        string.Equals(extension, ".pdf", StringComparison.OrdinalIgnoreCase);

    public static bool IsNativeImage(string? extension) =>
        extension != null && NativeImages.Contains(extension);

    public static bool IsNativeCandidate(string? extension) => IsPdf(extension) || IsNativeImage(extension);

    public static bool IsSourceCode(string? extension) =>
        extension != null && SourceCode.Contains(extension);

    public static bool IsTabular(string? extension) =>
        extension != null && Tabular.Contains(extension);

    /// <summary>Whether extracted text should keep whitespace and use a monospace font.</summary>
    public static bool UsesMonospace(string? extension) => IsSourceCode(extension) || IsTabular(extension);
}
