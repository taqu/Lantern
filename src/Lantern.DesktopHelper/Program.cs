using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Lantern.DesktopHelper;
using Lantern.DesktopHelper.Platform;

return await HelperProgram.RunAsync(args);

namespace Lantern.DesktopHelper
{
    /// <summary>
    /// Entry point. The Helper is started on demand — by the operating system for a lantern:// URI,
    /// or by the user for a configuration command — performs one task and exits. It never listens on
    /// a port, polls, or stays resident.
    /// </summary>
    public static class HelperProgram
    {
        public const int ExitOk = 0, ExitFailed = 1, ExitUsage = 2, ExitCancelled = 3, ExitBusy = 4;

        public static async Task<int> RunAsync(string[] args)
        {
            if (args.Length == 0 || args[0] is "help" or "--help" or "-h") { AttachConsoleIfNeeded(); Console.WriteLine(Usage); return args.Length == 0 ? ExitUsage : ExitOk; }
            if (args[0] == "activate") return Activate(args);
            AttachConsoleIfNeeded();
            try
            {
                return Configure(args, ConfigurationStore.Default());
            }
            catch (InvalidOperationException ex)
            {
                Console.Error.WriteLine("error: " + ex.Message);
                return ExitFailed;
            }
        }

        private static int Activate(string[] args)
        {
            Stopwatch total = Stopwatch.StartNew();
            ConfigurationStore store = ConfigurationStore.Default();
            IUserConfirmation confirmation = OperatingSystem.IsWindows() ? new WindowsConfirmation() : new LinuxConfirmation();
            if (args.Length != 2)
            {
                confirmation.ShowError(Text.Get("error.title"), Text.Get("error.prefix") + "\n\nUnexpected activation arguments.");
                return ExitUsage;
            }

            // At most one activation at a time per user, so repeated clicks cannot pile up dialogs or processes.
            using Mutex mutex = new(false, OperatingSystem.IsWindows() ? @"Local\LanternDesktopHelper" : "LanternDesktopHelper");
            bool owned;
            try { owned = mutex.WaitOne(TimeSpan.Zero); } catch (AbandonedMutexException) { owned = true; }
            if (!owned)
            {
                HelperLog.Write(store, "activation ignored: another activation is in progress");
                return ExitBusy;
            }

            try
            {
                INativeLauncher launcher = OperatingSystem.IsWindows() ? new WindowsLauncher() : new LinuxLauncher();
                ActivationHandler handler = new(store.Load, new RedeemClient(), new FileSystemProbe(), confirmation, launcher, LocalPaths.Host);
                // Block instead of awaiting: a mutex must be released by the thread that acquired it, and an
                // await could resume on a thread-pool thread (console apps have no synchronization context).
                ActivationResult result = handler.HandleAsync(args[1]).GetAwaiter().GetResult();
                ActivationTimings t = result.Timings;
                HelperLog.Write(store,
                    $"activation status={result.Status} operation={result.Operation?.ToString() ?? "-"} server={result.ServerId ?? "-"} " +
                    $"parseMs={t.ParseMs} redeemMs={t.RedeemMs} validateMs={t.ValidateMs} confirmShownMs={t.ConfirmationShownMs} " +
                    $"confirmWaitMs={t.ConfirmationWaitMs} launchMs={t.LaunchMs} totalMs={Math.Round(total.Elapsed.TotalMilliseconds, 2)} " +
                    $"startupMs={Math.Round((DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds - total.Elapsed.TotalMilliseconds, 2)} " +
                    $"peakWorkingSetMB={Math.Round(Process.GetCurrentProcess().PeakWorkingSet64 / 1048576.0, 1)} detail=\"{result.Message}\"");
                switch (result.Status)
                {
                    case ActivationStatus.LaunchRequested: return ExitOk;
                    case ActivationStatus.Cancelled: return ExitCancelled;
                    default:
                        confirmation.ShowError(Text.Get("error.title"), Text.Get("error.prefix") + "\n\n" + result.Message);
                        return ExitFailed;
                }
            }
            finally
            {
                mutex.ReleaseMutex();
            }
        }

        internal static int Configure(string[] args, ConfigurationStore store)
        {
            Options o = Options.Parse(args.Skip(2));
            string command = args[0] + (args.Length > 1 && !args[1].StartsWith("--") ? " " + args[1] : "");
            if (command is "version")
            {
                Console.WriteLine(Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown");
                return ExitOk;
            }
            if (command is "register" or "unregister" or "status")
                return Registration(command);

            (HelperConfiguration? config, string? error) = store.Load();
            if (config == null) throw new InvalidOperationException($"{store.FilePath}: {error}");
            switch (command)
            {
                case "config show":
                    Console.WriteLine(File.Exists(store.FilePath) ? File.ReadAllText(store.FilePath) : "(no configuration yet)");
                    Console.WriteLine($"# {store.FilePath}");
                    return ExitOk;
                case "config path":
                    Console.WriteLine(store.FilePath);
                    return ExitOk;
                case "trust add":
                    {
                        string id = o.Required("id");
                        if (config.FindServer(id) != null) throw new InvalidOperationException($"Server '{id}' is already trusted. Remove it first to change its address.");
                        config.TrustedServers.Add(new TrustedServer { Id = id, BaseUrl = o.Required("url"), DisplayName = o.Get("name") ?? "", AllowLoopbackHttp = o.Flag("allow-loopback-http") });
                        store.Save(config);
                        Console.WriteLine($"Trusted server '{id}' added.");
                        return ExitOk;
                    }
                case "trust remove":
                    {
                        string id = o.Required("id");
                        if (config.TrustedServers.RemoveAll(s => s.Id == id) == 0) throw new InvalidOperationException($"Server '{id}' is not trusted.");
                        store.Save(config);
                        Console.WriteLine($"Trusted server '{id}' and its approved roots removed.");
                        return ExitOk;
                    }
                case "root add":
                    {
                        TrustedServer server = config.FindServer(o.Required("server")) ?? throw new InvalidOperationException("Unknown server. Add it with 'trust add' first.");
                        string rootId = o.Required("root-id").ToLowerInvariant();
                        if (server.SourceRoots.Any(r => r.RootId == rootId)) throw new InvalidOperationException("This root is already mapped; remove the existing mapping first.");
                        string path = o.Required("path");
                        if (!Directory.Exists(path) && !(LocalPaths.IsNetworkRoot(path, LocalPaths.Host) && o.Flag("allow-network")))
                            throw new InvalidOperationException("The local folder does not exist.");
                        server.SourceRoots.Add(new SourceRoot { RootId = rootId, LocalRoot = path, AllowNetworkPath = o.Flag("allow-network") });
                        store.Save(config);
                        Console.WriteLine($"Approved {path} for root {rootId} of server '{server.Id}'.");
                        return ExitOk;
                    }
                case "root remove":
                    {
                        TrustedServer server = config.FindServer(o.Required("server")) ?? throw new InvalidOperationException("Unknown server.");
                        string rootId = o.Required("root-id").ToLowerInvariant();
                        if (server.SourceRoots.RemoveAll(r => r.RootId == rootId) == 0) throw new InvalidOperationException("This root is not mapped.");
                        store.Save(config);
                        Console.WriteLine($"Removed root {rootId} from server '{server.Id}'.");
                        return ExitOk;
                    }
                case "editor set":
                    {
                        string path = o.Required("path");
                        if (!File.Exists(path)) throw new InvalidOperationException("The editor executable does not exist.");
                        config.Editor = new EditorSettings { Kind = EditorKind.VisualStudioCode, ExecutablePath = path };
                        store.Save(config);
                        Console.WriteLine($"Visual Studio Code set to {path}.");
                        return ExitOk;
                    }
                case "editor clear":
                    config.Editor = null;
                    store.Save(config);
                    Console.WriteLine("Editor removed.");
                    return ExitOk;
                case "log enable" or "log disable":
                    config.DiagnosticLogging = command == "log enable";
                    store.Save(config);
                    Console.WriteLine($"Diagnostic logging {(config.DiagnosticLogging ? "enabled" : "disabled")}: {HelperLog.PathFor(store)}");
                    return ExitOk;
                default:
                    Console.Error.WriteLine(Usage);
                    return ExitUsage;
            }
        }

        private static int Registration(string command)
        {
            string exe = Environment.ProcessPath ?? throw new InvalidOperationException("Cannot determine the Helper location.");
            if (OperatingSystem.IsWindows())
            {
                switch (command)
                {
                    case "register": Console.WriteLine("Registered lantern: for the current user at " + WindowsProtocolRegistration.Register(exe)); return ExitOk;
                    case "unregister": Console.WriteLine(WindowsProtocolRegistration.Unregister() ? "Removed the lantern: registration." : "No Lantern-owned registration found."); return ExitOk;
                    default:
                        string? registered = WindowsProtocolRegistration.RegisteredCommand();
                        Console.WriteLine($"lantern: handler: {registered ?? "(not registered)"}");
                        Console.WriteLine($"this Helper:      {WindowsProtocolRegistration.Command(exe)}");
                        Console.WriteLine($"configuration:    {ConfigurationStore.Default().FilePath}");
                        return registered == WindowsProtocolRegistration.Command(exe) ? ExitOk : ExitFailed;
                }
            }
            string? icon = Path.Combine(Path.GetDirectoryName(exe)!, "lantern.svg") is { } svg && File.Exists(svg) ? svg : null;
            switch (command)
            {
                case "register": Console.WriteLine("Registered x-scheme-handler/lantern with " + LinuxProtocolRegistration.Register(exe, icon)); return ExitOk;
                case "unregister": Console.WriteLine(LinuxProtocolRegistration.Unregister() ? "Removed the lantern: registration." : "No Lantern-owned registration found."); return ExitOk;
                default:
                    string? handler = LinuxProtocolRegistration.DefaultHandler();
                    Console.WriteLine($"x-scheme-handler/lantern: {handler ?? "(not registered)"}");
                    Console.WriteLine($"configuration:            {ConfigurationStore.Default().FilePath}");
                    return handler == LinuxProtocolRegistration.DesktopFileName ? ExitOk : ExitFailed;
            }
        }

        private static void AttachConsoleIfNeeded()
        {
            // The Windows build is a GUI-subsystem program (no console window on activation);
            // configuration commands write to the console of the shell that started them.
            if (OperatingSystem.IsWindows()) NativeMethods.AttachConsole(-1);
        }

        public const string Usage = """
            Lantern Desktop Helper - opens authorized Lantern documents with local applications.

            Usage:
              lantern-helper register | unregister | status
              lantern-helper trust add --id <server-id> --url <https://lantern.example> [--name <display name>] [--allow-loopback-http]
              lantern-helper trust remove --id <server-id>
              lantern-helper root add --server <server-id> --root-id <crawler id> --path <local folder> [--allow-network]
              lantern-helper root remove --server <server-id> --root-id <crawler id>
              lantern-helper editor set --path <VS Code executable> | editor clear
              lantern-helper config show | config path
              lantern-helper log enable | log disable
              lantern-helper version

            Activation (started by the operating system): lantern-helper activate "lantern://open?version=1&server=...&ticket=..."
            """;

        private sealed class Options
        {
            private readonly Dictionary<string, string?> _values = new(StringComparer.Ordinal);

            public static Options Parse(IEnumerable<string> args)
            {
                Options o = new();
                string? pending = null;
                foreach (string arg in args)
                {
                    if (arg.StartsWith("--", StringComparison.Ordinal))
                    {
                        if (pending != null) o._values[pending] = null;
                        pending = arg[2..];
                        if (o._values.ContainsKey(pending)) throw new InvalidOperationException($"--{pending} is given twice.");
                    }
                    else if (pending != null) { o._values[pending] = arg; pending = null; }
                    else throw new InvalidOperationException($"Unexpected argument '{arg}'.");
                }
                if (pending != null) o._values[pending] = null;
                return o;
            }

            public string? Get(string name) => _values.TryGetValue(name, out string? v) ? v : null;
            public bool Flag(string name) => _values.ContainsKey(name) && _values[name] == null;
            public string Required(string name) => Get(name) is { Length: > 0 } v ? v : throw new InvalidOperationException($"--{name} is required.");
        }
    }

    /// <summary>Optional bounded diagnostic log (off by default). Never contains tickets or document content.</summary>
    public static class HelperLog
    {
        private const long MaxBytes = 256 * 1024;

        public static string PathFor(ConfigurationStore store) => Path.Combine(store.Directory, "helper.log");

        public static void Write(ConfigurationStore store, string message)
        {
            try
            {
                (HelperConfiguration? config, _) = store.Load();
                if (config?.DiagnosticLogging != true) return;
                string path = PathFor(store);
                if (File.Exists(path) && new FileInfo(path).Length > MaxBytes) File.Move(path, path + ".1", overwrite: true);
                File.AppendAllText(path, $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
