using Lantern.DesktopProtocol;

namespace Lantern.DesktopHelper.Tests;

[Trait("Category", "Unit")]
public sealed class LaunchPolicyTests
{
    [Theory]
    [InlineData("LightProbe.pdf")]
    [InlineData("CEDEC2012.pptx")]
    [InlineData("Budget.XLSX")]
    [InlineData("notes.md")]
    public void PermittedDocumentFormats(string name) =>
        Assert.Null(LaunchPolicy.CheckExtension(DesktopLaunchOperation.OpenOriginal, "/d/" + name));

    [Theory]
    [InlineData("setup.exe")]
    [InlineData("tool.com")]
    [InlineData("installer.msi")]
    [InlineData("screen.scr")]
    [InlineData("link.lnk")]
    [InlineData("site.url")]
    [InlineData("app.desktop")]
    [InlineData("app.AppImage")]
    [InlineData("lib.dll")]
    [InlineData("tool.jar")]
    [InlineData("page.hta")]
    [InlineData("settings.reg")]
    [InlineData("noextension")]
    public void ProhibitedExecutableFormats(string name) =>
        Assert.NotNull(LaunchPolicy.CheckExtension(DesktopLaunchOperation.OpenOriginal, "/d/" + name));

    [Theory]
    [InlineData("run.bat")]
    [InlineData("run.cmd")]
    [InlineData("run.ps1")]
    [InlineData("run.vbs")]
    [InlineData("run.js")]
    [InlineData("run.wsf")]
    [InlineData("run.sh")]
    [InlineData("macro.docm")]
    [InlineData("macro.xlsm")]
    [InlineData("macro.pptm")]
    [InlineData("show.ppsx")]
    public void ProhibitedScriptAndMacroFormats(string name) =>
        Assert.NotNull(LaunchPolicy.CheckExtension(DesktopLaunchOperation.OpenOriginal, "/d/" + name));

    [Fact]
    public void ScriptsMayBeOpenedInTheEditorButNotExecuted()
    {
        Assert.Null(LaunchPolicy.CheckExtension(DesktopLaunchOperation.OpenInEditor, "/d/build.ps1"));
        Assert.NotNull(LaunchPolicy.CheckExtension(DesktopLaunchOperation.OpenOriginal, "/d/build.ps1"));
    }

    [Theory]
    [InlineData("app.exe")]
    [InlineData("report.pdf")]
    [InlineData("image.png")]
    public void EditorRejectsBinaryFormats(string name) =>
        Assert.NotNull(LaunchPolicy.CheckExtension(DesktopLaunchOperation.OpenInEditor, "/d/" + name));

    [Fact]
    public void RevealAndOpenDirectoryDoNotDependOnFileType()
    {
        Assert.Null(LaunchPolicy.CheckExtension(DesktopLaunchOperation.RevealFile, "/d/setup.exe"));
        Assert.Null(LaunchPolicy.CheckExtension(DesktopLaunchOperation.OpenDirectory, "/d/setup.exe"));
    }

    [Fact]
    public void ExecutableContentWithDocumentExtensionIsRejected()
    {
        Assert.NotNull(LaunchPolicy.CheckContent("MZ\x90\0"u8));
        Assert.NotNull(LaunchPolicy.CheckContent([0x7F, (byte)'E', (byte)'L', (byte)'F', 2]));
        Assert.NotNull(LaunchPolicy.CheckContent("#!/bin/sh\n"u8));
        Assert.Null(LaunchPolicy.CheckContent("%PDF-1.7"u8));
        Assert.Null(LaunchPolicy.CheckContent([]));
    }

    [Fact]
    public void VisualStudioCodeArgumentsUseGotoWithValidatedLine()
    {
        Assert.Equal(["--goto", @"D:\Projects\Rendering\Shaders\Lighting.hlsl:128"],
            VisualStudioCode.Arguments(@"D:\Projects\Rendering\Shaders\Lighting.hlsl", 128));
        Assert.Equal(["/src/シェーダー 2/Lighting.hlsl"], VisualStudioCode.Arguments("/src/シェーダー 2/Lighting.hlsl", null));
        Assert.Equal(["/src/a.c"], VisualStudioCode.Arguments("/src/a.c", 0));
    }

    [Fact]
    public void PathWithSpacesAndMetacharactersStaysOneArgument()
    {
        IReadOnlyList<string> args = VisualStudioCode.Arguments("/src/a b; rm -rf ~ $(id).c", 3);
        Assert.Equal(2, args.Count);
        Assert.Equal("/src/a b; rm -rf ~ $(id).c:3", args[1]);
    }

    [Fact]
    public void EditorExecutableMustBeTheRealProgram()
    {
        Assert.NotNull(VisualStudioCode.ValidateExecutable("code"));
        Assert.NotNull(VisualStudioCode.ValidateExecutable(""));
        if (OperatingSystem.IsWindows())
        {
            Assert.Null(VisualStudioCode.ValidateExecutable(@"C:\Users\u\AppData\Local\Programs\Microsoft VS Code\Code.exe"));
            Assert.NotNull(VisualStudioCode.ValidateExecutable(@"C:\Users\u\AppData\Local\Programs\Microsoft VS Code\bin\code.cmd"));
            Assert.NotNull(VisualStudioCode.ValidateExecutable(@"C:\Windows\System32\cmd.exe"));
        }
        else
        {
            Assert.Null(VisualStudioCode.ValidateExecutable("/usr/bin/code"));
            Assert.NotNull(VisualStudioCode.ValidateExecutable("/bin/sh"));
        }
    }
}
