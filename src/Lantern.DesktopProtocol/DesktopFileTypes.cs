namespace Lantern.DesktopProtocol;

/// <summary>
/// File types per operation. The Desktop Helper enforces these; the server uses them only to
/// decide which actions to offer (a presentation hint, never an authorization).
/// </summary>
public static class DesktopFileTypes
{
    public static readonly IReadOnlySet<string> DocumentExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".odt", ".ods", ".odp",
        ".txt", ".md", ".markdown", ".csv", ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp",
    };

    /// <summary>Text and source files that may be opened in the configured editor (which never executes them).</summary>
    public static readonly IReadOnlySet<string> EditorExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".c", ".h", ".cc", ".cpp", ".cxx", ".hpp", ".hxx", ".inl", ".cs", ".fs", ".vb", ".hlsl", ".hlsli", ".glsl", ".vert", ".frag",
        ".comp", ".fx", ".fxh", ".shader", ".cginc", ".usf", ".ush", ".metal", ".wgsl", ".rs", ".go", ".py", ".pyi", ".java", ".kt",
        ".kts", ".scala", ".swift", ".m", ".mm", ".js", ".mjs", ".cjs", ".jsx", ".ts", ".tsx", ".json", ".jsonc", ".xml", ".xaml",
        ".yaml", ".yml", ".toml", ".ini", ".cfg", ".conf", ".css", ".scss", ".less", ".html", ".htm", ".sql", ".lua", ".rb", ".php",
        ".sh", ".bash", ".ps1", ".psm1", ".bat", ".cmd", ".cmake", ".gradle", ".csproj", ".props", ".targets", ".sln", ".md",
        ".markdown", ".txt", ".log", ".csv",
    };

    /// <summary>Never opened through a default application, whatever the configuration.</summary>
    public static readonly IReadOnlySet<string> BlockedForDefaultApplication = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".com", ".bat", ".cmd", ".ps1", ".psm1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".msi", ".msp", ".scr",
        ".pif", ".lnk", ".url", ".desktop", ".sh", ".bash", ".appimage", ".run", ".jar", ".hta", ".cpl", ".reg", ".application",
        ".docm", ".xlsm", ".pptm", ".dotm", ".xltm", ".potm", ".ppsm", ".ppsx", ".pps", ".dll", ".sys", ".so",
    };

    public static bool CanOpenOriginal(string? extension) =>
        extension != null && DocumentExtensions.Contains(extension) && !BlockedForDefaultApplication.Contains(extension);

    public static bool CanOpenInEditor(string? extension) => extension != null && EditorExtensions.Contains(extension);
}
