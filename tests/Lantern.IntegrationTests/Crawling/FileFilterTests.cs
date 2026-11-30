using Lantern.Core.Crawling;
using Lantern.Crawling.Files;

namespace Lantern.IntegrationTests.Crawling;

[Trait("Category", "Component")]
public sealed class FileFilterTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("lantern-filter-");

    public void Dispose() => _directory.Delete(recursive: true);

    private FileCrawlerConfiguration Config(
        IReadOnlyList<string>? extensions = null,
        IReadOnlyList<string>? excludedDirs = null,
        int maxFileSizeMB = 100) =>
        new()
        {
            CrawlerId = Guid.NewGuid(),
            RootPath = _directory.FullName,
            IncludedExtensions = extensions ?? [".pdf", ".txt"],
            ExcludedDirectories = excludedDirs ?? ["node_modules", ".git"],
            MaxFileSizeMB = maxFileSizeMB
        };

    [Fact]
    public void IncludedExtensionAllowsMatchingFiles()
    {
        FileFilter filter = new FileFilter(Config(extensions: [".pdf", ".txt"]));
        FileInfo file = CreateFile("report.pdf", 1024);
        Assert.True(filter.ShouldIncludeFile(file));
    }

    [Fact]
    public void ExcludedExtensionRejectsFile()
    {
        FileFilter filter = new FileFilter(Config(extensions: [".pdf"]));
        FileInfo file = CreateFile("data.xlsx", 1024);
        Assert.False(filter.ShouldIncludeFile(file));
    }

    [Fact]
    public void EmptyInclusionListAllowsAllExtensions()
    {
        FileFilter filter = new FileFilter(Config(extensions: []));
        FileInfo file = CreateFile("anything.xyz", 1024);
        Assert.True(filter.ShouldIncludeFile(file));
    }

    [Fact]
    public void FileLargerThanLimitIsRejected()
    {
        FileFilter filter = new FileFilter(Config(maxFileSizeMB: 1));
        FileInfo file = CreateFile("huge.pdf", 2 * 1024 * 1024);
        Assert.False(filter.ShouldIncludeFile(file));
    }

    [Fact]
    public void FileAtExactLimitIsAccepted()
    {
        FileFilter filter = new FileFilter(Config(maxFileSizeMB: 1));
        FileInfo file = CreateFile("exact.pdf", 1 * 1024 * 1024);
        Assert.True(filter.ShouldIncludeFile(file));
    }

    [Fact]
    public void ExcludedDirectoryNameIsRejected()
    {
        FileFilter filter = new FileFilter(Config(excludedDirs: ["node_modules", ".git"]));
        DirectoryInfo dir = CreateDir("node_modules");
        Assert.True(filter.ShouldExcludeDirectory(dir));
    }

    [Fact]
    public void NonExcludedDirectoryIsAllowed()
    {
        FileFilter filter = new FileFilter(Config(excludedDirs: ["node_modules"]));
        DirectoryInfo dir = CreateDir("src");
        Assert.False(filter.ShouldExcludeDirectory(dir));
    }

    [Fact]
    public void ExtensionMatchIsCaseInsensitive()
    {
        FileFilter filter = new FileFilter(Config(extensions: [".PDF"]));
        FileInfo file = CreateFile("report.pdf", 1024);
        Assert.True(filter.ShouldIncludeFile(file));
    }

    private FileInfo CreateFile(string name, long length)
    {
        string path = Path.Combine(_directory.FullName, name);
        using FileStream file = File.Create(path);
        file.SetLength(length);
        return new FileInfo(path);
    }

    private DirectoryInfo CreateDir(string name) => _directory.CreateSubdirectory(name);
}
