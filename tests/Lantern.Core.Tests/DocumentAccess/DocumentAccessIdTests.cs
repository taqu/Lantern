using Lantern.Core.DocumentAccess;

namespace Lantern.Core.Tests.DocumentAccess;

[Trait("Category", "Unit")]
public sealed class DocumentAccessIdTests
{
    [Fact]
    public void Encode_ThenDecode_ReturnsOriginalString()
    {
        const string docId = "file:///C:/Documents/report.pdf";
        string encoded = DocumentAccessId.Encode(docId);
        Assert.Equal(docId, DocumentAccessId.Decode(encoded));
    }

    [Theory]
    [InlineData("file:///C:/Documents/レポート.pdf")]
    [InlineData("file:///C:/My%20Documents/file%20name.pdf")]
    [InlineData("file:///tmp/docs/report.txt")]
    [InlineData("file:///C:/路径/文件.cs")]
    public void RoundTrip_PreservesUnicodeAndSpecialCharacters(string docId)
    {
        Assert.Equal(docId, DocumentAccessId.Decode(DocumentAccessId.Encode(docId)));
    }

    [Fact]
    public void Encode_ProducesUrlSafeCharactersOnly()
    {
        // Encode a string that would produce + and / in standard base64
        string docId = "file:///C:/Documents/file with spaces.pdf";
        string encoded = DocumentAccessId.Encode(docId);
        Assert.DoesNotContain("+", encoded);
        Assert.DoesNotContain("/", encoded);
        Assert.DoesNotContain("=", encoded);
    }

    [Fact]
    public void DifferentDocIds_ProduceDifferentEncodings()
    {
        string a = DocumentAccessId.Encode("file:///a.txt");
        string b = DocumentAccessId.Encode("file:///b.txt");
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void Encode_SameInput_ProducesSameOutput()
    {
        const string docId = "file:///C:/docs/sample.pdf";
        Assert.Equal(DocumentAccessId.Encode(docId), DocumentAccessId.Encode(docId));
    }

    [Theory]
    [InlineData("!!!invalid!!!")]
    [InlineData("not-valid-!!!")]
    public void Decode_InvalidBase64_ThrowsException(string invalid)
    {
        Assert.ThrowsAny<Exception>(() => DocumentAccessId.Decode(invalid));
    }

    [Fact]
    public void Decode_EmptyString_ReturnsEmptyString()
    {
        // Empty encodes to empty; the caller (DocumentAccessService) rejects it since it's not a file:// URI
        Assert.Equal("", DocumentAccessId.Decode(""));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Encode_HandlesPaddingVariants(int extraBytes)
    {
        // Produce strings whose byte lengths have different padding requirements
        string input = "file:///" + new string('x', extraBytes);
        string encoded = DocumentAccessId.Encode(input);
        Assert.Equal(input, DocumentAccessId.Decode(encoded));
        Assert.DoesNotContain("=", encoded);
    }
}
