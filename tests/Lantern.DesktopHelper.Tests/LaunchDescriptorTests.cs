using System.Text.Json;
using Lantern.DesktopProtocol;

namespace Lantern.DesktopHelper.Tests;

[Trait("Category", "Unit")]
public sealed class LaunchDescriptorTests
{
    internal const string RootId = "5f0d2c4e-8a1b-4c3d-9e7f-0123456789ab";

    internal static LaunchDescriptor Valid(DesktopLaunchOperation operation = DesktopLaunchOperation.OpenOriginal, string relativePath = "Reports/LightProbe.pdf", LaunchLocation? location = null) => new()
    {
        ProtocolVersion = 1,
        DocumentId = "a1b2c3d4e5f6",
        Operation = operation,
        Source = new LaunchSource { Kind = "Filesystem", Platform = "Windows", RootId = RootId, RelativePath = relativePath },
        Location = location,
        DisplayName = Path.GetFileName(relativePath),
    };

    private static LaunchDescriptor? Parse(string json) =>
        JsonSerializer.Deserialize(json, (System.Text.Json.Serialization.Metadata.JsonTypeInfo<LaunchDescriptor>)LaunchDescriptorRules.Json.GetTypeInfo(typeof(LaunchDescriptor)));

    [Fact]
    public void ValidDescriptorPassesAndRoundTrips()
    {
        LaunchDescriptor d = Valid(DesktopLaunchOperation.OpenInEditor, "Shaders/Lighting.hlsl", new LaunchLocation { StartLine = 128, EndLine = 146 });
        Assert.Null(LaunchDescriptorRules.Validate(d));
        string json = JsonSerializer.Serialize(d, DesktopProtocolJsonContext.Default.LaunchDescriptor);
        Assert.Contains("\"operation\":\"OpenInEditor\"", json);
        LaunchDescriptor? parsed = Parse(json);
        Assert.Equal(d with { Source = d.Source, Location = d.Location }, parsed);
    }

    [Theory]
    [InlineData("command", "\"calc.exe\"")]
    [InlineData("executable", "\"/bin/sh\"")]
    [InlineData("arguments", "[\"-c\",\"id\"]")]
    [InlineData("environment", "{\"PATH\":\"/tmp\"}")]
    [InlineData("absolutePath", "\"C:\\\\Windows\\\\System32\"")]
    [InlineData("trustedServers", "[]")]
    public void UnexpectedExecutableOrCommandFieldsAreRejected(string field, string value)
    {
        string json = JsonSerializer.Serialize(Valid(), DesktopProtocolJsonContext.Default.LaunchDescriptor);
        json = json.TrimEnd('}') + $",\"{field}\":{value}}}";
        Assert.Throws<JsonException>(() => Parse(json));
    }

    [Fact]
    public void UnknownNestedFieldsAreRejected()
    {
        string json = JsonSerializer.Serialize(Valid(), DesktopProtocolJsonContext.Default.LaunchDescriptor)
            .Replace("\"kind\":\"Filesystem\"", "\"kind\":\"Filesystem\",\"serverPath\":\"/srv/x\"");
        Assert.Throws<JsonException>(() => Parse(json));
    }

    [Theory]
    [InlineData("\"Execute\"")]
    [InlineData("\"openoriginal\"")]
    [InlineData("99")]
    public void UnsupportedOperationIsRejected(string operation)
    {
        string json = JsonSerializer.Serialize(Valid(), DesktopProtocolJsonContext.Default.LaunchDescriptor)
            .Replace("\"OpenOriginal\"", operation);
        LaunchDescriptor? parsed = null;
        try { parsed = Parse(json); } catch (JsonException) { return; }
        Assert.NotNull(LaunchDescriptorRules.Validate(parsed));
    }

    [Fact]
    public void ProtocolVersionMustMatch() =>
        Assert.Contains("version", LaunchDescriptorRules.Validate(Valid() with { ProtocolVersion = 2 }));

    [Theory]
    [InlineData("")]
    [InlineData("../etc")]
    [InlineData("doc id")]
    [InlineData("file:///C:/x")]
    public void InvalidDocumentIdentityIsRejected(string documentId) =>
        Assert.Contains("document", LaunchDescriptorRules.Validate(Valid() with { DocumentId = documentId }), StringComparison.OrdinalIgnoreCase);

    [Theory]
    [InlineData("rendering-source")]
    [InlineData("5F0D2C4E-8A1B-4C3D-9E7F-0123456789AB")]
    [InlineData("")]
    [InlineData("../5f0d2c4e-8a1b-4c3d-9e7f-0123456789ab")]
    public void InvalidRootIdentityIsRejected(string rootId) =>
        Assert.Contains("root", LaunchDescriptorRules.Validate(Valid() with { Source = Valid().Source with { RootId = rootId } }));

    [Theory]
    [InlineData("")]
    [InlineData("../secret.pdf")]
    [InlineData("Reports/../../secret.pdf")]
    [InlineData("./Reports/a.pdf")]
    [InlineData("/etc/passwd")]
    [InlineData("Reports//a.pdf")]
    [InlineData("Reports/a.pdf/")]
    [InlineData(@"Reports\..\a.pdf")]
    [InlineData(@"C:\Windows\System32\cmd.exe")]
    [InlineData("Reports/a\u0000.pdf")]
    [InlineData("Reports/a\n.pdf")]
    public void InvalidRelativePathIsRejected(string relativePath) =>
        Assert.Contains("relative path", LaunchDescriptorRules.Validate(Valid(relativePath: "a.pdf") with { Source = Valid().Source with { RelativePath = relativePath } }));

    [Theory]
    [InlineData(0, 3)]
    [InlineData(5, 3)]
    [InlineData(-1, 2)]
    [InlineData(1, 20_000_000)]
    public void InvalidLineRangeIsRejected(int start, int end) =>
        Assert.Contains("location", LaunchDescriptorRules.Validate(Valid(location: new LaunchLocation { StartLine = start, EndLine = end })));

    [Fact]
    public void HalfOpenLineRangeIsRejected() =>
        Assert.NotNull(LaunchDescriptorRules.Validate(Valid(location: new LaunchLocation { StartLine = 4 })));

    [Fact]
    public void UnsupportedSourceKindAndPlatformAreRejected()
    {
        Assert.NotNull(LaunchDescriptorRules.Validate(Valid() with { Source = Valid().Source with { Kind = "Web" } }));
        Assert.NotNull(LaunchDescriptorRules.Validate(Valid() with { Source = Valid().Source with { Platform = "MacOS" } }));
    }

    [Fact]
    public void ControlCharactersInDisplayNameAreRejected() =>
        Assert.NotNull(LaunchDescriptorRules.Validate(Valid() with { DisplayName = "a\u202Etxt.exe\n" }));

    [Fact]
    public void TicketFormatRequires43Base64UrlCharacters()
    {
        Assert.True(LaunchTicketFormat.IsWellFormed(new string('-', 20) + new string('_', 23)));
        Assert.False(LaunchTicketFormat.IsWellFormed(new string('A', 42)));
        Assert.False(LaunchTicketFormat.IsWellFormed(new string('A', 42) + "="));
        Assert.False(LaunchTicketFormat.IsWellFormed(new string('A', 42) + "+"));
        Assert.False(LaunchTicketFormat.IsWellFormed(null));
    }
}
