using Lantern.DesktopHelper.Platform;

namespace Lantern.DesktopHelper.Tests;

[Trait("Category", "Unit")]
public sealed class ConfigurationTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lantern-helper-config-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (DirectoryNotFoundException) { }
    }

    private static string LocalRoot => OperatingSystem.IsWindows() ? @"D:\Projects" : "/home/user/projects";

    [Theory]
    [InlineData("https://lantern.example.com", false, true)]
    [InlineData("https://lantern.example.com/search-base", false, true)]
    [InlineData("http://lantern.example.com", true, false)]   // plain HTTP only on loopback
    [InlineData("http://localhost:5000", false, false)]      // loopback HTTP needs explicit opt-in
    [InlineData("http://localhost:5000", true, true)]
    [InlineData("http://127.0.0.1:5000", true, true)]
    [InlineData("https://user:pass@lantern.example.com", false, false)]
    [InlineData("https://lantern.example.com/?x=1", false, false)]
    [InlineData("https://lantern.example.com/#f", false, false)]
    [InlineData("ftp://lantern.example.com", false, false)]
    [InlineData("lantern.example.com", false, false)]
    public void TrustedServerAddressRules(string url, bool loopbackHttp, bool valid)
    {
        TrustedServer server = new() { Id = "lantern", BaseUrl = url, AllowLoopbackHttp = loopbackHttp };
        Assert.Equal(valid, server.Validate() == null);
    }

    [Theory]
    [InlineData("Lantern")]
    [InlineData("")]
    [InlineData("a b")]
    [InlineData("../x")]
    public void ServerIdsAreRestricted(string id) =>
        Assert.NotNull(new TrustedServer { Id = id, BaseUrl = "https://x.example" }.Validate());

    [Fact]
    public void SaveAndLoadRoundTrip()
    {
        ConfigurationStore store = new(_dir);
        HelperConfiguration config = new()
        {
            TrustedServers = [new TrustedServer { Id = "office", BaseUrl = "https://lantern.example", SourceRoots = [new SourceRoot { RootId = LaunchDescriptorTests.RootId, LocalRoot = LocalRoot }] }],
        };
        store.Save(config);
        (HelperConfiguration? loaded, string? error) = store.Load();
        Assert.Null(error);
        Assert.Equal(LocalRoot, loaded!.TrustedServers[0].SourceRoots[0].LocalRoot);
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(store.FilePath));
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    [Fact]
    public void MissingConfigurationIsEmpty()
    {
        (HelperConfiguration? config, string? error) = new ConfigurationStore(_dir).Load();
        Assert.Null(error);
        Assert.Empty(config!.TrustedServers);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("{\"version\":1,\"trustedServers\":[],\"autoTrust\":true}")]
    [InlineData("{\"version\":2,\"trustedServers\":[]}")]
    [InlineData("{\"version\":1,\"trustedServers\":[{\"id\":\"x\",\"baseUrl\":\"http://evil.example\"}]}")]
    public void MalformedOrUnsafeConfigurationIsNeverUsed(string json)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "config.json"), json);
        (HelperConfiguration? config, string? error) = new ConfigurationStore(_dir).Load();
        Assert.Null(config);
        Assert.NotNull(error);
    }

    [Fact]
    public void SavingInvalidConfigurationThrows() =>
        Assert.Throws<InvalidOperationException>(() => new ConfigurationStore(_dir).Save(new HelperConfiguration
        {
            TrustedServers = [new TrustedServer { Id = "x", BaseUrl = "http://evil.example" }],
        }));

    [Fact]
    public void UncRootWithoutApprovalIsInvalidOnWindows()
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.NotNull(new SourceRoot { RootId = LaunchDescriptorTests.RootId, LocalRoot = @"\\fileserver\reference" }.Validate());
        Assert.Null(new SourceRoot { RootId = LaunchDescriptorTests.RootId, LocalRoot = @"\\fileserver\reference", AllowNetworkPath = true }.Validate());
    }

    [Fact]
    public void CommandLineConfigurationAddsAndRemovesEntries()
    {
        ConfigurationStore store = new(_dir);
        Directory.CreateDirectory(Path.Combine(_dir, "root"));
        string root = Path.Combine(_dir, "root");
        Assert.Equal(0, HelperProgram.Configure(["trust", "add", "--id", "office", "--url", "https://lantern.example", "--name", "Office Lantern"], store));
        Assert.Equal(0, HelperProgram.Configure(["root", "add", "--server", "office", "--root-id", LaunchDescriptorTests.RootId.ToUpperInvariant(), "--path", root], store));
        Assert.Throws<InvalidOperationException>(() => HelperProgram.Configure(["root", "add", "--server", "office", "--root-id", LaunchDescriptorTests.RootId, "--path", root], store));
        Assert.Throws<InvalidOperationException>(() => HelperProgram.Configure(["trust", "add", "--id", "bad", "--url", "http://evil.example"], store));
        HelperConfiguration config = store.Load().Configuration!;
        Assert.Equal(LaunchDescriptorTests.RootId, config.TrustedServers.Single().SourceRoots.Single().RootId);
        Assert.Equal(0, HelperProgram.Configure(["trust", "remove", "--id", "office"], store));
        Assert.Empty(store.Load().Configuration!.TrustedServers);
    }

    [Fact]
    public void ConfigurationDirectoryOverrideMustBeAbsolute()
    {
        const string Variable = "LANTERN_DESKTOP_HELPER_CONFIG_DIR";
        string? previous = Environment.GetEnvironmentVariable(Variable);
        try
        {
            Environment.SetEnvironmentVariable(Variable, _dir);
            Assert.Equal(Path.Combine(_dir, "config.json"), ConfigurationStore.Default().FilePath);
            Environment.SetEnvironmentVariable(Variable, "relative-dir");
            Assert.NotEqual(Path.GetFullPath(Path.Combine("relative-dir", "config.json")), ConfigurationStore.Default().FilePath);
            Assert.True(Path.IsPathFullyQualified(ConfigurationStore.Default().FilePath));
        }
        finally
        {
            Environment.SetEnvironmentVariable(Variable, previous);
        }
    }
}

[Trait("Category", "Unit")]
public sealed class RegistrationTests
{
    [Fact]
    public void WindowsCommandRunsHelperDirectlyWithQuotedArgument()
    {
        // Command() only formats a string (no registry access), so it is safe to test on every platform.
#pragma warning disable CA1416
        Assert.Equal("\"C:\\Users\\山田 太郎\\Lantern Helper\\lantern-helper.exe\" activate \"%1\"",
            WindowsProtocolRegistration.Command(@"C:\Users\山田 太郎\Lantern Helper\lantern-helper.exe"));
#pragma warning restore CA1416
    }

    [Theory]
    [InlineData("/home/user/.local/bin/lantern-helper", "\"/home/user/.local/bin/lantern-helper\"")]
    [InlineData("/home/a b/lantern-helper", "\"/home/a b/lantern-helper\"")]
    [InlineData("/home/a\"b/$x`y/100%/lantern-helper", "\"/home/a\\\\\"b/\\\\$x\\\\`y/100%%/lantern-helper\"")]
    [InlineData("/home/a\\b/lantern-helper", "\"/home/a\\\\\\\\b/lantern-helper\"")]
    public void DesktopEntryExecIsQuotedPerSpecification(string path, string expected) =>
        Assert.Equal(expected, LinuxProtocolRegistration.QuoteExecArgument(path));

    [Fact]
    public void DesktopEntryDeclaresOnlyTheSchemeHandler()
    {
        string entry = LinuxProtocolRegistration.DesktopEntry("/opt/lantern/lantern-helper", null);
        Assert.Contains("Exec=\"/opt/lantern/lantern-helper\" activate %u", entry);
        Assert.Contains("MimeType=x-scheme-handler/lantern;", entry);
        Assert.Contains("NoDisplay=true", entry);
        Assert.Contains("Terminal=false", entry);
        Assert.DoesNotContain("sh -c", entry);
    }

    [Fact]
    public void NewlinesInExecutablePathAreRejected() =>
        Assert.Throws<ArgumentException>(() => LinuxProtocolRegistration.QuoteExecArgument("/a\nExec=/bin/sh"));

    [Fact]
    public void FileUrisAreFullyPercentEncoded()
    {
        Assert.Equal("file:///home/u/a%20b/%E6%97%A5%27%2C%22.pdf", SystemTools.FileUri("/home/u/a b/日',\".pdf"));
        Assert.Throws<ArgumentException>(() => SystemTools.FileUri("relative/a.pdf"));
    }
}
