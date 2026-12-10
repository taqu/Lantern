using System.IO.Compression;
using System.Net.Sockets;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Nodes;
using Lantern.Infrastructure.Deployment;
using Lantern.Infrastructure.Secrets;
using Lantern.Web.Administration;
using Microsoft.Data.Sqlite;

namespace Lantern.Web.Setup;

internal static class OfflineBackup
{
    private const int Format = 1;
    private const string ManifestName = "backup-manifest.json";
    private const UnixFileMode PrivateFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const UnixFileMode PrivateDirectory = PrivateFile | UnixFileMode.UserExecute;
    private const string MasterKey = "master-key.txt";
    private static readonly JsonDocumentOptions ConfigParsing = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    private static string Version => typeof(OfflineBackup).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
    private static string Platform => OperatingSystem.IsWindows() ? "windows" : "linux";

    private sealed record BackupManifest(int FormatVersion, string LanternVersion, string Platform,
        DateTimeOffset CreatedUtc, Dictionary<string, string> Files);

    private sealed class BackupException(string message) : Exception(message);

    internal static int Run(Action operation)
    {
        try
        {
            operation();
            return 0;
        }
        catch (BackupException ex)
        {
            Console.Error.WriteLine(ex.Message);
        }
        catch (CryptographicException)
        {
            Console.Error.WriteLine("Windows secrets could not be opened. Use the original machine and Lantern account, and migrate legacy plaintext secrets before backing up.");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or SqliteException
            or JsonException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            Console.Error.WriteLine($"Backup or restore failed ({ex.GetType().Name}). Check archive integrity, free space, directory permissions, and that both services are stopped.");
        }
        return 1;
    }

    internal static FileStream Lock(string database)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(database)!);
        try
        {
            return File.Open(database + ".lantern-lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            throw new BackupException("Cannot lock Lantern storage. Stop Lantern and finish any other backup or recovery operation.");
        }
    }

    internal static void Create(WebApplicationBuilder builder, string config, string archive)
    {
        var (database, keys) = builder.ResolveStorage();
        var process = builder.Configuration.GetSection(MeilisearchProcessOptions.SectionName)
            .Get<MeilisearchProcessOptions>() ?? new();
        if (!process.Managed || string.IsNullOrWhiteSpace(process.DataDirectory)
            || string.IsNullOrWhiteSpace(process.MasterKeyFile))
            throw new BackupException("This command requires a configured managed Meilisearch instance. Coordinate external backups with the search administrator.");

        string meili = Path.GetFullPath(process.DataDirectory, AppContext.BaseDirectory);
        var secretOptions = builder.Configuration.GetSection(SecretStoreOptions.SectionName).Get<SecretStoreOptions>();
        string secrets = Path.GetFullPath(string.IsNullOrEmpty(secretOptions?.Directory)
            ? Path.Combine(AppContext.BaseDirectory, "AppData", "secrets")
            : secretOptions.Directory);
        string master = Path.GetFullPath(process.MasterKeyFile, AppContext.BaseDirectory);
        RequireRegularPath(database);
        using var storageLock = Lock(database);
        using var probe = new TcpClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try
        {
            string address = process.BindAddress switch { "0.0.0.0" => "127.0.0.1", "::" => "::1", _ => process.BindAddress };
            probe.ConnectAsync(address, process.Port, timeout.Token).AsTask().GetAwaiter().GetResult();
            throw new BackupException("The Meilisearch port is still accepting connections. Stop Meilisearch before backing up.");
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionRefused) { }
        catch (OperationCanceledException)
        {
            throw new BackupException("Could not confirm that the configured Meilisearch port is closed.");
        }

        RequireRegularPath(config);
        RequireRegularPath(master);
        RequireRegularPath(secrets);
        RequireRegularPath(keys);
        RequireRegularPath(meili);
        if (!File.Exists(database) || !File.Exists(master) || !Directory.Exists(secrets)
            || !Directory.Exists(keys) ||
            !new[] { "auth", "tasks" }.All(store => File.Exists(Path.Combine(meili, store, "data.mdb"))))
            throw new BackupException("The database, managed Meilisearch data, key ring or secret store is missing. Verify the effective configuration.");

        if (OperatingSystem.IsWindows())
            _ = SecretFile.TryReadAsync(master, default).GetAwaiter().GetResult();

        if (Inside(archive, meili) || Inside(archive, secrets) || Inside(archive, keys))
            throw new BackupException("Choose a backup destination outside the data and secret directories.");
        if (Path.Exists(archive))
            throw new BackupException("The backup destination already exists. Choose a new ZIP filename.");
        string parent = Path.GetDirectoryName(archive)!;
        RequireRegularPath(parent);
        Directory.CreateDirectory(parent);
        string stage = CreatePrivateDirectory(parent);
        try
        {
            string snapshot = Path.Combine(stage, "snapshot.db");
            using (var from = OpenDatabase(database, SqliteOpenMode.ReadOnly))
            using (var to = OpenDatabase(snapshot, SqliteOpenMode.ReadWriteCreate))
                from.BackupDatabase(to);
            CheckDatabase(snapshot);

            string stagedArchive = Path.Combine(stage, "backup.zip");
            var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using (var zip = ZipFile.Open(stagedArchive, ZipArchiveMode.Create))
            {
                void Add(string source, string name)
                {
                    ValidateEntryName(name);
                    RequireRegularPath(source);
                    using var input = File.OpenRead(source);
                    using var output = zip.CreateEntry(name).Open();
                    files.Add(name, CopyWithHash(input, output));
                }

                void AddDirectory(string directory, string prefix, Func<string, bool> skip)
                {
                    foreach (string source in Directory.EnumerateFileSystemEntries(directory))
                    {
                        if (skip(source)) continue;
                        RequireRegularPath(source);
                        string name = prefix + "/" + Path.GetFileName(source);
                        if (Directory.Exists(source))
                            AddDirectory(source, name, skip);
                        else
                            Add(source, name);
                    }
                }

                Add(config, "appsettings.json");
                Add(snapshot, "database.db");
                Add(master, MasterKey);
                AddDirectory(keys, "keys", _ => false);
                AddDirectory(secrets, "secrets", path => (!SamePath(keys, secrets) && Inside(path, keys)) || SamePath(path, master));
                AddDirectory(meili, "meilisearch", path => Path.GetFileName(path) == "lock.mdb");
                string bootstrap = Path.Combine(Path.GetDirectoryName(config)!, "deployment.json");
                if (File.Exists(bootstrap))
                    Add(bootstrap, "deployment.json");
                using var manifest = zip.CreateEntry(ManifestName).Open();
                JsonSerializer.Serialize(manifest, new BackupManifest(Format, Version, Platform, DateTimeOffset.UtcNow, files));
            }

            if (OperatingSystem.IsWindows())
            {
                // Moving on the same NTFS volume preserves the file's ACL.
                SecureWindowsFile(stagedArchive);
            }
            else File.SetUnixFileMode(stagedArchive, PrivateFile);
            File.Move(stagedArchive, archive);
            Console.WriteLine("Backup archive created.");
        }
        finally
        {
            Directory.Delete(stage, recursive: true);
        }
    }

    internal static void Restore(string configPath, string archive)
    {
        using var zip = ZipFile.OpenRead(archive);
        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in zip.Entries)
        {
            ValidateEntryName(entry.FullName);
            if ((entry.ExternalAttributes & 0xF0000000) == 0xA0000000 ||
                !entries.TryAdd(entry.FullName, entry))
                throw new BackupException("The backup contains a link or duplicate archive path.");
        }
        if (!entries.Remove(ManifestName, out var manifestEntry) || manifestEntry.Length > 16 * 1024 * 1024)
            throw new BackupException("The backup manifest is missing or too large.");
        BackupManifest? manifest;
        using (var stream = manifestEntry.Open())
            manifest = JsonSerializer.Deserialize<BackupManifest>(stream);
        if (manifest?.FormatVersion != Format || manifest.LanternVersion != Version ||
            manifest.Platform != Platform || manifest.CreatedUtc == default || manifest.Files == null)
            throw new BackupException("Use the same Lantern release and operating system as the backup.");
        if (!new HashSet<string>(manifest.Files.Keys, StringComparer.Ordinal).SetEquals(entries.Values.Select(e => e.FullName))
            || !new[] { "appsettings.json", "database.db", MasterKey, "meilisearch/auth/data.mdb",
                "meilisearch/tasks/data.mdb" }.All(manifest.Files.ContainsKey))
            throw new BackupException("The backup manifest does not match the archive contents.");

        string configDirectory = Path.GetDirectoryName(configPath)!;
        RequireRegularPath(configDirectory);
        if (Path.Exists(configPath) || Path.Exists(Path.Combine(configDirectory, ".setup-pending")) ||
            Path.Exists(Path.Combine(configDirectory, "deployment.json")))
            throw new BackupException("Restore into a fresh, uninitialized release directory without deployment overrides.");
        string install = Path.GetDirectoryName(configDirectory)!;
        string root = DeploymentPathResolver.Resolve(install).StorageRoot;
        string data = Path.Combine(root, "recovered");
        if (Path.Exists(data))
            throw new BackupException("The recovery data directory already exists. Choose an unused LANTERN_STORAGE_ROOT.");

        Directory.CreateDirectory(root);
        RequireRegularPath(root);
        string stage = CreatePrivateDirectory(root);
        string stagedConfig = Path.Combine(configDirectory, $".restore-{Guid.NewGuid():N}");
        try
        {
            foreach ((string name, string expected) in manifest.Files)
            {
                string target = Path.Combine(stage, name);
                CreateDirectory(Path.GetDirectoryName(target)!);
                using var input = entries[name].Open();
                using var output = CreateFile(target);
                if (!string.Equals(CopyWithHash(input, output), expected, StringComparison.Ordinal))
                    throw new BackupException("Archive integrity verification failed. Use a known-good backup.");
            }

            CheckDatabase(Path.Combine(stage, "database.db"));
            if (OperatingSystem.IsWindows())
                _ = SecretFile.TryReadAsync(Path.Combine(stage, MasterKey), default).GetAwaiter().GetResult();
            CreateDirectory(Path.Combine(stage, "secrets"));
            CreateDirectory(Path.Combine(stage, "keys"));

            var config = JsonNode.Parse(File.ReadAllText(Path.Combine(stage, "appsettings.json")),
                new JsonNodeOptions { PropertyNameCaseInsensitive = true }, ConfigParsing)?.AsObject()
                ?? throw new BackupException("The backed-up configuration is invalid.");
            void SetPath(string section, string key, string value)
            {
                config[section] ??= new JsonObject(new JsonNodeOptions { PropertyNameCaseInsensitive = true });
                config[section]![key] = value;
            }

            SetPath("Storage", "DatabasePath", Path.Combine(data, "database.db"));
            SetPath("Storage", "DataProtectionKeysPath", Path.Combine(data, "keys"));
            SetPath("SecretStore", "Directory", Path.Combine(data, "secrets"));
            SetPath("MeilisearchProcess", "MasterKeyFile", Path.Combine(data, MasterKey));
            SetPath("MeilisearchProcess", "DataDirectory", Path.Combine(data, "meilisearch"));
            config["MeilisearchProcess"]!["Managed"] = true;
            SetPath("MeilisearchProcess", "ExecutablePath", Path.Combine("..", "bin", "meilisearch",
                OperatingSystem.IsWindows() ? "meilisearch.exe" : "meilisearch"));
            using (var output = CreateFile(stagedConfig))
                JsonSerializer.Serialize(output, config, new JsonSerializerOptions { WriteIndented = true });
            if (OperatingSystem.IsWindows()) SecureWindowsFile(stagedConfig);

            Directory.Move(stage, data);
            try { File.Move(stagedConfig, configPath); }
            catch
            {
                Directory.Move(data, stage);
                throw;
            }

            Console.WriteLine("Restore complete. Review the recovered configuration before starting Lantern.");
        }
        finally
        {
            File.Delete(stagedConfig);
            if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true);
        }
    }

    private static void ValidateEntryName(string name)
    {
        var parts = name.Split('/');
        if (parts.Any(part => part.Length == 0 || part is "." or ".." || part.EndsWith('.') ||
            part.EndsWith(' ') || part.Any(c => char.IsControl(c) || "\\:<>\"|?*".Contains(c))
            || IsReservedName(part)) ||
            (parts.Length == 1 ? name is not (ManifestName or "appsettings.json" or "deployment.json" or "database.db" or MasterKey)
                : parts[0] is not ("keys" or "secrets" or "meilisearch")))
            throw new BackupException("The backup contains an unsupported or unsafe archive path.");
    }

    private static bool IsReservedName(string component)
    {
        string name = component.Split('.')[0].ToUpperInvariant();
        return name is "CON" or "PRN" or "AUX" or "NUL" ||
            (name.Length == 4 && (name.StartsWith("COM", StringComparison.Ordinal) ||
                name.StartsWith("LPT", StringComparison.Ordinal)) && "0123456789¹²³".Contains(name[3]));
    }

    private static bool SamePath(string first, string second) =>
        Path.TrimEndingDirectorySeparator(first).Equals(Path.TrimEndingDirectorySeparator(second),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static bool Inside(string path, string directory)
    {
        string relative = Path.GetRelativePath(directory, path);
        return !Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar);
    }

    private static void RequireRegularPath(string path)
    {
        for (string? current = path; current != null; current = Path.GetDirectoryName(current))
        {
            if (Path.Exists(current) && File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))
                throw new BackupException("Backup and restore paths must be ordinary files and directories without links or junctions.");
        }
    }

    private static string CreatePrivateDirectory(string parent)
    {
        string path = Path.Combine(parent, $".lantern-backup-{Guid.NewGuid():N}");
        if (OperatingSystem.IsWindows())
        {
            using var identity = WindowsIdentity.GetCurrent();
            var security = new DirectorySecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            security.AddAccessRule(new FileSystemAccessRule(identity.User!, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            new DirectoryInfo(path).Create(security);
        }
        else Directory.CreateDirectory(path, PrivateDirectory);
        return path;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void SecureWindowsFile(string path)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var security = new FileSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new FileSystemAccessRule(identity.User!, FileSystemRights.FullControl, AccessControlType.Allow));
        new FileInfo(path).SetAccessControl(security);
    }

    private static void CreateDirectory(string path)
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(path);
        else Directory.CreateDirectory(path, PrivateDirectory);
    }

    private static FileStream CreateFile(string path)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = PrivateFile;
        return new FileStream(path, options);
    }

    private static SqliteConnection OpenDatabase(string path, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = mode,
            Pooling = false,
            DefaultTimeout = 5
        }.ToString());
        connection.Open();
        return connection;
    }

    private static void CheckDatabase(string path)
    {
        using var connection = OpenDatabase(path, SqliteOpenMode.ReadOnly);
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA integrity_check";
        if (!Equals(command.ExecuteScalar(), "ok"))
            throw new BackupException("SQLite integrity verification failed. Use a known-good database.");
    }

    private static string CopyWithHash(Stream input, Stream output)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[128 * 1024];
        int count;
        while ((count = input.Read(buffer)) != 0)
        {
            hash.AppendData(buffer, 0, count);
            output.Write(buffer, 0, count);
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}
