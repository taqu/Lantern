using System.Diagnostics;
using Lantern.DesktopProtocol;

namespace Lantern.DesktopHelper;

public enum ActivationStatus { LaunchRequested, Cancelled, Rejected, Failed }

/// <summary>Phase timings in milliseconds. Confirmation time is user think time and is kept separate.</summary>
public sealed class ActivationTimings
{
    public double ParseMs { get; set; }
    public double RedeemMs { get; set; }
    public double ValidateMs { get; set; }
    public double ConfirmationShownMs { get; set; }
    public double ConfirmationWaitMs { get; set; }
    public double LaunchMs { get; set; }
}

public sealed record ActivationResult(ActivationStatus Status, string Message, DesktopLaunchOperation? Operation = null, string? ServerId = null)
{
    public ActivationTimings Timings { get; init; } = new();
}

/// <summary>
/// The whole activation pipeline: parse the URI, find the locally trusted server, redeem the ticket,
/// resolve the source through an approved local root, validate the file, ask the user, launch.
/// Every failure stops the pipeline before anything is launched.
/// </summary>
public sealed class ActivationHandler(
    Func<(HelperConfiguration? Configuration, string? Error)> loadConfiguration,
    IRedeemClient redeemClient,
    IFileSystemProbe fileSystem,
    IUserConfirmation confirmation,
    INativeLauncher launcher,
    PathPlatform platform)
{
    public async Task<ActivationResult> HandleAsync(string? rawUri, CancellationToken cancellationToken = default)
    {
        ActivationTimings timings = new();
        Stopwatch watch = Stopwatch.StartNew();

        (ActivationRequest? request, string? parseError) = ActivationUri.Parse(rawUri);
        if (request == null) return Fail(ActivationStatus.Rejected, parseError!, timings);

        (HelperConfiguration? config, string? configError) = loadConfiguration();
        if (config == null) return Fail(ActivationStatus.Failed, Text.L("The Desktop Helper configuration is invalid: ", "Desktop Helper の構成が無効です: ") + configError, timings);
        TrustedServer? server = config.FindServer(request.ServerId);
        if (server == null)
            return Fail(ActivationStatus.Rejected, Text.L($"The server '{request.ServerId}' is not trusted on this computer. Add it with 'lantern-helper trust add'.", $"サーバー '{request.ServerId}' はこのコンピューターで信頼されていません。'lantern-helper trust add' で追加してください。"), timings);
        timings.ParseMs = Lap(watch);

        (LaunchDescriptor? descriptor, string? redeemError) = await redeemClient.RedeemAsync(server, request.Ticket, cancellationToken);
        timings.RedeemMs = Lap(watch);
        if (descriptor == null) return Fail(ActivationStatus.Rejected, redeemError!, timings, server: server.Id);

        (Plan? plan, string? planError) = BuildPlan(config, server, descriptor);
        timings.ValidateMs = Lap(watch);
        if (plan == null) return Fail(ActivationStatus.Rejected, planError!, timings, descriptor.Operation, server.Id);

        ConfirmationRequest prompt = BuildPrompt(server, descriptor, plan);
        timings.ConfirmationShownMs = Lap(watch);
        ConfirmationResult answer = confirmation.Confirm(prompt);
        timings.ConfirmationWaitMs = Lap(watch);
        if (answer == ConfirmationResult.Cancelled)
            return new ActivationResult(ActivationStatus.Cancelled, Text.L("Cancelled by the user.", "ユーザーによってキャンセルされました。"), descriptor.Operation, server.Id) { Timings = timings };
        if (answer != ConfirmationResult.Confirmed)
            return Fail(ActivationStatus.Failed, Text.L("A confirmation dialog could not be shown, so nothing was opened. A graphical desktop session is required.", "確認ダイアログを表示できなかったため、何も開いていません。グラフィカルなデスクトップ セッションが必要です。"), timings, descriptor.Operation, server.Id);

        LaunchAttempt attempt = descriptor.Operation switch
        {
            DesktopLaunchOperation.OpenOriginal => launcher.OpenWithDefaultApplication(plan.Target),
            DesktopLaunchOperation.RevealFile => launcher.RevealFile(plan.Target),
            DesktopLaunchOperation.OpenDirectory => launcher.OpenDirectory(plan.Directory),
            DesktopLaunchOperation.OpenInEditor => launcher.StartEditor(plan.EditorExecutable!, VisualStudioCode.Arguments(plan.Target, descriptor.Location?.StartLine)),
            _ => new LaunchAttempt(false, "Unsupported operation."),
        };
        timings.LaunchMs = Lap(watch);
        return attempt.Started
            ? new ActivationResult(ActivationStatus.LaunchRequested, attempt.Detail, descriptor.Operation, server.Id) { Timings = timings }
            : Fail(ActivationStatus.Failed, attempt.Detail, timings, descriptor.Operation, server.Id);
    }

    public sealed record Plan(string Target, string Directory, string LocalRoot, bool NetworkRoot, bool RevisionChanged, string? EditorExecutable);

    /// <summary>Resolves and validates everything; nothing is launched here.</summary>
    public (Plan? Plan, string? Error) BuildPlan(HelperConfiguration config, TrustedServer server, LaunchDescriptor descriptor)
    {
        if (LaunchDescriptorRules.Validate(descriptor) is { } invalid) return (null, Text.L("The launch descriptor was rejected: ", "起動情報が拒否されました: ") + invalid);

        // Only roots approved for this server are considered; there is no search for similar names.
        SourceRoot? root = server.SourceRoots.SingleOrDefault(r => r.RootId == descriptor.Source.RootId);
        if (root == null)
            return (null, Text.L($"The source folder of this document is not approved on this computer. Approve it with 'lantern-helper root add --server {server.Id} --root-id {descriptor.Source.RootId} --path <local folder>'.", $"このドキュメントの格納フォルダーはこのコンピューターで承認されていません。'lantern-helper root add --server {server.Id} --root-id {descriptor.Source.RootId} --path <ローカル フォルダー>' で承認してください。"));
        if (LocalPaths.ValidateRoot(root.LocalRoot, platform, root.AllowNetworkPath) is { } rootError) return (null, rootError);

        IReadOnlyList<string> components = LaunchDescriptorRules.Components(descriptor.Source.RelativePath)!;
        (string? target, string? pathError) = LocalPaths.Resolve(root.LocalRoot, components, platform);
        if (target == null) return (null, pathError);

        string? fileError = fileSystem.ValidateTarget(root.LocalRoot, target);
        if (fileError != null) return (null, fileError);

        if (LaunchPolicy.CheckExtension(descriptor.Operation, target) is { } typeError) return (null, typeError);
        if (descriptor.Operation == DesktopLaunchOperation.OpenOriginal)
        {
            byte[] header;
            try { header = fileSystem.ReadHeader(target, 64); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return (null, Text.L("The file cannot be read with your permissions.", "現在のアクセス許可ではこのファイルを読み取れません。")); }
            if (LaunchPolicy.CheckContent(header) is { } contentError) return (null, contentError);
        }

        string? editor = null;
        if (descriptor.Operation == DesktopLaunchOperation.OpenInEditor)
        {
            if (config.Editor == null) return (null, Text.L("No editor is configured. Set Visual Studio Code with 'lantern-helper editor set --path <Code executable>'.", "エディターが構成されていません。'lantern-helper editor set --path <Code の実行ファイル>' で Visual Studio Code を設定してください。"));
            if (config.Editor.Validate() is { } editorError) return (null, editorError);
            if (!File.Exists(config.Editor.ExecutablePath)) return (null, Text.L("The configured Visual Studio Code executable was not found.", "構成された Visual Studio Code の実行ファイルが見つかりません。"));
            editor = config.Editor.ExecutablePath;
        }

        bool changed = false;
        if (descriptor.Source.Revision is { } indexed && fileSystem.Revision(target) is { } current)
        {
            if (indexed.Size is long size && size != current.Size) changed = true;
            if (indexed.LastWriteTimeUtc is DateTimeOffset written && (current.LastWriteTimeUtc - written).Duration() > TimeSpan.FromSeconds(2)) changed = true;
        }

        char sep = platform == PathPlatform.Windows ? '\\' : '/';
        string directory = target[..target.LastIndexOf(sep)];
        if (directory.Length == 0) directory = "/";
        if (platform == PathPlatform.Windows && directory.Length == 2 && directory[1] == ':') directory += '\\';
        return (new Plan(target, directory, root.LocalRoot, LocalPaths.IsNetworkRoot(root.LocalRoot, platform), changed, editor), null);
    }

    public ConfirmationRequest BuildPrompt(TrustedServer server, LaunchDescriptor descriptor, Plan plan)
    {
        DesktopLaunchOperation op = descriptor.Operation;
        List<(string, string)> details =
        [
            (Text.Get("label.server"), string.IsNullOrWhiteSpace(server.DisplayName) ? server.Id : $"{server.DisplayName} ({server.Id})"),
            (Text.Get("label.document"), descriptor.DisplayName),
            op == DesktopLaunchOperation.OpenDirectory ? (Text.Get("label.folder"), plan.Directory) : (Text.Get("label.file"), plan.Target),
        ];
        string? location = Text.Location(descriptor.Location);
        List<string> warnings = [];
        if (location != null)
        {
            details.Add((Text.Get("label.location"), location));
            bool editorLine = op == DesktopLaunchOperation.OpenInEditor && descriptor.Location?.StartLine != null;
            if (!editorLine && op == DesktopLaunchOperation.OpenOriginal) warnings.Add(Text.Format("warn.navigation", location));
        }
        string application = op switch
        {
            DesktopLaunchOperation.OpenOriginal => Text.Format("app.OpenOriginal", Path.GetExtension(plan.Target).TrimStart('.').ToUpperInvariant()),
            DesktopLaunchOperation.OpenInEditor => Text.Get("app.OpenInEditor"),
            _ => Text.Get(platform == PathPlatform.Windows ? "app.RevealFile.win" : "app.RevealFile.linux"),
        };
        details.Add((Text.Get("label.application"), application));
        if (plan.RevisionChanged) warnings.Add(Text.Get("warn.changed"));
        if (plan.NetworkRoot) warnings.Add(Text.Get("warn.network"));
        if (op == DesktopLaunchOperation.OpenDirectory) warnings.Add(Text.Get("warn.folder"));
        return new ConfirmationRequest(Text.Get("product"), Text.Get("q." + op), details, warnings, Text.Get("btn." + op), Text.Get("btn.cancel"));
    }

    private static ActivationResult Fail(ActivationStatus status, string message, ActivationTimings timings, DesktopLaunchOperation? op = null, string? server = null) =>
        new(status, message, op, server) { Timings = timings };

    private static double Lap(Stopwatch watch)
    {
        double ms = watch.Elapsed.TotalMilliseconds;
        watch.Restart();
        return Math.Round(ms, 2);
    }
}
