using System.Security.Claims;
using System.Security.Cryptography;
using Lantern.Core.Desktop;
using Lantern.DesktopProtocol;
using Microsoft.Extensions.Options;

namespace Lantern.Web.Desktop;

/// <summary>What one launch ticket authorizes: exactly one operation on one document, optionally at one verified passage location.</summary>
public sealed record LaunchTicketGrant(
    string DocumentId,
    DesktopLaunchOperation Operation,
    Guid CrawlerId,
    string? ChunkId,
    LaunchLocation? Location,
    ClaimsPrincipal? Administrator,
    DateTimeOffset IssuedAt,
    DateTimeOffset ExpiresAt);

public enum TicketRedemptionFailure { None, Malformed, Unknown, Expired }

/// <summary>
/// In-memory, bounded store of outstanding launch tickets. Only a SHA-256 verifier of each ticket
/// is kept, so the store never holds a recoverable ticket. Redemption removes the entry atomically
/// (ConcurrentDictionary.TryRemove), so concurrent or repeated redemption succeeds at most once.
/// Tickets do not survive a server restart and are not shared between server instances.
/// </summary>
public sealed class LaunchTicketStore(IOptions<DesktopIntegrationOptions> options, TimeProvider time)
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, LaunchTicketGrant> _grants = new(StringComparer.Ordinal);
    private readonly Lock _issueLock = new();

    public int OutstandingCount => _grants.Count;

    /// <summary>Returns the new ticket, or null when the outstanding-ticket limit is reached.</summary>
    public (string? Ticket, LaunchTicketGrant? Grant) Issue(Func<DateTimeOffset, DateTimeOffset, LaunchTicketGrant> createGrant)
    {
        DesktopIntegrationOptions o = options.Value;
        lock (_issueLock)
        {
            PurgeExpired();
            if (_grants.Count >= o.MaxOutstandingTickets) return (null, null);
            DateTimeOffset now = time.GetUtcNow();
            LaunchTicketGrant grant = createGrant(now, now.AddSeconds(o.LaunchTicketLifetimeSeconds));
            string ticket = Base64Url(RandomNumberGenerator.GetBytes(32));
            _grants[Verifier(ticket)] = grant;
            return (ticket, grant);
        }
    }

    public (LaunchTicketGrant? Grant, TicketRedemptionFailure Failure) Redeem(string? ticket)
    {
        if (!LaunchTicketFormat.IsWellFormed(ticket)) return (null, TicketRedemptionFailure.Malformed);
        if (!_grants.TryRemove(Verifier(ticket!), out LaunchTicketGrant? grant)) return (null, TicketRedemptionFailure.Unknown);
        return grant.ExpiresAt <= time.GetUtcNow() ? (null, TicketRedemptionFailure.Expired) : (grant, TicketRedemptionFailure.None);
    }

    /// <summary>Removes every outstanding ticket (for example when desktop integration is disabled).</summary>
    public int RevokeAll()
    {
        int count = _grants.Count;
        _grants.Clear();
        return count;
    }

    public void PurgeExpired()
    {
        DateTimeOffset now = time.GetUtcNow();
        foreach (KeyValuePair<string, LaunchTicketGrant> entry in _grants)
            if (entry.Value.ExpiresAt <= now) _grants.TryRemove(entry);
    }

    /// <summary>A short, non-reversible reference for audit logs (first 8 hex digits of the verifier).</summary>
    public static string Reference(string ticket) => Verifier(ticket)[..8];

    private static string Verifier(string ticket) => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(ticket)));

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
