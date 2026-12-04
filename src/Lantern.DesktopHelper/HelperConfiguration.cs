using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lantern.DesktopHelper;

/// <summary>
/// Local, per-user Helper configuration. It is changed only by explicit local commands
/// (<c>lantern-helper trust …</c>, <c>root …</c>, <c>editor …</c>); activation requests and server
/// responses can never modify it.
/// </summary>
public sealed class HelperConfiguration
{
    public const int CurrentVersion = 1;

    [JsonPropertyName("version")] public int Version { get; set; } = CurrentVersion;
    [JsonPropertyName("trustedServers")] public List<TrustedServer> TrustedServers { get; set; } = [];
    [JsonPropertyName("editor")] public EditorSettings? Editor { get; set; }
    [JsonPropertyName("diagnosticLogging")] public bool DiagnosticLogging { get; set; }

    public TrustedServer? FindServer(string id) => TrustedServers.FirstOrDefault(s => s.Id == id);

    /// <summary>Returns null when the whole configuration is valid, otherwise the first problem.</summary>
    public string? Validate()
    {
        if (Version != CurrentVersion) return "Unsupported configuration version.";
        HashSet<string> ids = [];
        foreach (TrustedServer server in TrustedServers)
        {
            if (server.Validate() is { } error) return $"Server '{server.Id}': {error}";
            if (!ids.Add(server.Id)) return $"Duplicate server '{server.Id}'.";
        }
        return Editor?.Validate();
    }
}

public sealed class TrustedServer
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("displayName")] public string DisplayName { get; set; } = "";
    [JsonPropertyName("baseUrl")] public string BaseUrl { get; set; } = "";
    [JsonPropertyName("allowLoopbackHttp")] public bool AllowLoopbackHttp { get; set; }
    [JsonPropertyName("sourceRoots")] public List<SourceRoot> SourceRoots { get; set; } = [];

    public static bool IsValidId(string? id) =>
        id is { Length: >= 1 and <= 40 } && id.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');

    /// <summary>The validated base URL (https, or http on a loopback host when allowed), ending with '/'.</summary>
    public Uri? EndpointBase()
    {
        if (!Uri.TryCreate(BaseUrl, UriKind.Absolute, out Uri? uri)) return null;
        if (!string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment)) return null;
        bool https = uri.Scheme == Uri.UriSchemeHttps;
        bool loopbackHttp = uri.Scheme == Uri.UriSchemeHttp && AllowLoopbackHttp && IsLoopbackHost(uri.Host);
        if (!https && !loopbackHttp) return null;
        string path = uri.AbsolutePath.EndsWith('/') ? uri.AbsolutePath : uri.AbsolutePath + "/";
        return new UriBuilder(uri) { Path = path }.Uri;
    }

    public static bool IsLoopbackHost(string host) =>
        host is "127.0.0.1" or "[::1]" or "::1" or "localhost";

    public string? Validate()
    {
        if (!IsValidId(Id)) return "Invalid server id (use 1–40 lowercase letters, digits or '-').";
        if (DisplayName.Length > 100 || DisplayName.Any(char.IsControl)) return "Invalid display name.";
        if (EndpointBase() == null) return "Base URL must be https:// (or http:// on 127.0.0.1/localhost with allowLoopbackHttp), without user information, query or fragment.";
        HashSet<string> roots = new(StringComparer.Ordinal);
        foreach (SourceRoot root in SourceRoots)
        {
            if (root.Validate() is { } error) return $"Root '{root.RootId}': {error}";
            if (!roots.Add(root.RootId)) return $"Root '{root.RootId}' is mapped more than once (ambiguous).";
        }
        return null;
    }
}

/// <summary>An explicitly approved local folder for one server-side source root (a Lantern file crawler).</summary>
public sealed class SourceRoot
{
    [JsonPropertyName("rootId")] public string RootId { get; set; } = "";
    [JsonPropertyName("localRoot")] public string LocalRoot { get; set; } = "";
    /// <summary>Must be true for a Windows UNC root (\\server\share); network roots are never approved implicitly.</summary>
    [JsonPropertyName("allowNetworkPath")] public bool AllowNetworkPath { get; set; }

    public string? Validate()
    {
        if (!Guid.TryParseExact(RootId, "D", out _) || RootId != RootId.ToLowerInvariant()) return "Root id must be a lowercase GUID shown on the crawler's administration page.";
        return LocalPaths.ValidateRoot(LocalRoot, LocalPaths.Host, AllowNetworkPath);
    }
}

public enum EditorKind { VisualStudioCode }

public sealed class EditorSettings
{
    [JsonPropertyName("kind")] public EditorKind Kind { get; set; } = EditorKind.VisualStudioCode;
    /// <summary>Absolute path of the VS Code executable (Code.exe on Windows, code on Linux), configured locally.</summary>
    [JsonPropertyName("executablePath")] public string ExecutablePath { get; set; } = "";

    public string? Validate() => VisualStudioCode.ValidateExecutable(ExecutablePath);
}

/// <summary>Loads and saves the configuration in the per-user configuration directory.</summary>
public sealed class ConfigurationStore(string directory)
{
    public string Directory { get; } = directory;
    public string FilePath => Path.Combine(Directory, "config.json");

    /// <summary>%LOCALAPPDATA%\Lantern\DesktopHelper on Windows; $XDG_CONFIG_HOME/lantern-desktop-helper (default ~/.config) on Linux; LANTERN_DESKTOP_HELPER_CONFIG_DIR overrides both.</summary>
    public static ConfigurationStore Default()
    {
        // Optional absolute override for managed deployments and automated installation tests.
        string? overrideDir = Environment.GetEnvironmentVariable("LANTERN_DESKTOP_HELPER_CONFIG_DIR");
        if (!string.IsNullOrEmpty(overrideDir) && Path.IsPathFullyQualified(overrideDir)) return new(overrideDir);
        if (OperatingSystem.IsWindows())
            return new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lantern", "DesktopHelper"));
        string? xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        string baseDir = !string.IsNullOrEmpty(xdg) && Path.IsPathRooted(xdg)
            ? xdg
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        return new(Path.Combine(baseDir, "lantern-desktop-helper"));
    }

    /// <summary>Reads and validates the configuration; a missing file is an empty configuration. Malformed files are an error, never partially used.</summary>
    public (HelperConfiguration? Configuration, string? Error) Load()
    {
        if (!File.Exists(FilePath)) return (new HelperConfiguration(), null);
        try
        {
            FileInfo info = new(FilePath);
            if (info.Length > 1024 * 1024) return (null, "Configuration file is too large.");
            HelperConfiguration? config = JsonSerializer.Deserialize(File.ReadAllText(FilePath), HelperJsonContext.Default.HelperConfiguration);
            if (config == null) return (null, "Configuration file is empty.");
            return config.Validate() is { } error ? (null, error) : (config, null);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return (null, "Configuration file could not be read: " + ex.GetType().Name);
        }
    }

    /// <summary>Validates, then writes atomically (temporary file + replace) with owner-only permissions on Linux.</summary>
    public void Save(HelperConfiguration config)
    {
        if (config.Validate() is { } error) throw new InvalidOperationException(error);
        System.IO.Directory.CreateDirectory(Directory);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(Directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        string temp = Path.Combine(Directory, $"config.{Guid.NewGuid():N}.tmp");
        File.WriteAllText(temp, JsonSerializer.Serialize(config, HelperJsonContext.Default.HelperConfiguration));
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.Move(temp, FilePath, overwrite: true);
    }
}

/// <summary>Source-generated (trim-safe) JSON for the configuration file; unknown properties are errors.</summary>
[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(HelperConfiguration))]
internal sealed partial class HelperJsonContext : JsonSerializerContext;
