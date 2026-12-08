using System.Collections;
using System.Reflection;
using Lantern.Core.Desktop;
using Lantern.DesktopProtocol;
using Lantern.Web.Desktop;
using Microsoft.Extensions.Options;

namespace Lantern.IntegrationTests.Desktop;

/// <summary>Controllable clock for ticket lifetime tests.</summary>
public sealed class ManualTimeProvider : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => Now;
    public void Advance(TimeSpan by) => Now += by;
}

[Trait("Category", "Unit")]
public sealed class LaunchTicketStoreTests
{
    private readonly ManualTimeProvider _time = new();

    private LaunchTicketStore Store(int lifetime = 60, int max = 1024) =>
        new(Options.Create(new DesktopIntegrationOptions { LaunchTicketLifetimeSeconds = lifetime, MaxOutstandingTickets = max }), _time);

    private static LaunchTicketGrant Grant(DateTimeOffset now, DateTimeOffset expires) =>
        new("abc123", DesktopLaunchOperation.OpenOriginal, Guid.NewGuid(), null, null, null, now, expires);

    [Fact]
    public void IssuedTicketIs256BitBase64UrlAndRedeemsOnce()
    {
        LaunchTicketStore store = Store();
        (string? ticket, LaunchTicketGrant? grant) = store.Issue(Grant);
        Assert.True(LaunchTicketFormat.IsWellFormed(ticket));
        Assert.Equal(_time.Now.AddSeconds(60), grant!.ExpiresAt);

        Assert.Equal(TicketRedemptionFailure.None, store.Redeem(ticket).Failure);
        Assert.Equal(TicketRedemptionFailure.Unknown, store.Redeem(ticket).Failure); // replay
        Assert.Equal(0, store.OutstandingCount);
    }

    [Fact]
    public void TicketsAreUnpredictableAndDistinct()
    {
        LaunchTicketStore store = Store(max: 5000);
        HashSet<string> tickets = [];
        for (int i = 0; i < 2000; i++) Assert.True(tickets.Add(store.Issue(Grant).Ticket!));
    }

    [Fact]
    public void ExpiredTicketIsRejectedAndConsumed()
    {
        LaunchTicketStore store = Store(lifetime: 60);
        string ticket = store.Issue(Grant).Ticket!;
        _time.Advance(TimeSpan.FromSeconds(60));
        Assert.Equal(TicketRedemptionFailure.Expired, store.Redeem(ticket).Failure);
        Assert.Equal(TicketRedemptionFailure.Unknown, store.Redeem(ticket).Failure);
    }

    [Fact]
    public void TicketJustBeforeExpiryIsAccepted()
    {
        LaunchTicketStore store = Store(lifetime: 60);
        string ticket = store.Issue(Grant).Ticket!;
        _time.Advance(TimeSpan.FromSeconds(59.9));
        Assert.Equal(TicketRedemptionFailure.None, store.Redeem(ticket).Failure);
    }

    [Fact]
    public async Task ConcurrentRedemptionSucceedsExactlyOnce()
    {
        LaunchTicketStore store = Store();
        for (int round = 0; round < 50; round++)
        {
            string ticket = store.Issue(Grant).Ticket!;
            using Barrier barrier = new(16);
            TicketRedemptionFailure[] results = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Run(() =>
            {
                barrier.SignalAndWait();
                return store.Redeem(ticket).Failure;
            })));
            Assert.Equal(1, results.Count(r => r == TicketRedemptionFailure.None));
        }
    }

    [Fact]
    public void OutstandingTicketsAreBounded()
    {
        LaunchTicketStore store = Store(max: 3);
        for (int i = 0; i < 3; i++) Assert.NotNull(store.Issue(Grant).Ticket);
        Assert.Null(store.Issue(Grant).Ticket);
        _time.Advance(TimeSpan.FromMinutes(2)); // expired tickets are purged on the next issuance
        Assert.NotNull(store.Issue(Grant).Ticket);
        Assert.Equal(1, store.OutstandingCount);
    }

    [Fact]
    public void StoreKeepsOnlyVerifiersNotTickets()
    {
        LaunchTicketStore store = Store();
        string ticket = store.Issue(Grant).Ticket!;
        IDictionary grants = (IDictionary)typeof(LaunchTicketStore).GetField("_grants", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(store)!;
        string key = Assert.Single(grants.Keys.Cast<string>());
        Assert.NotEqual(ticket, key);
        Assert.Equal(64, key.Length); // SHA-256 hex
        Assert.DoesNotContain(ticket, grants.Values.Cast<object>().Single().ToString());
        Assert.NotEqual(ticket[..8], LaunchTicketStore.Reference(ticket));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    public void MalformedTicketsAreRejected(string? ticket) =>
        Assert.Equal(TicketRedemptionFailure.Malformed, Store().Redeem(ticket).Failure);

    [Fact]
    public void RevokeAllClearsOutstandingTickets()
    {
        LaunchTicketStore store = Store();
        string ticket = store.Issue(Grant).Ticket!;
        Assert.Equal(1, store.RevokeAll());
        Assert.Equal(TicketRedemptionFailure.Unknown, store.Redeem(ticket).Failure);
    }

    [Theory]
    [InlineData(5, 1024, 30)]
    [InlineData(400, 1024, 30)]
    [InlineData(60, 0, 30)]
    [InlineData(60, 1024, 0)]
    public void InvalidOptionsAreRejected(int lifetime, int max, int perMinute) =>
        Assert.NotNull(new DesktopIntegrationOptions { LaunchTicketLifetimeSeconds = lifetime, MaxOutstandingTickets = max, RateLimiting = new() { RequestsPerMinute = perMinute } }.GetValidationError());

    [Theory]
    [InlineData("Lantern")]
    [InlineData("a b")]
    [InlineData("")]
    public void InvalidServerIdIsRejected(string id) =>
        Assert.NotNull(new DesktopIntegrationOptions { ServerId = id }.GetValidationError());

    [Fact]
    public void DefaultsAreDisabledAndAnonymousIssuanceIsOff()
    {
        DesktopIntegrationOptions o = new();
        Assert.False(o.Enabled);
        Assert.False(o.AllowAnonymousLaunchTickets);
        Assert.Equal(60, o.LaunchTicketLifetimeSeconds);
        Assert.Null(o.GetValidationError());
    }
}
