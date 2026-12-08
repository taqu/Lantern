using Lantern.DesktopProtocol;

namespace Lantern.DesktopHelper;

public sealed record ActivationRequest(int Version, string ServerId, string Ticket);

/// <summary>
/// Strict parser for the only supported activation format:
/// <c>lantern://open?version=1&amp;server=SERVER_ID&amp;ticket=TICKET</c>.
/// Everything else — other actions, paths, ports, user information, fragments, unknown, duplicate
/// or percent-encoded parameters — is rejected. Valid values never need percent-encoding, so no
/// decoding is performed at all.
/// </summary>
public static class ActivationUri
{
    public const int MaxLength = 512;
    private static readonly string[] Prefixes = ["lantern://open?", "lantern://open/?"];

    public static (ActivationRequest? Request, string? Error) Parse(string? raw)
    {
        if (string.IsNullOrEmpty(raw)) return (null, "Empty activation request.");
        if (raw.Length > MaxLength) return (null, "Activation request is too long.");
        if (raw.Any(c => c <= ' ' || c >= 0x7F)) return (null, "Activation request contains unexpected characters.");
        if (raw.Contains('#')) return (null, "Activation request must not contain a fragment.");
        if (raw.Contains('%')) return (null, "Activation request must not contain percent-encoded data.");

        string? prefix = Prefixes.FirstOrDefault(p => raw.StartsWith(p, StringComparison.OrdinalIgnoreCase));
        if (prefix == null) return (null, "Unsupported activation request (only lantern://open is supported).");

        Dictionary<string, string> values = new(StringComparer.Ordinal);
        string query = raw[prefix.Length..];
        string[] pairs = query.Split('&');
        if (pairs.Length != 3) return (null, "Activation request must contain exactly version, server and ticket.");
        foreach (string pair in pairs)
        {
            int eq = pair.IndexOf('=');
            if (eq <= 0 || pair.IndexOf('=', eq + 1) >= 0) return (null, "Malformed activation parameter.");
            string key = pair[..eq], value = pair[(eq + 1)..];
            if (key is not ("version" or "server" or "ticket")) return (null, "Unexpected activation parameter.");
            if (!values.TryAdd(key, value)) return (null, "Duplicate activation parameter.");
        }
        if (values.Count != 3) return (null, "Activation request must contain exactly version, server and ticket.");
        if (values["version"] != DesktopProtocolVersion.Activation.ToString()) return (null, "Unsupported activation protocol version. Update the Lantern Desktop Helper.");
        if (!TrustedServer.IsValidId(values["server"])) return (null, "Invalid server identifier.");
        if (!LaunchTicketFormat.IsWellFormed(values["ticket"])) return (null, "Invalid launch ticket.");
        return (new ActivationRequest(DesktopProtocolVersion.Activation, values["server"], values["ticket"]), null);
    }
}
