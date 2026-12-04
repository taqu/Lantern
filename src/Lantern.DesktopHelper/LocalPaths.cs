namespace Lantern.DesktopHelper;

/// <summary>Path semantics of the machine the Helper runs on.</summary>
public enum PathPlatform { Windows, Unix }

/// <summary>
/// Maps a server-side source (root ID + '/'-separated relative path) onto an explicitly approved
/// local root. All checks are textual and happen before the filesystem is touched, so an
/// unapproved location (including an unapproved UNC host) is never probed. The resulting path is
/// built component by component below the root — never by string replacement — and every
/// component is validated with the client platform's rules.
/// </summary>
public static class LocalPaths
{
    public static PathPlatform Host => OperatingSystem.IsWindows() ? PathPlatform.Windows : PathPlatform.Unix;

    private static readonly HashSet<string> WindowsReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$", "CLOCK$",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³",
    };

    public static bool IsNetworkRoot(string root, PathPlatform platform) =>
        platform == PathPlatform.Windows && (root.StartsWith(@"\\", StringComparison.Ordinal) || root.StartsWith("//", StringComparison.Ordinal));

    /// <summary>Validates a configured local root: absolute, canonical-looking, no device namespace, network roots only when approved.</summary>
    public static string? ValidateRoot(string? root, PathPlatform platform, bool allowNetwork)
    {
        if (string.IsNullOrWhiteSpace(root) || root.Length > 1024 || root.Any(char.IsControl)) return "Local root must be an absolute folder path.";
        if (platform == PathPlatform.Windows)
        {
            string r = root.Replace('/', '\\');
            if (r.StartsWith(@"\\?\", StringComparison.Ordinal) || r.StartsWith(@"\\.\", StringComparison.Ordinal)) return "Device and long-path namespaces are not supported as roots.";
            bool drive = r.Length >= 3 && char.IsAsciiLetter(r[0]) && r[1] == ':' && r[2] == '\\';
            bool unc = r.StartsWith(@"\\", StringComparison.Ordinal);
            if (!drive && !unc) return "Local root must be a drive path (D:\\Projects) or a UNC share (\\\\server\\share).";
            if (unc)
            {
                if (!allowNetwork) return "UNC roots must be approved explicitly with --allow-network.";
                string[] parts = r[2..].TrimEnd('\\').Split('\\');
                if (parts.Length < 2 || parts.Any(p => p.Length == 0)) return "A UNC root needs at least \\\\server\\share.";
                if (parts.Skip(2).Any(p => !IsValidComponent(p, platform))) return "Invalid folder name in local root.";
            }
            else if (r[3..].TrimEnd('\\') is { Length: > 0 } rest && rest.Split('\\').Any(p => !IsValidComponent(p, platform)))
                return "Invalid folder name in local root.";
            return null;
        }
        if (!root.StartsWith('/')) return "Local root must be an absolute path.";
        if (root.Split('/', StringSplitOptions.RemoveEmptyEntries).Any(p => !IsValidComponent(p, platform))) return "Invalid folder name in local root.";
        return null;
    }

    /// <summary>Whether one relative-path component is a plain file or folder name on the platform.</summary>
    public static bool IsValidComponent(string name, PathPlatform platform)
    {
        if (name.Length is 0 or > 255 || name is "." or "..") return false;
        if (name.Any(c => c == '\0' || c == '/' || char.IsControl(c))) return false;
        if (platform == PathPlatform.Unix) return true;
        // Windows: invalid characters (':' also blocks alternate data streams), trailing dots or
        // spaces (silently stripped by Win32), and reserved device names with or without extension.
        if (name.IndexOfAny(['<', '>', ':', '"', '\\', '|', '?', '*']) >= 0) return false;
        if (name.EndsWith('.') || name.EndsWith(' ')) return false;
        string stem = name.Split('.')[0].TrimEnd(' ');
        return !WindowsReservedNames.Contains(stem);
    }

    /// <summary>
    /// Builds the local path for <paramref name="components"/> below <paramref name="root"/> and checks
    /// containment with a separator boundary (D:\Docs never contains D:\DocsBackup), using
    /// case-insensitive comparison on Windows and ordinal comparison on Linux.
    /// </summary>
    public static (string? Path, string? Error) Resolve(string root, IReadOnlyList<string> components, PathPlatform platform)
    {
        char sep = platform == PathPlatform.Windows ? '\\' : '/';
        string normalizedRoot = platform == PathPlatform.Windows ? root.Replace('/', '\\') : root;
        normalizedRoot = normalizedRoot.Length > 1 ? normalizedRoot.TrimEnd(sep) : normalizedRoot;
        if (normalizedRoot.Length == 2 && normalizedRoot[1] == ':') normalizedRoot += sep; // "D:" → "D:\"
        if (components.Count == 0) return (null, "Empty relative path.");
        foreach (string component in components)
            if (!IsValidComponent(component, platform))
                return (null, "The file name cannot be used safely on this computer.");

        string prefix = normalizedRoot.EndsWith(sep) ? normalizedRoot : normalizedRoot + sep;
        string path = prefix + string.Join(sep, components);
        StringComparison comparison = platform == PathPlatform.Windows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!path.StartsWith(prefix, comparison) || path.Length <= prefix.Length) return (null, "Resolved path is outside the approved root.");
        if (path.Length > 32_000) return (null, "Path is too long.");
        return (path, null);
    }
}

/// <summary>Filesystem checks on an already textually validated path.</summary>
public interface IFileSystemProbe
{
    /// <summary>Returns null when <paramref name="target"/> is a regular file reached from <paramref name="root"/> without links; otherwise an error.</summary>
    string? ValidateTarget(string root, string target);
    (DateTimeOffset LastWriteTimeUtc, long Size)? Revision(string target);
    /// <summary>The first bytes of the file, for content checks.</summary>
    byte[] ReadHeader(string target, int count);
}

public sealed class FileSystemProbe : IFileSystemProbe
{
    public string? ValidateTarget(string root, string target)
    {
        try
        {
            if (!Directory.Exists(root)) return "The approved local root is not available.";
            FileInfo file = new(target);
            if (!file.Exists) return Directory.Exists(target) ? "The target is a folder, not a file." : "The file does not exist on this computer.";
            if ((file.Attributes & (FileAttributes.Device | FileAttributes.Directory)) != 0) return "The target is not a regular file.";
            // Walk from the target up to (but excluding) the approved root: any symbolic link,
            // junction or other reparse point could redirect outside the root.
            string rootTrimmed = Path.TrimEndingDirectorySeparator(root);
            FileSystemInfo? current = file;
            while (current != null && Path.TrimEndingDirectorySeparator(current.FullName).Length > rootTrimmed.Length)
            {
                if (current.LinkTarget != null || (current.Attributes & FileAttributes.ReparsePoint) != 0)
                    return "The path contains a symbolic link, junction or reparse point.";
                current = current is FileInfo f ? f.Directory : ((DirectoryInfo)current).Parent;
            }
            if (!OperatingSystem.IsWindows() && !IsRegularUnixFile(target)) return "The target is not a regular file.";
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return "The file cannot be accessed with your permissions.";
        }
    }

    // .NET reports FIFOs, sockets and device nodes as files on Unix, and opening a FIFO would block,
    // so the file type is read with coreutils stat (absolute path, structured arguments, no shell).
    private static bool IsRegularUnixFile(string path)
    {
        const string stat = "/usr/bin/stat";
        if (!File.Exists(stat)) return false;
        System.Diagnostics.ProcessStartInfo info = new(stat) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        info.ArgumentList.Add("--format=%F");
        info.ArgumentList.Add("--");
        info.ArgumentList.Add(path);
        using System.Diagnostics.Process? process = System.Diagnostics.Process.Start(info);
        if (process == null) return false;
        string output = process.StandardOutput.ReadToEnd().Trim();
        if (!process.WaitForExit(5000)) { try { process.Kill(); } catch { } return false; }
        return process.ExitCode == 0 && output is "regular file" or "regular empty file";
    }

    public (DateTimeOffset LastWriteTimeUtc, long Size)? Revision(string target)
    {
        try
        {
            FileInfo info = new(target);
            return (new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero), info.Length);
        }
        catch { return null; }
    }

    public byte[] ReadHeader(string target, int count)
    {
        using FileStream stream = File.OpenRead(target);
        byte[] buffer = new byte[count];
        int read = stream.ReadAtLeast(buffer, count, throwOnEndOfStream: false);
        return buffer[..read];
    }
}
