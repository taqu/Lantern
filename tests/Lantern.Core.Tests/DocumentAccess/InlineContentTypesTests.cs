using Lantern.Core.DocumentAccess;

namespace Lantern.Core.Tests.DocumentAccess;

[Trait("Category", "Unit")]
public sealed class InlineContentTypesTests
{
    // ── IsInline ─────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(".pdf")]
    [InlineData(".png")]
    [InlineData(".jpg")]
    [InlineData(".jpeg")]
    [InlineData(".gif")]
    [InlineData(".webp")]
    [InlineData(".txt")]
    [InlineData(".md")]
    [InlineData(".c")]
    [InlineData(".cpp")]
    [InlineData(".h")]
    [InlineData(".hpp")]
    [InlineData(".cs")]
    [InlineData(".hlsl")]
    [InlineData(".glsl")]
    [InlineData(".py")]
    [InlineData(".rs")]
    [InlineData(".go")]
    [InlineData(".java")]
    [InlineData(".js")]
    [InlineData(".ts")]
    public void IsInline_SupportedExtension_ReturnsTrue(string ext)
    {
        Assert.True(InlineContentTypes.IsInline(ext));
    }

    [Theory]
    [InlineData(".docx")]
    [InlineData(".doc")]
    [InlineData(".xlsx")]
    [InlineData(".xls")]
    [InlineData(".pptx")]
    [InlineData(".ppt")]
    [InlineData(".html")]
    [InlineData(".htm")]
    [InlineData(".svg")]
    [InlineData(".zip")]
    [InlineData(".exe")]
    [InlineData(".dll")]
    [InlineData("")]
    public void IsInline_UnsupportedOrAttachmentExtension_ReturnsFalse(string ext)
    {
        Assert.False(InlineContentTypes.IsInline(ext));
    }

    [Fact]
    public void IsInline_NullExtension_ReturnsFalse()
    {
        Assert.False(InlineContentTypes.IsInline(null));
    }

    [Theory]
    [InlineData(".PDF")]
    [InlineData(".TXT")]
    [InlineData(".Cs")]
    [InlineData(".HLSL")]
    [InlineData(".Py")]
    public void IsInline_CaseInsensitive(string ext)
    {
        Assert.True(InlineContentTypes.IsInline(ext));
    }

    // ── GetContentType ────────────────────────────────────────────────────────

    [Theory]
    [InlineData(".pdf", "application/pdf")]
    [InlineData(".png", "image/png")]
    [InlineData(".jpg", "image/jpeg")]
    [InlineData(".jpeg", "image/jpeg")]
    [InlineData(".gif", "image/gif")]
    [InlineData(".webp", "image/webp")]
    [InlineData(".txt", "text/plain; charset=utf-8")]
    [InlineData(".md", "text/plain; charset=utf-8")]
    [InlineData(".cs", "text/plain; charset=utf-8")]
    [InlineData(".hlsl", "text/plain; charset=utf-8")]
    [InlineData(".glsl", "text/plain; charset=utf-8")]
    [InlineData(".py", "text/plain; charset=utf-8")]
    [InlineData(".rs", "text/plain; charset=utf-8")]
    [InlineData(".go", "text/plain; charset=utf-8")]
    [InlineData(".java", "text/plain; charset=utf-8")]
    [InlineData(".js", "text/plain; charset=utf-8")]
    [InlineData(".ts", "text/plain; charset=utf-8")]
    public void GetContentType_KnownExtension_ReturnsExpectedType(string ext, string expected)
    {
        Assert.Equal(expected, InlineContentTypes.GetContentType(ext));
    }

    [Theory]
    [InlineData(".docx")]
    [InlineData(".html")]
    [InlineData(".svg")]
    [InlineData(".zip")]
    [InlineData("")]
    public void GetContentType_UnknownExtension_ReturnsNull(string ext)
    {
        Assert.Null(InlineContentTypes.GetContentType(ext));
    }

    [Fact]
    public void GetContentType_NullExtension_ReturnsNull()
    {
        Assert.Null(InlineContentTypes.GetContentType(null));
    }

    [Theory]
    [InlineData(".PDF", "application/pdf")]
    [InlineData(".TXT", "text/plain; charset=utf-8")]
    public void GetContentType_CaseInsensitive(string ext, string expected)
    {
        Assert.Equal(expected, InlineContentTypes.GetContentType(ext));
    }
}
