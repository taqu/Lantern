using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Lantern.Core.Search;
using Lantern.DesktopProtocol;
using Lantern.Infrastructure.Persistence;
using Lantern.IntegrationTests.DocumentPreview;
using Lantern.Web.Administration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Lantern.IntegrationTests.Desktop;

/// <summary>Captures every log message so tests can assert that tickets and paths never appear.</summary>
public sealed class CapturingLoggerProvider : ILoggerProvider
{
    public ConcurrentQueue<string> Messages { get; } = new();
    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);
    public void Dispose() { }

    private sealed class Logger(CapturingLoggerProvider owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            owner.Messages.Enqueue($"{category}: {formatter(state, exception)} {exception}");
    }
}

/// <summary>A Lantern host with desktop integration and helpers for administrator sessions and tickets.</summary>
public sealed class DesktopTestSite : IAsyncDisposable
{
    public PreviewTestSite Site { get; }
    public ManualTimeProvider Time { get; } = new() { Now = DateTimeOffset.UtcNow };
    public CapturingLoggerProvider Logs { get; } = new();
    public HttpClient Client => Site.Client;

    public DesktopTestSite(IDictionary<string, string?>? settings = null)
    {
        Dictionary<string, string?> all = new() { ["DesktopIntegration:Enabled"] = "true" };
        foreach (var (k, v) in settings ?? new Dictionary<string, string?>()) all[k] = v;
        Site = new PreviewTestSite(all, configureServices: services =>
        {
            // Only the ticket store gets the manual clock; framework components keep the system clock.
            services.RemoveAll<Lantern.Web.Desktop.LaunchTicketStore>();
            services.AddSingleton(sp => new Lantern.Web.Desktop.LaunchTicketStore(
                sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<Lantern.Core.Desktop.DesktopIntegrationOptions>>(), Time));
            services.AddSingleton<ILoggerProvider>(Logs);
        });
    }

    public async Task InitializeAsync()
    {
        await Site.SeedCrawlersAsync();
        await SetDesktopAccessAsync(Site.AllowedCrawler, true);
        await Site.Services.GetRequiredService<AdministratorAuthentication>().ProvisionAsync("admin", "desktop-test-long-password");
    }

    public async Task SetDesktopAccessAsync(Guid crawler, bool allowed)
    {
        await using LanternDbContext db = await Site.CreateDbAsync();
        FileCrawlerProfileRecord profile = await db.FileCrawlerProfiles.SingleAsync(p => p.CrawlerId == crawler);
        profile.AllowDesktopAccess = allowed;
        await db.SaveChangesAsync();
    }

    public async Task<string> TokenAsync(string path)
    {
        string html = await Client.GetStringAsync(path);
        string token = WebUtility.HtmlDecode(Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
        Assert.NotEmpty(token);
        return token;
    }

    /// <summary>Signs in and returns an antiforgery token valid for the administrator session.</summary>
    public async Task<string> SignInAsync()
    {
        string token = await TokenAsync("/account/login");
        HttpResponseMessage login = await Client.PostAsync("/account/sign-in", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["username"] = "admin",
            ["password"] = "desktop-test-long-password",
            ["__RequestVerificationToken"] = token,
        }));
        Assert.Equal("/admin", login.Headers.Location!.ToString());
        return await TokenAsync("/admin/settings");
    }

    public Task<HttpResponseMessage> IssueAsync(string? token, object body)
    {
        HttpRequestMessage request = new(HttpMethod.Post, "/api/desktop/launch-tickets") { Content = JsonContent.Create(body) };
        if (token != null) request.Headers.Add("RequestVerificationToken", token);
        return Client.SendAsync(request);
    }

    public async Task<string> IssueTicketAsync(string token, string documentId, string operation = "OpenOriginal", string? chunkId = null)
    {
        HttpResponseMessage response = await IssueAsync(token, new { documentId, operation, chunkId });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string uri = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("activationUri").GetString()!;
        return Regex.Match(uri, "ticket=([A-Za-z0-9_-]{43})$").Groups[1].Value;
    }

    public Task<HttpResponseMessage> RedeemAsync(string ticket, int version = 1) =>
        Client.PostAsync("/api/desktop/launch-tickets/redeem",
            new StringContent(JsonSerializer.Serialize(new { ticket, protocolVersion = version }), Encoding.UTF8, "application/json"));

    public async ValueTask DisposeAsync() => await Site.DisposeAsync();
}

[Trait("Category", "Component")]
public sealed class DesktopIntegrationDisabledTests
{
    [Fact]
    public async Task DesktopIntegrationIsDisabledByDefault()
    {
        await using PreviewTestSite site = new();
        await site.SeedCrawlersAsync();
        HttpResponseMessage issue = await site.Client.PostAsync("/api/desktop/launch-tickets",
            new StringContent("{\"documentId\":\"abc\",\"operation\":\"OpenOriginal\"}", Encoding.UTF8, "application/json"));
        HttpResponseMessage redeem = await site.Client.PostAsync("/api/desktop/launch-tickets/redeem",
            new StringContent($"{{\"ticket\":\"{new string('A', 43)}\",\"protocolVersion\":1}}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.NotFound, issue.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, redeem.StatusCode);
        Assert.Contains("disabled", await redeem.Content.ReadAsStringAsync());
        // Ordinary search and existing routes are unaffected.
        Assert.Equal(HttpStatusCode.OK, (await site.Client.GetAsync("/search")).StatusCode);
    }
}

[Trait("Category", "Component")]
public sealed class DesktopLaunchHttpTests : IAsyncLifetime
{
    private readonly DesktopTestSite _desktop = new();
    private PreviewTestSite Site => _desktop.Site;

    public Task InitializeAsync() => _desktop.InitializeAsync();
    public async Task DisposeAsync() => await _desktop.DisposeAsync();

    [Fact]
    public async Task AdministratorTicketRedeemsToRelativeDescriptorOnce()
    {
        string documentId = await Site.AddFileAsync(Path.Combine("Rendering", "LightProbe.pdf"), "%PDF-1.7"u8.ToArray());
        string token = await _desktop.SignInAsync();

        HttpResponseMessage issued = await _desktop.IssueAsync(token, new { documentId, operation = "OpenOriginal" });
        Assert.Equal(HttpStatusCode.OK, issued.StatusCode);
        Assert.Contains("no-store", issued.Headers.CacheControl!.ToString());
        string uri = (await issued.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("activationUri").GetString()!;
        Assert.Matches("^lantern://open\\?version=1&server=lantern&ticket=[A-Za-z0-9_-]{43}$", uri);
        string ticket = uri[^43..];

        HttpResponseMessage redeemed = await _desktop.RedeemAsync(ticket);
        Assert.Equal(HttpStatusCode.OK, redeemed.StatusCode);
        Assert.Contains("no-store", redeemed.Headers.CacheControl!.ToString());
        string body = await redeemed.Content.ReadAsStringAsync();
        LaunchDescriptor descriptor = JsonSerializer.Deserialize(body, DesktopProtocolJsonContext.Default.LaunchDescriptor)!;
        Assert.Null(LaunchDescriptorRules.Validate(descriptor));
        Assert.Equal(documentId, descriptor.DocumentId);
        Assert.Equal(DesktopLaunchOperation.OpenOriginal, descriptor.Operation);
        Assert.Equal(Site.AllowedCrawler.ToString("D"), descriptor.Source.RootId);
        Assert.Equal("Rendering/LightProbe.pdf", descriptor.Source.RelativePath);
        Assert.Equal(OperatingSystem.IsWindows() ? "Windows" : "Linux", descriptor.Source.Platform);
        Assert.Equal("LightProbe.pdf", descriptor.DisplayName);
        Assert.DoesNotContain(Site.FilesRoot.Replace("\\", "\\\\"), body); // no absolute server path
        Assert.DoesNotContain("command", body, StringComparison.OrdinalIgnoreCase);

        HttpResponseMessage replay = await _desktop.RedeemAsync(ticket);
        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
        Assert.Contains(RedeemErrorCodes.InvalidTicket, await replay.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ConcurrentRedemptionOverHttpSucceedsOnce()
    {
        string documentId = await Site.AddFileAsync("a.pdf", "%PDF"u8.ToArray());
        string ticket = await _desktop.IssueTicketAsync(await _desktop.SignInAsync(), documentId);
        HttpResponseMessage[] results = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => _desktop.RedeemAsync(ticket)));
        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.OK));
    }

    [Fact]
    public async Task ExpiredTicketIsRejected()
    {
        string documentId = await Site.AddFileAsync("a.pdf", "%PDF"u8.ToArray());
        string ticket = await _desktop.IssueTicketAsync(await _desktop.SignInAsync(), documentId);
        _desktop.Time.Advance(TimeSpan.FromSeconds(61));
        HttpResponseMessage response = await _desktop.RedeemAsync(ticket);
        Assert.Equal(HttpStatusCode.Gone, response.StatusCode);
        Assert.Contains(RedeemErrorCodes.Expired, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task AnonymousIssuanceRequiresExplicitApproval()
    {
        string documentId = await Site.AddFileAsync("a.pdf", "%PDF"u8.ToArray());
        string anonymousToken = await _desktop.TokenAsync("/account/login");
        HttpResponseMessage response = await _desktop.IssueAsync(anonymousToken, new { documentId, operation = "OpenOriginal" });
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task MissingOrInvalidAntiforgeryTokenIsRejected()
    {
        string documentId = await Site.AddFileAsync("a.pdf", "%PDF"u8.ToArray());
        await _desktop.SignInAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await _desktop.IssueAsync(null, new { documentId, operation = "OpenOriginal" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _desktop.IssueAsync("forged", new { documentId, operation = "OpenOriginal" })).StatusCode);
    }

    [Fact]
    public async Task SourceWithoutDesktopPermissionIsForbidden()
    {
        await _desktop.SetDesktopAccessAsync(Site.AllowedCrawler, false);
        string documentId = await Site.AddFileAsync("a.pdf", "%PDF"u8.ToArray());
        HttpResponseMessage response = await _desktop.IssueAsync(await _desktop.SignInAsync(), new { documentId, operation = "OpenOriginal" });
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task DesktopPermissionIsIndependentOfDocumentAccess()
    {
        // Blocked crawler: no HTTP document access; desktop access granted separately.
        await _desktop.SetDesktopAccessAsync(Site.BlockedCrawler, true);
        string documentId = await Site.AddFileAsync("b.pdf", "%PDF"u8.ToArray(), Site.BlockedCrawler, Site.BlockedRoot);
        string token = await _desktop.SignInAsync();
        Assert.Equal(HttpStatusCode.OK, (await _desktop.IssueAsync(token, new { documentId, operation = "OpenOriginal" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Site.Client.GetAsync(PreviewTestSite.OpenUrl(documentId))).StatusCode);
    }

    [Fact]
    public async Task RevokedSourcePermissionIsEnforcedAtRedemption_FixtureF()
    {
        string documentId = await Site.AddFileAsync("a.pdf", "%PDF"u8.ToArray());
        string ticket = await _desktop.IssueTicketAsync(await _desktop.SignInAsync(), documentId);
        await _desktop.SetDesktopAccessAsync(Site.AllowedCrawler, false);
        HttpResponseMessage response = await _desktop.RedeemAsync(ticket);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains(RedeemErrorCodes.Revoked, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task SignedOutAdministratorTicketIsRevoked()
    {
        string documentId = await Site.AddFileAsync("a.pdf", "%PDF"u8.ToArray());
        string ticket = await _desktop.IssueTicketAsync(await _desktop.SignInAsync(), documentId);
        await Site.Services.GetRequiredService<AdministratorAuthentication>().RevokeAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await _desktop.RedeemAsync(ticket)).StatusCode);
    }

    [Fact]
    public async Task DeletedFileIsReportedAtRedemption()
    {
        string documentId = await Site.AddFileAsync("a.pdf", "%PDF"u8.ToArray());
        string ticket = await _desktop.IssueTicketAsync(await _desktop.SignInAsync(), documentId);
        File.Delete(Site.PathOf("a.pdf"));
        HttpResponseMessage response = await _desktop.RedeemAsync(ticket);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task FileOutsideCrawlerRootIsNeverIssued()
    {
        // Crawl state of the allowed crawler pointing at a sibling directory with the same prefix.
        string sibling = Site.FilesRoot + "Backup";
        string documentId = await Site.AddFileAsync("secret.pdf", "%PDF"u8.ToArray(), Site.AllowedCrawler, sibling);
        HttpResponseMessage response = await _desktop.IssueAsync(await _desktop.SignInAsync(), new { documentId, operation = "OpenOriginal" });
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task WebPagesAndUnknownDocumentsAreNotIssued()
    {
        string web = await Site.AddWebPageAsync("https://intranet.example/page");
        string token = await _desktop.SignInAsync();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await _desktop.IssueAsync(token, new { documentId = web, operation = "OpenOriginal" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _desktop.IssueAsync(token, new { documentId = new string('f', 64), operation = "OpenOriginal" })).StatusCode);
    }

    [Theory]
    [InlineData("{\"documentId\":\"DOC\",\"operation\":\"Execute\"}")]
    [InlineData("{\"documentId\":\"DOC\",\"operation\":\"openoriginal\"}")]
    [InlineData("{\"documentId\":\"DOC\",\"operation\":\"0\"}")]
    [InlineData("{\"documentId\":\"DOC\",\"operation\":\"OpenOriginal\",\"path\":\"C:\\\\Windows\\\\System32\\\\calc.exe\"}")]
    [InlineData("{\"documentId\":\"DOC\",\"operation\":\"OpenOriginal\",\"server\":\"https://evil.example\"}")]
    [InlineData("{\"documentId\":\"DOC\",\"operation\":\"OpenInEditor\",\"executable\":\"/bin/sh\",\"arguments\":[\"-c\",\"id\"]}")]
    [InlineData("{\"documentId\":\"../../etc/passwd\",\"operation\":\"OpenOriginal\"}")]
    public async Task InjectionAttemptsInIssuanceRequestsAreRejected(string json)
    {
        string documentId = await Site.AddFileAsync("a.pdf", "%PDF"u8.ToArray());
        string token = await _desktop.SignInAsync();
        HttpRequestMessage request = new(HttpMethod.Post, "/api/desktop/launch-tickets")
        {
            Content = new StringContent(json.Replace("DOC", documentId), Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("RequestVerificationToken", token);
        HttpResponseMessage response = await Site.Client.SendAsync(request);
        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task CrossDocumentPassageActivationIsRejected()
    {
        string first = await Site.AddFileAsync("first.c", "int a;"u8.ToArray());
        string second = await Site.AddFileAsync("second.c", "int b;"u8.ToArray());
        IReadOnlyList<SearchChunk> chunks = Site.AddChunks(second, Site.AllowedCrawler, ".c", 2,
            (i, c) => c with { SourceLocation = new DocumentSourceLocation { Kind = SourceLocationKind.TextLineRange, StartLine = 10 + i, EndLine = 12 + i } });
        HttpResponseMessage response = await _desktop.IssueAsync(await _desktop.SignInAsync(), new { documentId = first, operation = "OpenInEditor", chunkId = chunks[1].Id });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("passage_mismatch", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task SelectedPassageLocationIsCarriedToTheEditor()
    {
        string documentId = await Site.AddFileAsync(Path.Combine("Shaders", "Lighting.hlsl"), "float4 main();"u8.ToArray());
        IReadOnlyList<SearchChunk> chunks = Site.AddChunks(documentId, Site.AllowedCrawler, ".hlsl", 3,
            (i, c) => c with { SourceLocation = new DocumentSourceLocation { Kind = SourceLocationKind.TextLineRange, StartLine = 128 + i * 292, EndLine = 146 + i * 306 } });
        string ticket = await _desktop.IssueTicketAsync(await _desktop.SignInAsync(), documentId, "OpenInEditor", chunks[1].Id);
        LaunchDescriptor d = JsonSerializer.Deserialize(await (await _desktop.RedeemAsync(ticket)).Content.ReadAsStringAsync(), DesktopProtocolJsonContext.Default.LaunchDescriptor)!;
        Assert.Equal(420, d.Location!.StartLine);
        Assert.Equal(452, d.Location.EndLine);
        Assert.Equal("Shaders/Lighting.hlsl", d.Source.RelativePath);
    }

    [Fact]
    public async Task UnsupportedProtocolVersionIsRejectedSafely()
    {
        string documentId = await Site.AddFileAsync("a.pdf", "%PDF"u8.ToArray());
        string ticket = await _desktop.IssueTicketAsync(await _desktop.SignInAsync(), documentId);
        HttpResponseMessage response = await _desktop.RedeemAsync(ticket, version: 2);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(RedeemErrorCodes.UnsupportedVersion, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task RedemptionRejectsUnknownFields()
    {
        HttpResponseMessage response = await Site.Client.PostAsync("/api/desktop/launch-tickets/redeem",
            new StringContent($"{{\"ticket\":\"{new string('A', 43)}\",\"protocolVersion\":1,\"path\":\"/etc/passwd\"}}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task TicketsAndAbsolutePathsNeverAppearInLogs()
    {
        string documentId = await Site.AddFileAsync("confidential-plan.pdf", "%PDF"u8.ToArray());
        string token = await _desktop.SignInAsync();
        string ticket = await _desktop.IssueTicketAsync(token, documentId);
        await _desktop.RedeemAsync(ticket);
        await _desktop.RedeemAsync(ticket);
        string logs = string.Join('\n', _desktop.Logs.Messages);
        Assert.Contains("Desktop launch ticket issuance succeeded", logs);
        Assert.Contains("Desktop launch ticket redemption succeeded", logs);
        Assert.Contains("redemption rejected: invalid_ticket", logs);
        Assert.DoesNotContain(ticket, logs);
        Assert.DoesNotContain(token, logs);
        Assert.DoesNotContain(Site.PathOf("confidential-plan.pdf"), logs);
    }

    [Fact]
    public async Task McpClientsCannotIssueTickets()
    {
        string documentId = await Site.AddFileAsync("a.pdf", "%PDF"u8.ToArray());
        HttpRequestMessage request = new(HttpMethod.Post, "/api/desktop/launch-tickets")
        {
            Content = new StringContent($"{{\"documentId\":\"{documentId}\",\"operation\":\"OpenOriginal\"}}", Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", OfflineLanternHost.ApiKey);
        HttpResponseMessage response = await Site.Client.SendAsync(request);
        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
    }
}

[Trait("Category", "Component")]
public sealed class DesktopLaunchPolicyHttpTests
{
    [Fact]
    public async Task ExplicitlyApprovedAnonymousIssuanceWorks()
    {
        await using DesktopTestSite desktop = new(new Dictionary<string, string?> { ["DesktopIntegration:AllowAnonymousLaunchTickets"] = "true" });
        await desktop.InitializeAsync();
        string documentId = await desktop.Site.AddFileAsync("a.pdf", "%PDF"u8.ToArray());
        string ticket = await desktop.IssueTicketAsync(await desktop.TokenAsync("/account/login"), documentId);
        Assert.Equal(HttpStatusCode.OK, (await desktop.RedeemAsync(ticket)).StatusCode);
    }

    [Fact]
    public async Task DisabledOperationIsRejected()
    {
        await using DesktopTestSite desktop = new(new Dictionary<string, string?> { ["DesktopIntegration:AllowOpenInEditor"] = "false" });
        await desktop.InitializeAsync();
        string documentId = await desktop.Site.AddFileAsync("a.c", "int a;"u8.ToArray());
        string token = await desktop.SignInAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await desktop.IssueAsync(token, new { documentId, operation = "OpenInEditor" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await desktop.IssueAsync(token, new { documentId, operation = "RevealFile" })).StatusCode);
    }

    [Fact]
    public async Task RequestsAreRateLimited()
    {
        await using DesktopTestSite desktop = new(new Dictionary<string, string?> { ["DesktopIntegration:RateLimiting:RequestsPerMinute"] = "3" });
        await desktop.InitializeAsync();
        HttpStatusCode[] codes = new HttpStatusCode[5];
        for (int i = 0; i < codes.Length; i++) codes[i] = (await desktop.RedeemAsync(new string('A', 43))).StatusCode;
        Assert.Equal([HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.TooManyRequests, HttpStatusCode.TooManyRequests], codes);
        HttpResponseMessage limited = await desktop.RedeemAsync(new string('A', 43));
        Assert.Contains(RedeemErrorCodes.RateLimited, await limited.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task OutstandingTicketLimitIsEnforced()
    {
        await using DesktopTestSite desktop = new(new Dictionary<string, string?> { ["DesktopIntegration:MaxOutstandingTickets"] = "2" });
        await desktop.InitializeAsync();
        string documentId = await desktop.Site.AddFileAsync("a.pdf", "%PDF"u8.ToArray());
        string token = await desktop.SignInAsync();
        await desktop.IssueTicketAsync(token, documentId);
        await desktop.IssueTicketAsync(token, documentId);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await desktop.IssueAsync(token, new { documentId, operation = "OpenOriginal" })).StatusCode);
    }
}
