using Lantern.Core.Search;

namespace Lantern.Core.Tests;

[Trait("Category", "Unit")]
public sealed class DocumentNormalizationTests
{
    public static IEnumerable<object[]> EquivalentFilePaths()
    {
        if (OperatingSystem.IsWindows())
        {
            yield return [@"C:\Docs\a.txt", "c:/docs/./a.txt"];
            yield return [@"\\server\share\a.txt", "//SERVER/share/folder/../a.txt"];
        }
        else
        {
            yield return ["/docs/a.txt", "/docs/./a.txt"];
            yield return ["/docs/a.txt", "/docs/folder/../a.txt"];
        }
    }

    [Theory]
    [MemberData(nameof(EquivalentFilePaths))]
    public void FileIdentityNormalizesEquivalentPaths(string a, string b) =>
        Assert.Equal(DocumentIdentity.Generate("file", "source", a), DocumentIdentity.Generate("file", "source", b));

    [Fact]
    public void FileIdentityUsesPlatformCaseRules()
    {
        string upper = OperatingSystem.IsWindows() ? @"C:\DOCS\A.TXT" : "/DOCS/A.TXT";
        string lower = OperatingSystem.IsWindows() ? @"c:\docs\a.txt" : "/docs/a.txt";
        string first = DocumentIdentity.Generate("file", "source", upper);
        string second = DocumentIdentity.Generate("file", "source", lower);
        if (OperatingSystem.IsWindows())
            Assert.Equal(first, second);
        else
            Assert.NotEqual(first, second);
    }

    [Fact]
    public void IdentitySeparatesSourcesAndUnambiguousComponents()
    {
        string path = OperatingSystem.IsWindows() ? @"C:\a.txt" : "/a.txt";
        Assert.NotEqual(DocumentIdentity.Generate("web", "ab", "https://example.com/c"), DocumentIdentity.Generate("web", "a", "https://example.com/bc"));
        Assert.NotEqual(DocumentIdentity.Generate("file", "a", path), DocumentIdentity.Generate("file", "b", path));
        Assert.Matches("^[0-9a-f]{64}$", DocumentIdentity.Generate("file", "a", path));
    }

    [Fact]
    public void WebIdentityPreservesPathAndQuerySemantics()
    {
        string Id(string url) => DocumentIdentity.Generate("web", "source", url);
        Assert.Equal(Id("HTTPS://EXAMPLE.COM:443/a?q=1#one"), Id("https://example.com/a?q=1#two"));
        Assert.NotEqual(Id("https://example.com/A?q=1"), Id("https://example.com/a?q=1"));
        Assert.NotEqual(Id("https://example.com/a?q=1"), Id("https://example.com/a?q=2"));
        Assert.NotEqual(Id("https://example.com/a?a=1&b=2"), Id("https://example.com/a?b=2&a=1"));
    }

    [Fact]
    public void NormalizePreservesTextAndDisplayPathAndConvertsMetadata()
    {
        string path = OperatingSystem.IsWindows() ? @"C:\Docs\日本語.TXT" : "/docs/日本語.TXT";
        SearchDocument doc = DocumentNormalizer.Normalize(new SearchDocument
        {
            SourceId = "files",
            SourceType = "file",
            Path = path,
            Title = "  日本語 Title\0  ",
            Content = "日本語 English\r\n  punctuation！\t\0next\rline",
            MimeType = " TEXT/PLAIN ",
            Size = 10,
            ModifiedAt = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.FromHours(9))
        });
        Assert.Equal("日本語 Title", doc.Title);
        Assert.Equal("日本語 English\n  punctuation！\tnext\nline", doc.Content);
        Assert.Equal(path, doc.Path);
        Assert.Equal(".txt", doc.Extension);
        Assert.Equal("text/plain", doc.MimeType);
        Assert.Equal(TimeSpan.Zero, doc.ModifiedAt!.Value.Offset);
        Assert.Equal(doc.Id, DocumentNormalizer.Normalize(doc).Id);
    }

    [Theory]
    [InlineData("relative.txt")]
    [InlineData("C:relative.txt")]
    [InlineData(@"\\server")]
    [InlineData(@"\\?\C:\a")]
    public void RejectsInvalidFileLocations(string path) => Assert.Throws<ArgumentException>(() => DocumentIdentity.FilePath(path));

    [Theory]
    [InlineData("ftp://example.com/a")]
    [InlineData("https://user:pass@example.com/a")]
    [InlineData("relative")]
    public void RejectsInvalidWebLocations(string uri) => Assert.Throws<ArgumentException>(() => DocumentIdentity.WebUri(uri));

    [Fact]
    public void RejectsInvalidMetadataAndWrongId()
    {
        Assert.Throws<ArgumentException>(() => DocumentNormalizer.Normalize(new SearchDocument { Title = " ", Content = "" }));
        Assert.Throws<ArgumentException>(() => DocumentNormalizer.Normalize(new SearchDocument { SourceId = "web", SourceType = "web", Uri = "https://example.com", Title = "title", Content = "", Id = "wrong" }));
        Assert.Throws<ArgumentException>(() => DocumentNormalizer.Normalize(new SearchDocument { SourceId = "web", SourceType = "web", Uri = "https://example.com", Title = "title", Content = "", Size = -1 }));
    }
}
