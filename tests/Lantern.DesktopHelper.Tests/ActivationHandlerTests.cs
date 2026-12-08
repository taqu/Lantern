using Lantern.DesktopProtocol;

namespace Lantern.DesktopHelper.Tests;

/// <summary>The whole activation pipeline with fake network, filesystem, confirmation and launcher.</summary>
[Trait("Category", "Unit")]
public sealed class ActivationHandlerTests : IDisposable
{
    private static readonly string Ticket = new('T', 43);
    private static string Uri(string server = "office") => $"lantern://open?version=1&server={server}&ticket={Ticket}";
    private const string Root = @"D:\Documents";

    private readonly HelperConfiguration _config = new()
    {
        TrustedServers =
        [
            new TrustedServer
            {
                Id = "office", DisplayName = "Office Lantern", BaseUrl = "https://lantern.example.test",
                SourceRoots = [new SourceRoot { RootId = LaunchDescriptorTests.RootId, LocalRoot = Root }],
            },
        ],
    };
    private readonly FakeFileSystem _files = new();
    private readonly FakeLauncher _launcher = new();
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "lantern-helper-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_temp, true); } catch (DirectoryNotFoundException) { }
    }

    private (ActivationHandler Handler, FakeRedeemClient Redeem, FakeConfirmation Confirm) Create(LaunchDescriptor? descriptor, ConfirmationResult answer = ConfirmationResult.Confirmed, string? redeemError = null)
    {
        FakeRedeemClient redeem = new(_ => (descriptor, redeemError));
        FakeConfirmation confirm = new(answer);
        return (new ActivationHandler(() => (_config, null), redeem, _files, confirm, _launcher, PathPlatform.Windows), redeem, confirm);
    }

    [Fact]
    public async Task AuthorizedPdfOpensOriginalAfterConfirmation_FixtureA()
    {
        using CultureScope culture = new("en-US");
        _files.Files.Add(@"D:\Documents\Rendering\LightProbe.pdf");
        var (handler, _, confirm) = Create(LaunchDescriptorTests.Valid(relativePath: "Rendering/LightProbe.pdf"));

        ActivationResult result = await handler.HandleAsync(Uri());

        Assert.Equal(ActivationStatus.LaunchRequested, result.Status);
        Assert.Equal([("open", @"D:\Documents\Rendering\LightProbe.pdf", (IReadOnlyList<string>?)null)], _launcher.Calls);
        ConfirmationRequest prompt = Assert.Single(confirm.Requests);
        Assert.Contains(prompt.Details, d => d.Value == "Office Lantern (office)");
        Assert.Contains(prompt.Details, d => d.Value == @"D:\Documents\Rendering\LightProbe.pdf");
        Assert.Contains(prompt.Details, d => d.Value.Contains("PDF"));
    }

    [Fact]
    public async Task UserCancellationPreventsLaunching()
    {
        _files.Files.Add(@"D:\Documents\Reports\LightProbe.pdf");
        var (handler, _, _) = Create(LaunchDescriptorTests.Valid(), ConfirmationResult.Cancelled);
        Assert.Equal(ActivationStatus.Cancelled, (await handler.HandleAsync(Uri())).Status);
        Assert.Empty(_launcher.Calls);
    }

    [Fact]
    public async Task MissingConfirmationInterfaceFailsClosed()
    {
        _files.Files.Add(@"D:\Documents\Reports\LightProbe.pdf");
        var (handler, _, _) = Create(LaunchDescriptorTests.Valid(), ConfirmationResult.Unavailable);
        ActivationResult result = await handler.HandleAsync(Uri());
        Assert.Equal(ActivationStatus.Failed, result.Status);
        Assert.Empty(_launcher.Calls);
    }

    [Fact]
    public async Task UntrustedServerIsNeverContacted()
    {
        var (handler, redeem, confirm) = Create(LaunchDescriptorTests.Valid());
        ActivationResult result = await handler.HandleAsync(Uri("attacker"));
        Assert.Equal(ActivationStatus.Rejected, result.Status);
        Assert.Contains("not trusted", result.Message);
        Assert.Empty(redeem.Calls);
        Assert.Empty(confirm.Requests);
        Assert.Empty(_launcher.Calls);
    }

    [Fact]
    public async Task MalformedActivationIsRejectedBeforeAnyNetworkRequest_FixtureE()
    {
        var (handler, redeem, _) = Create(LaunchDescriptorTests.Valid());
        ActivationResult result = await handler.HandleAsync(@"lantern://open?path=C:\Windows\System32\example.exe");
        Assert.Equal(ActivationStatus.Rejected, result.Status);
        Assert.Empty(redeem.Calls);
        Assert.Empty(_launcher.Calls);
    }

    [Theory]
    [InlineData("The launch link has expired. Select the action in Lantern again.")]
    [InlineData("Access to this document is no longer allowed.")] // Fixture F: revoked source
    [InlineData("The launch link is not valid or has already been used. Select the action in Lantern again.")]
    public async Task RejectedRedemptionLaunchesNothing(string error)
    {
        var (handler, _, confirm) = Create(null, redeemError: error);
        ActivationResult result = await handler.HandleAsync(Uri());
        Assert.Equal(ActivationStatus.Rejected, result.Status);
        Assert.Equal(error, result.Message);
        Assert.Empty(confirm.Requests);
        Assert.Empty(_launcher.Calls);
    }

    [Fact]
    public async Task UnknownRootIsRejectedWithApprovalGuidance()
    {
        LaunchDescriptor d = LaunchDescriptorTests.Valid() with { Source = LaunchDescriptorTests.Valid().Source with { RootId = Guid.NewGuid().ToString("D") } };
        var (handler, _, confirm) = Create(d);
        ActivationResult result = await handler.HandleAsync(Uri());
        Assert.Equal(ActivationStatus.Rejected, result.Status);
        Assert.Contains("lantern-helper root add --server office", result.Message);
        Assert.Empty(confirm.Requests);
    }

    [Fact]
    public async Task RootApprovedForAnotherServerIsNotUsed()
    {
        _config.TrustedServers.Add(new TrustedServer { Id = "other", BaseUrl = "https://other.example.test" });
        _files.Files.Add(@"D:\Documents\Reports\LightProbe.pdf");
        var (handler, _, _) = Create(LaunchDescriptorTests.Valid());
        ActivationResult result = await handler.HandleAsync(Uri("other"));
        Assert.Equal(ActivationStatus.Rejected, result.Status);
        Assert.Empty(_launcher.Calls);
    }

    [Fact]
    public async Task TraversalInDescriptorIsRejectedEvenIfServerSendsIt()
    {
        LaunchDescriptor d = LaunchDescriptorTests.Valid() with { Source = LaunchDescriptorTests.Valid().Source with { RelativePath = "../../Windows/System32/calc.exe" } };
        var (handler, _, confirm) = Create(d);
        Assert.Equal(ActivationStatus.Rejected, (await handler.HandleAsync(Uri())).Status);
        Assert.Empty(confirm.Requests);
    }

    [Fact]
    public async Task ExecutableTargetIsNeverOpenedWithDefaultApplication()
    {
        _files.Files.Add(@"D:\Documents\Tools\setup.exe");
        var (handler, _, confirm) = Create(LaunchDescriptorTests.Valid(relativePath: "Tools/setup.exe"));
        ActivationResult result = await handler.HandleAsync(Uri());
        Assert.Equal(ActivationStatus.Rejected, result.Status);
        Assert.Empty(confirm.Requests);
        Assert.Empty(_launcher.Calls);
    }

    [Fact]
    public async Task ExecutableDisguisedAsPdfIsRejected()
    {
        _files.Files.Add(@"D:\Documents\Reports\LightProbe.pdf");
        _files.Headers[@"D:\Documents\Reports\LightProbe.pdf"] = "MZ\x90\0"u8.ToArray();
        var (handler, _, _) = Create(LaunchDescriptorTests.Valid());
        Assert.Equal(ActivationStatus.Rejected, (await handler.HandleAsync(Uri())).Status);
        Assert.Empty(_launcher.Calls);
    }

    [Fact]
    public async Task SymbolicLinkEscapeReportedByFilesystemIsRejected_FixtureG()
    {
        _files.Errors[@"D:\Documents\Reports\LightProbe.pdf"] = "The path contains a symbolic link, junction or reparse point.";
        var (handler, _, confirm) = Create(LaunchDescriptorTests.Valid());
        ActivationResult result = await handler.HandleAsync(Uri());
        Assert.Equal(ActivationStatus.Rejected, result.Status);
        Assert.Contains("symbolic link", result.Message);
        Assert.Empty(confirm.Requests);
    }

    [Fact]
    public async Task MissingFileIsReportedAndNothingIsSubstituted()
    {
        _files.Files.Add(@"D:\Documents\Reports\LightProbe-old.pdf");
        var (handler, _, _) = Create(LaunchDescriptorTests.Valid());
        ActivationResult result = await handler.HandleAsync(Uri());
        Assert.Equal(ActivationStatus.Rejected, result.Status);
        Assert.Contains("does not exist", result.Message);
        Assert.Empty(_launcher.Calls);
    }

    [Fact]
    public async Task RevealAndOpenDirectoryUseTheValidatedTarget()
    {
        _files.Files.Add(@"D:\Documents\Reports\LightProbe.pdf");
        await Create(LaunchDescriptorTests.Valid(DesktopLaunchOperation.RevealFile)).Handler.HandleAsync(Uri());
        await Create(LaunchDescriptorTests.Valid(DesktopLaunchOperation.OpenDirectory)).Handler.HandleAsync(Uri());
        Assert.Equal(("reveal", @"D:\Documents\Reports\LightProbe.pdf"), (_launcher.Calls[0].Operation, _launcher.Calls[0].Target));
        Assert.Equal(("directory", @"D:\Documents\Reports"), (_launcher.Calls[1].Operation, _launcher.Calls[1].Target));
    }

    [Fact]
    public async Task OpenInEditorRequiresLocallyConfiguredEditor()
    {
        _files.Files.Add(@"D:\Documents\Shaders\Lighting.hlsl");
        LaunchDescriptor d = LaunchDescriptorTests.Valid(DesktopLaunchOperation.OpenInEditor, "Shaders/Lighting.hlsl", new LaunchLocation { StartLine = 128, EndLine = 146 });
        ActivationResult result = await Create(d).Handler.HandleAsync(Uri());
        Assert.Equal(ActivationStatus.Rejected, result.Status);
        Assert.Contains("editor set", result.Message);
        Assert.Empty(_launcher.Calls);
    }

    [Fact]
    public async Task VisualStudioCodeOpensSelectedPassageLine_FixtureC()
    {
        using CultureScope culture = new("en-US");
        Directory.CreateDirectory(_temp);
        string code = Path.Combine(_temp, OperatingSystem.IsWindows() ? "Code.exe" : "code");
        File.WriteAllText(code, "");
        _config.Editor = new EditorSettings { ExecutablePath = code };
        _files.Files.Add(@"D:\Documents\Shaders\Lighting.hlsl");
        LaunchDescriptor d = LaunchDescriptorTests.Valid(DesktopLaunchOperation.OpenInEditor, "Shaders/Lighting.hlsl", new LaunchLocation { StartLine = 420, EndLine = 452 });
        var (handler, _, confirm) = Create(d);

        ActivationResult result = await handler.HandleAsync(Uri());

        Assert.Equal(ActivationStatus.LaunchRequested, result.Status);
        var call = Assert.Single(_launcher.Calls);
        Assert.Equal(("editor", code), (call.Operation, call.Target));
        Assert.Equal(["--goto", @"D:\Documents\Shaders\Lighting.hlsl:420"], call.Arguments);
        Assert.Contains(confirm.Requests[0].Details, x => x.Value.Contains("420") && x.Value.Contains("452"));
    }

    [Fact]
    public async Task UnsupportedNativeNavigationIsExplainedNotAttempted()
    {
        using CultureScope culture = new("en-US");
        _files.Files.Add(@"D:\Documents\Reports\LightProbe.pdf");
        var (handler, _, confirm) = Create(LaunchDescriptorTests.Valid(location: new LaunchLocation { Page = 12 }));
        await handler.HandleAsync(Uri());
        Assert.Contains(confirm.Requests[0].Warnings, w => w.Contains("12"));
        Assert.Equal([("open", @"D:\Documents\Reports\LightProbe.pdf", (IReadOnlyList<string>?)null)], _launcher.Calls);
    }

    [Fact]
    public async Task ChangedFileShowsWarning()
    {
        using CultureScope culture = new("en-US");
        _files.Files.Add(@"D:\Documents\Reports\LightProbe.pdf");
        _files.CurrentRevision = (DateTimeOffset.UtcNow, 999);
        LaunchDescriptor d = LaunchDescriptorTests.Valid() with { Source = LaunchDescriptorTests.Valid().Source with { Revision = new LaunchRevision { Size = 10, LastWriteTimeUtc = DateTimeOffset.UtcNow.AddDays(-3) } } };
        var (handler, _, confirm) = Create(d);
        await handler.HandleAsync(Uri());
        Assert.Contains(confirm.Requests[0].Warnings, w => w.Contains("changed"));
    }

    [Fact]
    public async Task NetworkShareShowsCredentialWarning()
    {
        using CultureScope culture = new("en-US");
        _config.TrustedServers[0].SourceRoots[0] = new SourceRoot { RootId = LaunchDescriptorTests.RootId, LocalRoot = @"\\fileserver\reference", AllowNetworkPath = true };
        _files.Files.Add(@"\\fileserver\reference\Reports\LightProbe.pdf");
        var (handler, _, confirm) = Create(LaunchDescriptorTests.Valid());
        Assert.Equal(ActivationStatus.LaunchRequested, (await handler.HandleAsync(Uri())).Status);
        Assert.Contains(confirm.Requests[0].Warnings, w => w.Contains("network share"));
    }

    [Fact]
    public async Task UnapprovedUncRootIsNotProbed()
    {
        _config.TrustedServers[0].SourceRoots[0] = new SourceRoot { RootId = LaunchDescriptorTests.RootId, LocalRoot = @"\\attacker\share", AllowNetworkPath = false };
        var (handler, _, _) = Create(LaunchDescriptorTests.Valid());
        ActivationResult result = await handler.HandleAsync(Uri());
        Assert.Equal(ActivationStatus.Rejected, result.Status);
        Assert.Contains("--allow-network", result.Message);
        Assert.Empty(_launcher.Calls);
    }

    [Fact]
    public async Task ActivationCannotModifyConfiguration()
    {
        Directory.CreateDirectory(_temp);
        ConfigurationStore store = new(_temp);
        _config.TrustedServers[0].SourceRoots[0].LocalRoot = _temp;
        store.Save(_config);
        byte[] before = File.ReadAllBytes(store.FilePath);
        ActivationHandler handler = new(store.Load, new FakeRedeemClient(_ => (null, "x")), _files, new FakeConfirmation(ConfirmationResult.Confirmed), _launcher, PathPlatform.Windows);

        await handler.HandleAsync("lantern://open?version=1&server=office&ticket=" + Ticket + "&trust=https://evil.example");
        await handler.HandleAsync(Uri());

        Assert.Equal(before, File.ReadAllBytes(store.FilePath));
    }

    [Fact]
    public async Task TicketIsNotEchoedInResults()
    {
        var (handler, _, _) = Create(null, redeemError: "The launch link has expired. Select the action in Lantern again.");
        ActivationResult result = await handler.HandleAsync(Uri());
        Assert.DoesNotContain(Ticket, result.Message);
    }

    [Fact]
    public async Task ConfirmationIsRequiredForEveryOperation()
    {
        _files.Files.Add(@"D:\Documents\Reports\LightProbe.pdf");
        foreach (DesktopLaunchOperation op in new[] { DesktopLaunchOperation.OpenOriginal, DesktopLaunchOperation.RevealFile, DesktopLaunchOperation.OpenDirectory })
        {
            var (handler, _, confirm) = Create(LaunchDescriptorTests.Valid(op), ConfirmationResult.Cancelled);
            await handler.HandleAsync(Uri());
            Assert.Single(confirm.Requests);
        }
        Assert.Empty(_launcher.Calls);
    }

    [Fact]
    public async Task JapaneseConfirmationTextIsAvailable()
    {
        System.Globalization.CultureInfo previous = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            System.Globalization.CultureInfo.CurrentUICulture = new System.Globalization.CultureInfo("ja-JP");
            _files.Files.Add(@"D:\Documents\Reports\LightProbe.pdf");
            var (handler, _, confirm) = Create(LaunchDescriptorTests.Valid(), ConfirmationResult.Cancelled);
            await handler.HandleAsync(Uri());
            Assert.Equal("元のドキュメントを開きますか？", confirm.Requests[0].Question);
            Assert.Equal("キャンセル", confirm.Requests[0].CancelLabel);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = previous;
        }
    }
}
