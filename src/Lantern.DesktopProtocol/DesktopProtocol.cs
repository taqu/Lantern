using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lantern.DesktopProtocol;

/// <summary>
/// The fixed set of native operations a launch ticket can authorize. There is deliberately no
/// generic "execute" operation: each value maps to one application-owned implementation in the
/// Desktop Helper.
/// </summary>
[JsonConverter(typeof(StrictEnumNameConverter<DesktopLaunchOperation>))]
public enum DesktopLaunchOperation
{
    OpenOriginal,
    RevealFile,
    OpenDirectory,
    OpenInEditor,
}

public static class DesktopProtocolVersion
{
    /// <summary>Version of the <c>lantern://open</c> activation URI.</summary>
    public const int Activation = 1;
    /// <summary>Version of the redemption request and launch descriptor.</summary>
    public const int Descriptor = 1;
}

/// <summary>Opaque launch tickets: 256 random bits, base64url without padding (43 characters).</summary>
public static class LaunchTicketFormat
{
    public const int Length = 43;

    public static bool IsWellFormed(string? ticket) =>
        ticket is { Length: Length } && ticket.All(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_');
}

/// <summary>Body of <c>POST /api/desktop/launch-tickets/redeem</c>.</summary>
public sealed record RedeemRequest(
    [property: JsonPropertyName("ticket")] string Ticket,
    [property: JsonPropertyName("protocolVersion")] int ProtocolVersion);

/// <summary>Error body of a rejected redemption.</summary>
public sealed record RedeemError([property: JsonPropertyName("error")] string Error);

public static class RedeemErrorCodes
{
    public const string InvalidRequest = "invalid_request";
    public const string UnsupportedVersion = "unsupported_version";
    public const string InvalidTicket = "invalid_ticket";
    public const string Expired = "expired";
    public const string Revoked = "revoked";
    public const string NotFound = "not_found";
    public const string Disabled = "disabled";
    public const string RateLimited = "rate_limited";
}

/// <summary>
/// What the Desktop Helper may do, returned by ticket redemption. It is structured data only: it
/// never contains an executable, command line, arguments, environment, absolute server path or
/// configuration. The Helper resolves <see cref="LaunchSource.RootId"/> through its own locally
/// approved roots and validates every field independently.
/// </summary>
public sealed record LaunchDescriptor
{
    [JsonPropertyName("protocolVersion")] public int ProtocolVersion { get; init; }
    [JsonPropertyName("documentId")] public string DocumentId { get; init; } = "";
    [JsonPropertyName("operation")] public DesktopLaunchOperation Operation { get; init; }
    [JsonPropertyName("source")] public LaunchSource Source { get; init; } = new();
    [JsonPropertyName("location")] public LaunchLocation? Location { get; init; }
    [JsonPropertyName("displayName")] public string DisplayName { get; init; } = "";
}

public sealed record LaunchSource
{
    /// <summary>Always "Filesystem".</summary>
    [JsonPropertyName("kind")] public string Kind { get; init; } = "Filesystem";
    /// <summary>Path semantics of the server that indexed the file: "Windows" or "Linux".</summary>
    [JsonPropertyName("platform")] public string Platform { get; init; } = "";
    /// <summary>Stable identifier of the server-side source root (the file crawler's ID).</summary>
    [JsonPropertyName("rootId")] public string RootId { get; init; } = "";
    /// <summary>Path below the root as '/'-separated components; never absolute.</summary>
    [JsonPropertyName("relativePath")] public string RelativePath { get; init; } = "";
    /// <summary>Indexed revision of the file, when known.</summary>
    [JsonPropertyName("revision")] public LaunchRevision? Revision { get; init; }
}

public sealed record LaunchRevision
{
    [JsonPropertyName("lastWriteTimeUtc")] public DateTimeOffset? LastWriteTimeUtc { get; init; }
    [JsonPropertyName("size")] public long? Size { get; init; }
}

/// <summary>Validated one-based source position from Lantern's structured source locations.</summary>
public sealed record LaunchLocation
{
    [JsonPropertyName("startLine")] public int? StartLine { get; init; }
    [JsonPropertyName("endLine")] public int? EndLine { get; init; }
    [JsonPropertyName("page")] public int? Page { get; init; }
    [JsonPropertyName("slide")] public int? Slide { get; init; }
}

public static class LaunchDescriptorRules
{
    public const int MaxDescriptorBytes = 16 * 1024;
    public const int MaxRelativePathLength = 4096;
    public const int MaxComponentLength = 255;
    public const int MaxComponents = 128;
    public const int MaxDisplayNameLength = 255;
    public const int MaxDocumentIdLength = 128;
    public const int MaxPosition = 10_000_000;

    /// <summary>Strict JSON options: unknown properties are an error, never silently ignored.</summary>
    public static readonly JsonSerializerOptions Json = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        PropertyNameCaseInsensitive = false,
        MaxDepth = 8,
        TypeInfoResolver = DesktopProtocolJsonContext.Default,
    };

    /// <summary>Splits a relative path into validated components, or returns null.</summary>
    public static IReadOnlyList<string>? Components(string? relativePath)
    {
        if (string.IsNullOrEmpty(relativePath) || relativePath.Length > MaxRelativePathLength) return null;
        string[] parts = relativePath.Split('/');
        if (parts.Length > MaxComponents) return null;
        foreach (string part in parts)
        {
            if (part.Length is 0 or > MaxComponentLength) return null;
            if (part is "." or "..") return null;
            if (part.Any(c => char.IsControl(c) || IsBidiControl(c) || c is '\\' or '/') || !IsPairedSurrogateIn(part))
                return null;
        }
        return parts;
    }

    /// <summary>Bidirectional overrides, embeddings, isolates and marks can make a displayed name differ from the real one.</summary>
    public static bool IsBidiControl(char c) => c is (>= '‪' and <= '‮') or (>= '⁦' and <= '⁩') or '‎' or '‏' or '؜';

    private static bool IsPairedSurrogateIn(string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            if (char.IsHighSurrogate(s[i]))
            {
                if (i + 1 >= s.Length || !char.IsLowSurrogate(s[i + 1])) return false;
                i++;
            }
            else if (char.IsLowSurrogate(s[i])) return false;
        }
        return true;
    }

    /// <summary>Returns null when the descriptor is acceptable, otherwise the first problem found.</summary>
    public static string? Validate(LaunchDescriptor? d)
    {
        if (d == null) return "Missing descriptor.";
        if (d.ProtocolVersion != DesktopProtocolVersion.Descriptor) return "Unsupported descriptor version.";
        if (!Enum.IsDefined(d.Operation)) return "Unsupported operation.";
        if (string.IsNullOrEmpty(d.DocumentId) || d.DocumentId.Length > MaxDocumentIdLength || !d.DocumentId.All(char.IsAsciiLetterOrDigit))
            return "Invalid document identity.";
        if (d.Source is null || d.Source.Kind != "Filesystem") return "Unsupported source kind.";
        if (d.Source.Platform is not ("Windows" or "Linux")) return "Unsupported source platform.";
        if (!Guid.TryParseExact(d.Source.RootId, "D", out _) || d.Source.RootId != d.Source.RootId.ToLowerInvariant())
            return "Invalid source root identity.";
        if (Components(d.Source.RelativePath) == null) return "Invalid relative path.";
        if (d.Source.Revision?.Size is < 0) return "Invalid revision.";
        if (string.IsNullOrWhiteSpace(d.DisplayName) || d.DisplayName.Length > MaxDisplayNameLength || d.DisplayName.Any(c => char.IsControl(c) || IsBidiControl(c)))
            return "Invalid display name.";
        if (d.Location is { } l)
        {
            if (!ValidPosition(l.StartLine) || !ValidPosition(l.EndLine) || !ValidPosition(l.Page) || !ValidPosition(l.Slide)) return "Invalid source location.";
            if ((l.StartLine == null) != (l.EndLine == null) || l.EndLine < l.StartLine) return "Invalid source location.";
        }
        return null;
    }

    private static bool ValidPosition(int? value) => value is null or (>= 1 and <= MaxPosition);
}

[JsonSerializable(typeof(LaunchDescriptor))]
[JsonSerializable(typeof(RedeemRequest))]
[JsonSerializable(typeof(RedeemError))]
public sealed partial class DesktopProtocolJsonContext : JsonSerializerContext;

/// <summary>Reads only the exact, case-sensitive member name; numbers and other spellings are errors.</summary>
public sealed class StrictEnumNameConverter<T> : JsonConverter<T> where T : struct, Enum
{
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String) throw new JsonException("Expected a string.");
        string? value = reader.GetString();
        foreach (T member in Enum.GetValues<T>())
            if (string.Equals(member.ToString(), value, StringComparison.Ordinal)) return member;
        throw new JsonException("Unsupported value.");
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
}
