using Lantern.DesktopProtocol;

namespace Lantern.DesktopHelper.Tests;

[Trait("Category", "Unit")]
public sealed class PathMappingTests
{
    private static string? Map(string root, string relative, PathPlatform platform)
    {
        IReadOnlyList<string>? components = LaunchDescriptorRules.Components(relative);
        if (components == null) return null;
        return LocalPaths.Resolve(root, components, platform).Path;
    }

    [Fact]
    public void WindowsServerToWindowsClient() =>
        Assert.Equal(@"D:\Documents\Rendering\LightProbe.pdf", Map(@"D:\Documents", "Rendering/LightProbe.pdf", PathPlatform.Windows));

    [Fact]
    public void LinuxServerToLinuxClient() =>
        Assert.Equal("/home/user/source/Shaders/Lighting.hlsl", Map("/home/user/source", "Shaders/Lighting.hlsl", PathPlatform.Unix));

    [Fact]
    public void LinuxServerToWindowsClient_FixtureD() =>
        // Server /srv/source (root ID) + Rendering/Shaders/Lighting.hlsl → client D:\Projects
        Assert.Equal(@"D:\Projects\Rendering\Shaders\Lighting.hlsl", Map(@"D:\Projects", "Rendering/Shaders/Lighting.hlsl", PathPlatform.Windows));

    [Fact]
    public void WindowsServerToLinuxClient() =>
        Assert.Equal("/mnt/reference/CEDEC/CEDEC2012.pptx", Map("/mnt/reference", "CEDEC/CEDEC2012.pptx", PathPlatform.Unix));

    [Fact]
    public void UncRootMapping_FixtureB()
    {
        Assert.Null(LocalPaths.ValidateRoot(@"\\fileserver\reference", PathPlatform.Windows, allowNetwork: true));
        Assert.Equal(@"\\fileserver\reference\CEDEC\CEDEC2012.pptx", Map(@"\\fileserver\reference", "CEDEC/CEDEC2012.pptx", PathPlatform.Windows));
    }

    [Fact]
    public void UncRootRequiresExplicitApproval() =>
        Assert.Contains("--allow-network", LocalPaths.ValidateRoot(@"\\fileserver\reference", PathPlatform.Windows, allowNetwork: false));

    [Theory]
    [InlineData(@"\\fileserver")]
    [InlineData(@"\\?\C:\Documents")]
    [InlineData(@"\\.\PhysicalDrive0")]
    [InlineData(@"\\?\UNC\server\share")]
    [InlineData(@"Documents")]
    [InlineData(@"C:Documents")]
    [InlineData(@"D:\Docs\CON")]
    [InlineData(@"D:\Docs\a:b")]
    public void InvalidWindowsRootsAreRejected(string root) =>
        Assert.NotNull(LocalPaths.ValidateRoot(root, PathPlatform.Windows, allowNetwork: true));

    [Theory]
    [InlineData("relative/path")]
    [InlineData("")]
    [InlineData("/home/user/../x")]
    public void InvalidLinuxRootsAreRejected(string root) =>
        Assert.NotNull(LocalPaths.ValidateRoot(root, PathPlatform.Unix, allowNetwork: false));

    [Fact]
    public void UnicodeAndSpacesArePreserved()
    {
        Assert.Equal(@"D:\資料 2024\レンダリング\ライトプローブ 解説.pdf", Map(@"D:\資料 2024", "レンダリング/ライトプローブ 解説.pdf", PathPlatform.Windows));
        Assert.Equal("/home/user/My Docs/日本語 ファイル.md", Map("/home/user/My Docs", "日本語 ファイル.md", PathPlatform.Unix));
    }

    [Fact]
    public void SiblingDirectoryIsNeverMatched()
    {
        // D:\Docs never resolves into D:\DocsBackup: components only ever extend the root.
        Assert.Equal(@"D:\Docs\DocsBackup\a.pdf", Map(@"D:\Docs", "DocsBackup/a.pdf", PathPlatform.Windows));
        Assert.Null(Map(@"D:\Docs", "../DocsBackup/a.pdf", PathPlatform.Windows));
        Assert.Equal("/srv/documents/documents-backup/a.pdf", Map("/srv/documents", "documents-backup/a.pdf", PathPlatform.Unix));
    }

    [Theory]
    [InlineData("Reports/CON.pdf")]
    [InlineData("Reports/nul")]
    [InlineData("Reports/COM1.txt")]
    [InlineData("Reports/a.pdf:Zone.Identifier")]   // alternate data stream
    [InlineData("Reports/a.pdf::$DATA")]
    [InlineData("Reports/a.pdf.")]                  // trailing dot is stripped by Win32
    [InlineData("Reports/a.pdf ")]
    [InlineData("Reports/a?.pdf")]
    [InlineData("Reports/a*.pdf")]
    [InlineData("Reports/a|b.pdf")]
    [InlineData("Reports/\"a\".pdf")]
    public void WindowsUnsafeNamesAreRejected(string relative) =>
        Assert.Null(Map(@"D:\Docs", relative, PathPlatform.Windows));

    [Fact]
    public void NamesValidOnLinuxStayValidThere() =>
        Assert.Equal("/data/a:b.txt", Map("/data", "a:b.txt", PathPlatform.Unix));

    [Theory]
    [InlineData("a & b.pdf")]
    [InlineData("a;rm -rf ~.pdf")]
    [InlineData("$(id).pdf")]
    [InlineData("`id`.pdf")]
    [InlineData("a%PATH%.pdf")]
    [InlineData("-rf.pdf")]
    [InlineData("'quoted'.pdf")]
    public void ShellMetacharactersAreKeptLiterallyInOneComponent(string name)
    {
        string? path = Map("/data", name, PathPlatform.Unix);
        Assert.Equal("/data/" + name, path);
    }

    [Fact]
    public void DriveRootIsHandled() =>
        Assert.Equal(@"D:\a.pdf", Map(@"D:\", "a.pdf", PathPlatform.Windows));

    [Fact]
    public void AmbiguousMappingsAreRejectedByConfiguration()
    {
        TrustedServer server = new()
        {
            Id = "lantern",
            BaseUrl = "https://lantern.example",
            SourceRoots =
            [
                new SourceRoot { RootId = LaunchDescriptorTests.RootId, LocalRoot = OperatingSystem.IsWindows() ? @"C:\A" : "/a" },
                new SourceRoot { RootId = LaunchDescriptorTests.RootId, LocalRoot = OperatingSystem.IsWindows() ? @"C:\B" : "/b" },
            ],
        };
        Assert.Contains("ambiguous", server.Validate());
    }

    [Fact]
    public void BidiOverridesInFileNamesAreRejected() =>
        Assert.Null(LaunchDescriptorRules.Components("Reports/invoice\u202Efdp.exe"));
}
