using Lantern.Core.Search;

namespace Lantern.IntegrationTests.Crawling;

[Trait("Category", "Unit")]
public sealed class PathNormalizationTests
{
    [SkippableTheory]
    [InlineData(@"C:\Documents", @"C:\Documents")]
    [InlineData(@"C:\Documents\", @"C:\Documents")]
    [InlineData(@"C:/Documents", @"C:\Documents")]
    [InlineData(@"C:\Documents\SubDir\..\SubDir", @"C:\Documents\SubDir")]
    public void DriveLetterPathsNormalize(string input, string expected)
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "Windows path syntax.");
        string result = DocumentIdentity.FilePath(input);
        Assert.Equal(expected, result, StringComparer.OrdinalIgnoreCase);
    }

    [SkippableTheory]
    [InlineData(@"\\server\share", @"\\server\share")]
    [InlineData(@"\\server\share\", @"\\server\share")]
    [InlineData(@"//server/share", @"\\server\share")]
    public void UncPathsNormalize(string input, string expected)
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "Windows path syntax.");
        string result = DocumentIdentity.FilePath(input);
        Assert.Equal(expected, result, StringComparer.OrdinalIgnoreCase);
    }

    [SkippableTheory]
    [InlineData("/")]
    [InlineData("/documents")]
    [InlineData("/documents/")]
    [InlineData("/documents/child/..")]
    public void PosixPathsNormalize(string input)
    {
        Skip.If(OperatingSystem.IsWindows(), "POSIX path syntax.");
        Assert.Equal(input == "/" ? "/" : "/documents", DocumentIdentity.FilePath(input));
    }

    [Theory]
    [InlineData("relative/path")]
    [InlineData("")]
    [InlineData(@"\\")]
    [InlineData(@"\\server")]
    public void InvalidPathsThrow(string input)
    {
        Assert.Throws<ArgumentException>(() => DocumentIdentity.FilePath(input));
    }

    [Fact]
    public void DocumentIdIsDeterministicForSameFile()
    {
        string id1 = DocumentIdentity.Generate("file", "crawler-1", NativePath("report.pdf"));
        string id2 = DocumentIdentity.Generate("file", "crawler-1", NativePath("report.pdf"));
        Assert.Equal(id1, id2);
    }

    [Fact]
    public void DocumentIdDiffersForDifferentPaths()
    {
        string id1 = DocumentIdentity.Generate("file", "crawler-1", NativePath("a.pdf"));
        string id2 = DocumentIdentity.Generate("file", "crawler-1", NativePath("b.pdf"));
        Assert.NotEqual(id1, id2);
    }

    [Fact]
    public void DocumentIdDiffersForDifferentCrawlers()
    {
        string id1 = DocumentIdentity.Generate("file", "crawler-1", NativePath("a.pdf"));
        string id2 = DocumentIdentity.Generate("file", "crawler-2", NativePath("a.pdf"));
        Assert.NotEqual(id1, id2);
    }

    [SkippableFact]
    public void DocumentIdIsCaseInsensitiveForWindows()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "Windows file identity.");
        string id1 = DocumentIdentity.Generate("file", "crawler-1", @"C:\DOCS\report.pdf");
        string id2 = DocumentIdentity.Generate("file", "crawler-1", @"c:\docs\REPORT.pdf");
        Assert.Equal(id1, id2);
    }

    private static string NativePath(string file) => Path.Combine(Path.GetTempPath(), file);
}
