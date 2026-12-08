namespace Lantern.Core.DocumentAccess;

public static class InlineContentTypes
{
    private static readonly Dictionary<string, string> InlineMap = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"]  = "application/pdf",
        [".png"]  = "image/png",
        [".jpg"]  = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".gif"]  = "image/gif",
        [".webp"] = "image/webp",
        [".txt"]  = "text/plain; charset=utf-8",
        [".md"]   = "text/plain; charset=utf-8",
        [".c"]    = "text/plain; charset=utf-8",
        [".cpp"]  = "text/plain; charset=utf-8",
        [".h"]    = "text/plain; charset=utf-8",
        [".hpp"]  = "text/plain; charset=utf-8",
        [".cs"]   = "text/plain; charset=utf-8",
        [".hlsl"] = "text/plain; charset=utf-8",
        [".glsl"] = "text/plain; charset=utf-8",
        [".py"]   = "text/plain; charset=utf-8",
        [".rs"]   = "text/plain; charset=utf-8",
        [".go"]   = "text/plain; charset=utf-8",
        [".java"] = "text/plain; charset=utf-8",
        [".js"]   = "text/plain; charset=utf-8",
        [".ts"]   = "text/plain; charset=utf-8",
    };

    public static bool IsInline(string? extension) =>
        extension != null && InlineMap.ContainsKey(extension);

    public static string? GetContentType(string? extension) =>
        extension != null && InlineMap.TryGetValue(extension, out string? ct) ? ct : null;
}
