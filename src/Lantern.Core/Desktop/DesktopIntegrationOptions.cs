namespace Lantern.Core.Desktop;

/// <summary>
/// Configuration section <c>DesktopIntegration</c> (UX-8). Disabled by default; when enabled, only
/// signed-in administrators can request launch tickets unless anonymous issuance is explicitly
/// allowed, and only for crawlers whose <c>AllowDesktopAccess</c> is set.
/// </summary>
public sealed class DesktopIntegrationOptions
{
    public const string SectionName = "DesktopIntegration";

    public bool Enabled { get; set; } = false;
    /// <summary>Identifier users give this server in the Desktop Helper's trusted-server list (lantern://open?server=…).</summary>
    public string ServerId { get; set; } = "lantern";
    public bool AllowAnonymousLaunchTickets { get; set; } = false;
    public bool AllowOpenOriginal { get; set; } = true;
    public bool AllowRevealFile { get; set; } = true;
    public bool AllowOpenDirectory { get; set; } = true;
    public bool AllowOpenInEditor { get; set; } = true;
    public int LaunchTicketLifetimeSeconds { get; set; } = 60;
    public int MaxOutstandingTickets { get; set; } = 1024;
    public DesktopRateLimitOptions RateLimiting { get; set; } = new();

    public string? GetValidationError()
    {
        if (ServerId is not { Length: >= 1 and <= 40 } || !ServerId.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-'))
            return "DesktopIntegration:ServerId must be 1–40 lowercase letters, digits or '-'.";
        if (LaunchTicketLifetimeSeconds is < 10 or > 300)
            return "DesktopIntegration:LaunchTicketLifetimeSeconds must be between 10 and 300.";
        if (MaxOutstandingTickets is < 1 or > 100_000)
            return "DesktopIntegration:MaxOutstandingTickets must be between 1 and 100000.";
        if (RateLimiting.RequestsPerMinute is < 1 or > 10_000)
            return "DesktopIntegration:RateLimiting:RequestsPerMinute must be between 1 and 10000.";
        return null;
    }
}

public sealed class DesktopRateLimitOptions
{
    public bool Enabled { get; set; } = true;
    /// <summary>Ticket issuance and redemption requests per minute, per client address.</summary>
    public int RequestsPerMinute { get; set; } = 30;
}
