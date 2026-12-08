using Lantern.DesktopProtocol;

namespace Lantern.DesktopHelper;

/// <summary>
/// Which files each operation may act on. Default-application activation is limited to a
/// conservative document allowlist; executables, scripts, shortcuts, installers and other active
/// content are never opened through file associations, and files whose first bytes are an
/// executable image or a script interpreter line are rejected even with an allowed extension.
/// Macro-enabled Office formats are not opened by the initial release.
/// </summary>
public static class LaunchPolicy
{
    public static IReadOnlySet<string> DocumentExtensions => DesktopFileTypes.DocumentExtensions;
    public static IReadOnlySet<string> EditorExtensions => DesktopFileTypes.EditorExtensions;
    public static IReadOnlySet<string> BlockedForDefaultApplication => DesktopFileTypes.BlockedForDefaultApplication;

    public static string? CheckExtension(DesktopLaunchOperation operation, string path)
    {
        string extension = Path.GetExtension(path);
        return operation switch
        {
            DesktopLaunchOperation.OpenOriginal when BlockedForDefaultApplication.Contains(extension) || !DocumentExtensions.Contains(extension)
                => "This file type is not opened by the Desktop Helper. Use Reveal in Folder or Copy Path.",
            DesktopLaunchOperation.OpenInEditor when !EditorExtensions.Contains(extension)
                => "This file type is not opened in the editor.",
            _ => null,
        };
    }

    /// <summary>Rejects executable images (PE "MZ", ELF) and interpreter scripts ("#!") disguised as documents.</summary>
    public static string? CheckContent(ReadOnlySpan<byte> header)
    {
        if (header.Length >= 2 && header[0] == (byte)'M' && header[1] == (byte)'Z') return "The file contains an executable program.";
        if (header.Length >= 4 && header[0] == 0x7F && header[1] == (byte)'E' && header[2] == (byte)'L' && header[3] == (byte)'F') return "The file contains an executable program.";
        if (header.Length >= 2 && header[0] == (byte)'#' && header[1] == (byte)'!') return "The file is a script.";
        return null;
    }
}

/// <summary>
/// Visual Studio Code adapter. The executable is configured locally (never supplied by a server);
/// on Windows it must be Code.exe itself — the code.cmd wrapper would run through cmd.exe — and on
/// Linux the installed code launcher. Arguments use the documented <c>--goto file:line</c> form and
/// are passed as an argument vector, never as a command string.
/// </summary>
public static class VisualStudioCode
{
    private static readonly string[] WindowsNames = ["Code.exe", "Code - Insiders.exe"];
    private static readonly string[] LinuxNames = ["code", "code-insiders"];

    public static string? ValidateExecutable(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) return "The VS Code path must be an absolute path.";
        string name = Path.GetFileName(path);
        bool allowed = OperatingSystem.IsWindows()
            ? WindowsNames.Contains(name, StringComparer.OrdinalIgnoreCase)
            : LinuxNames.Contains(name, StringComparer.Ordinal);
        if (!allowed) return OperatingSystem.IsWindows()
            ? "Use the VS Code program file Code.exe (not code.cmd)."
            : "Use the VS Code launcher named 'code'.";
        return null;
    }

    /// <summary>Exact argument vector for opening <paramref name="path"/> at an optional one-based line.</summary>
    public static IReadOnlyList<string> Arguments(string path, int? line)
    {
        if (line is int l && l >= 1) return ["--goto", $"{path}:{l}"];
        // Absolute paths never start with "-", so the path cannot be read as an option.
        return [path];
    }
}
