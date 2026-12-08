using System.Diagnostics;
using System.Net;
using System.Text;

namespace Lantern.DesktopHelper.Platform;

/// <summary>Runs fixed system tools by absolute path with an argument vector; never through a shell.</summary>
public static class SystemTools
{
    private static readonly string[] TrustedDirectories = ["/usr/bin", "/bin", "/usr/local/bin"];

    public static string? Find(string name)
    {
        foreach (string dir in TrustedDirectories)
        {
            string candidate = Path.Combine(dir, name);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    /// <summary>Starts the tool and, when <paramref name="wait"/> is set, waits up to the timeout for its exit code.</summary>
    public static int? Run(string executable, IEnumerable<string> arguments, TimeSpan? wait, IDictionary<string, string?>? environment = null)
    {
        ProcessStartInfo info = new(executable) { UseShellExecute = false, RedirectStandardOutput = wait != null, RedirectStandardError = wait != null, RedirectStandardInput = false };
        foreach (string argument in arguments) info.ArgumentList.Add(argument);
        if (environment != null) foreach ((string k, string? v) in environment) info.Environment[k] = v;
        try
        {
            using Process? process = Process.Start(info);
            if (process == null) return null;
            if (wait == null) return 0;
            _ = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(wait.Value))
            {
                try { process.Kill(); } catch (InvalidOperationException) { }
                return null;
            }
            return process.ExitCode;
        }
        catch (System.ComponentModel.Win32Exception) { return null; }
    }

    public static bool HasGraphicalSession() =>
        !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")) || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"));

    /// <summary>
    /// file:// URI with every byte outside the RFC 3986 unreserved set and '/' percent-encoded,
    /// so the result never contains quotes, commas, spaces or other characters with meaning to
    /// D-Bus/GVariant text, desktop APIs or file managers.
    /// </summary>
    public static string FileUri(string absolutePath)
    {
        if (!absolutePath.StartsWith('/')) throw new ArgumentException("Absolute path required.", nameof(absolutePath));
        StringBuilder sb = new("file://");
        foreach (byte b in Encoding.UTF8.GetBytes(absolutePath))
        {
            char c = (char)b;
            if (b < 0x80 && (char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_' or '~' or '/')) sb.Append(c);
            else sb.Append('%').Append(b.ToString("X2"));
        }
        return sb.ToString();
    }
}

/// <summary>
/// Linux confirmation through zenity (GTK) or kdialog (KDE), whichever is installed. Text is passed
/// as plain text (zenity --no-markup; kdialog escaped rich text). Without a graphical session or
/// either tool, confirmation is reported unavailable and the caller fails closed.
/// </summary>
public sealed class LinuxConfirmation : IUserConfirmation
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(5);

    public ConfirmationResult Confirm(ConfirmationRequest request)
    {
        if (!SystemTools.HasGraphicalSession()) return ConfirmationResult.Unavailable;
        string body = Body(request);
        if (SystemTools.Find("zenity") is { } zenity)
        {
            int? code = SystemTools.Run(zenity,
                ["--question", "--no-markup", "--default-cancel", "--width=560", $"--title={request.Title}", $"--text={request.Question}\n\n{body}",
                 $"--ok-label={request.ConfirmLabel}", $"--cancel-label={request.CancelLabel}", "--icon-name=dialog-question"], Timeout);
            return code switch { 0 => ConfirmationResult.Confirmed, 1 => ConfirmationResult.Cancelled, null => ConfirmationResult.Unavailable, _ => ConfirmationResult.Cancelled };
        }
        if (SystemTools.Find("kdialog") is { } kdialog)
        {
            string rich = "<qt><b>" + WebUtility.HtmlEncode(request.Question) + "</b><br><br>" + WebUtility.HtmlEncode(body).Replace("\n", "<br>") + "</qt>";
            int? code = SystemTools.Run(kdialog,
                [$"--title={request.Title}", "--yes-label", request.ConfirmLabel, "--no-label", request.CancelLabel, "--warningyesno", rich], Timeout);
            return code switch { 0 => ConfirmationResult.Confirmed, 1 => ConfirmationResult.Cancelled, null => ConfirmationResult.Unavailable, _ => ConfirmationResult.Cancelled };
        }
        return ConfirmationResult.Unavailable;
    }

    internal static string Body(ConfirmationRequest request)
    {
        StringBuilder sb = new();
        foreach ((string label, string value) in request.Details) sb.Append(label).Append(": ").Append(value).Append('\n');
        foreach (string warning in request.Warnings) sb.Append('\n').Append("⚠ ").Append(warning);
        return sb.ToString().TrimEnd();
    }

    public void ShowError(string title, string message)
    {
        Console.Error.WriteLine($"{title}: {message}");
        if (!SystemTools.HasGraphicalSession()) return;
        if (SystemTools.Find("zenity") is { } zenity)
            SystemTools.Run(zenity, ["--error", "--no-markup", "--width=480", $"--title={title}", $"--text={message}"], Timeout);
        else if (SystemTools.Find("kdialog") is { } kdialog)
            SystemTools.Run(kdialog, [$"--title={title}", "--sorry", "<qt>" + WebUtility.HtmlEncode(message) + "</qt>"], Timeout);
    }
}

/// <summary>
/// Linux native operations: gio open (or xdg-open) for documents and folders, the freedesktop
/// FileManager1.ShowItems D-Bus method (via gdbus) to select a file, falling back to opening the
/// containing folder. All tools are system binaries started with argument vectors.
/// </summary>
public sealed class LinuxLauncher : INativeLauncher
{
    public LaunchAttempt OpenWithDefaultApplication(string file) => Open(file, "The default application was asked to open the file.");

    public LaunchAttempt OpenDirectory(string directory)
    {
        if (!Directory.Exists(directory)) return new(false, "The folder does not exist.");
        return Open(directory, "The file manager was asked to open the folder.");
    }

    public LaunchAttempt RevealFile(string file)
    {
        if (SystemTools.Find("gdbus") is { } gdbus)
        {
            // FileManager1 URIs are fully percent-encoded, so the GVariant text needs no further escaping.
            string uri = SystemTools.FileUri(file);
            int? code = SystemTools.Run(gdbus,
                ["call", "--session", "--dest", "org.freedesktop.FileManager1", "--object-path", "/org/freedesktop/FileManager1",
                 "--method", "org.freedesktop.FileManager1.ShowItems", $"['{uri}']", "''"], TimeSpan.FromSeconds(10));
            if (code == 0) return new(true, "The file manager was asked to show the file (FileManager1).");
        }
        LaunchAttempt folder = OpenDirectory(Path.GetDirectoryName(file)!);
        return folder.Started ? folder with { Detail = "File selection is not supported here; the containing folder was opened instead." } : folder;
    }

    public LaunchAttempt StartEditor(string executable, IReadOnlyList<string> arguments)
    {
        int? code = SystemTools.Run(executable, arguments, wait: null);
        return code == 0 ? new(true, "Visual Studio Code was started.") : new(false, "Visual Studio Code could not be started.");
    }

    private static LaunchAttempt Open(string path, string detail)
    {
        if (!SystemTools.HasGraphicalSession()) return new(false, "No graphical desktop session is available.");
        string uri = SystemTools.FileUri(path);
        if (SystemTools.Find("gio") is { } gio)
        {
            int? code = SystemTools.Run(gio, ["open", uri], TimeSpan.FromSeconds(15));
            if (code == 0) return new(true, detail);
            // gio and xdg-open resolve default applications differently (desktop-specific defaults,
            // mimeapps.list, mailcap); try xdg-open before reporting failure.
            if (SystemTools.Find("xdg-open") is null)
                return new(false, "No application could open this file (gio open failed).");
        }
        if (SystemTools.Find("xdg-open") is { } xdgOpen)
        {
            int? code = SystemTools.Run(xdgOpen, [uri], TimeSpan.FromSeconds(15));
            return code == 0 ? new(true, detail) : new(false, "No application could open this file (xdg-open failed).");
        }
        return new(false, "Neither gio nor xdg-open is installed.");
    }
}

/// <summary>
/// Per-user registration: ~/.local/share/applications/lantern-desktop-helper.desktop declaring
/// x-scheme-handler/lantern, made the default with xdg-mime. Exec runs the Helper binary directly.
/// </summary>
public static class LinuxProtocolRegistration
{
    public const string DesktopFileName = "lantern-desktop-helper.desktop";
    public const string MimeType = "x-scheme-handler/lantern";
    private const string OwnerMarker = "X-Lantern-Desktop-Helper=true";

    public static string ApplicationsDirectory()
    {
        string? dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        string baseDir = !string.IsNullOrEmpty(dataHome) && Path.IsPathRooted(dataHome)
            ? dataHome
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
        return Path.Combine(baseDir, "applications");
    }

    /// <summary>Quotes an Exec argument per the Desktop Entry Specification (then escaped once more as a string value).</summary>
    public static string QuoteExecArgument(string value)
    {
        if (value.Any(c => char.IsControl(c))) throw new ArgumentException("Control characters are not allowed.", nameof(value));
        StringBuilder sb = new("\"");
        foreach (char c in value)
        {
            if (c is '"' or '`' or '$' or '\\') sb.Append('\\');
            if (c == '%') { sb.Append("%%"); continue; }
            sb.Append(c);
        }
        sb.Append('"');
        // The Exec key is itself a string value, where a backslash must be escaped again.
        return sb.ToString().Replace("\\", "\\\\");
    }

    public static string DesktopEntry(string executable, string? iconPath) =>
        string.Join('\n',
            "[Desktop Entry]",
            "Type=Application",
            "Name=Lantern Desktop Helper",
            "Comment=Opens authorized Lantern documents with local applications",
            $"Exec={QuoteExecArgument(executable)} activate %u",
            iconPath != null ? $"Icon={iconPath}" : "Icon=document-open",
            "Terminal=false",
            "NoDisplay=true",
            "StartupNotify=false",
            $"MimeType={MimeType};",
            OwnerMarker,
            "");

    public static string Register(string executable, string? iconPath)
    {
        if (!executable.StartsWith('/')) throw new InvalidOperationException("Invalid Helper path.");
        string dir = ApplicationsDirectory();
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, DesktopFileName);
        if (File.Exists(file) && !File.ReadAllText(file).Contains(OwnerMarker))
            throw new InvalidOperationException($"{file} exists and is not owned by the Lantern Desktop Helper.");
        string temp = file + ".tmp";
        File.WriteAllText(temp, DesktopEntry(executable, iconPath));
        File.Move(temp, file, overwrite: true);
        if (SystemTools.Find("xdg-mime") is { } xdgMime)
            SystemTools.Run(xdgMime, ["default", DesktopFileName, MimeType], TimeSpan.FromSeconds(15));
        else
            SetDefaultInMimeApps(DesktopFileName);
        if (SystemTools.Find("update-desktop-database") is { } update)
            SystemTools.Run(update, [dir], TimeSpan.FromSeconds(15));
        return file;
    }

    public static bool Unregister()
    {
        string file = Path.Combine(ApplicationsDirectory(), DesktopFileName);
        bool removed = false;
        if (File.Exists(file) && File.ReadAllText(file).Contains(OwnerMarker))
        {
            File.Delete(file);
            removed = true;
        }
        RemoveFromMimeApps();
        if (SystemTools.Find("update-desktop-database") is { } update)
            SystemTools.Run(update, [ApplicationsDirectory()], TimeSpan.FromSeconds(15));
        return removed;
    }

    public static string? DefaultHandler()
    {
        if (SystemTools.Find("xdg-mime") is not { } xdgMime) return DefaultFromMimeApps();
        ProcessStartInfo info = new(xdgMime) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        info.ArgumentList.Add("query"); info.ArgumentList.Add("default"); info.ArgumentList.Add(MimeType);
        using Process? p = Process.Start(info);
        if (p == null) return null;
        string output = p.StandardOutput.ReadToEnd().Trim();
        p.WaitForExit(10_000);
        return output.Length > 0 ? output : null;
    }

    // Without xdg-utils, report the association written to the user's mimeapps.list.
    private static string? DefaultFromMimeApps()
    {
        string path = MimeAppsPath();
        if (!File.Exists(path)) return null;
        bool inDefaults = false;
        foreach (string raw in File.ReadLines(path))
        {
            string line = raw.Trim();
            if (line.StartsWith('[')) { inDefaults = line == "[Default Applications]"; continue; }
            if (inDefaults && line.StartsWith(MimeType + "=", StringComparison.Ordinal))
                return line[(MimeType.Length + 1)..].Split(';', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        }
        return null;
    }

    private static string MimeAppsPath()
    {
        string? configHome = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        string baseDir = !string.IsNullOrEmpty(configHome) && Path.IsPathRooted(configHome)
            ? configHome
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        return Path.Combine(baseDir, "mimeapps.list");
    }

    private static void SetDefaultInMimeApps(string desktopFile)
    {
        string path = MimeAppsPath();
        List<string> lines = File.Exists(path) ? [.. File.ReadAllLines(path)] : [];
        lines.RemoveAll(l => l.StartsWith(MimeType + "=", StringComparison.Ordinal));
        int section = lines.FindIndex(l => l.Trim() == "[Default Applications]");
        if (section < 0) { lines.Add("[Default Applications]"); section = lines.Count - 1; }
        lines.Insert(section + 1, $"{MimeType}={desktopFile}");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllLines(path, lines);
    }

    // Removes only associations that name the Helper's own desktop file.
    private static void RemoveFromMimeApps()
    {
        string path = MimeAppsPath();
        if (!File.Exists(path)) return;
        string[] lines = File.ReadAllLines(path);
        List<string> kept = [];
        bool changed = false;
        foreach (string line in lines)
        {
            if (line.StartsWith(MimeType + "=", StringComparison.Ordinal))
            {
                string[] apps = line[(MimeType.Length + 1)..].Split(';', StringSplitOptions.RemoveEmptyEntries);
                string[] remaining = apps.Where(a => a != DesktopFileName).ToArray();
                if (remaining.Length != apps.Length)
                {
                    changed = true;
                    if (remaining.Length > 0) kept.Add($"{MimeType}={string.Join(';', remaining)};");
                    continue;
                }
            }
            kept.Add(line);
        }
        if (changed) File.WriteAllLines(path, kept);
    }
}
