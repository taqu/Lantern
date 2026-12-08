using System.Diagnostics;
using System.Security.Claims;
using Lantern.Core.Desktop;
using Lantern.Core.DocumentPreview;
using Lantern.Core.Search;
using Lantern.DesktopProtocol;
using Lantern.Web.Administration;
using Microsoft.Extensions.Options;

namespace Lantern.Web.Desktop;

public sealed record LaunchTicketRequest(string? DocumentId, string? Operation, string? ChunkId);

public sealed record LaunchTicketIssued(string ActivationUri, DateTimeOffset ExpiresAt);

public sealed record IssueOutcome(int StatusCode, string? Error, LaunchTicketIssued? Issued)
{
    public static IssueOutcome Fail(int status, string error) => new(status, error, null);
}

public sealed record RedeemOutcome(int StatusCode, string? Error, LaunchDescriptor? Descriptor);

/// <summary>
/// Issues and redeems launch tickets. Issuance validates the requester, operation, source policy
/// and passage ownership; redemption consumes the ticket atomically and then re-checks the current
/// configuration, administrator session and source policy before returning a descriptor.
/// </summary>
public sealed class DesktopLaunchService(
    IOptionsMonitor<DesktopIntegrationOptions> options,
    LaunchTicketStore store,
    IDesktopSourceResolver resolver,
    IDocumentContentStore contentStore,
    AdministratorAuthentication administrators,
    ILogger<DesktopLaunchService> logger)
{
    public DesktopIntegrationOptions Options => options.CurrentValue;

    /// <summary>Whether this requester may be offered desktop actions at all (presentation hint; issuance re-checks).</summary>
    public bool CanRequest(bool isAdministrator) => Options.Enabled && (isAdministrator || Options.AllowAnonymousLaunchTickets);

    public bool IsOperationAllowed(DesktopLaunchOperation operation) => operation switch
    {
        DesktopLaunchOperation.OpenOriginal => Options.AllowOpenOriginal,
        DesktopLaunchOperation.RevealFile => Options.AllowRevealFile,
        DesktopLaunchOperation.OpenDirectory => Options.AllowOpenDirectory,
        DesktopLaunchOperation.OpenInEditor => Options.AllowOpenInEditor,
        _ => false,
    };

    public IReadOnlyList<DesktopLaunchOperation> AllowedOperations() =>
        Enum.GetValues<DesktopLaunchOperation>().Where(IsOperationAllowed).ToList();

    /// <param name="administrator">A principal whose administrator session was validated, or null for an anonymous requester.</param>
    public async Task<IssueOutcome> IssueAsync(LaunchTicketRequest request, ClaimsPrincipal? administrator, CancellationToken ct)
    {
        Stopwatch watch = Stopwatch.StartNew();
        IssueOutcome outcome = await IssueCoreAsync(request, administrator, ct);
        logger.LogInformation(
            "Desktop launch ticket issuance {Outcome} for document {DocumentId} operation {Operation} requester {Requester} in {ElapsedMs} ms",
            outcome.Issued != null ? "succeeded" : "rejected: " + outcome.Error, Truncate(request.DocumentId), Truncate(request.Operation),
            administrator != null ? "administrator" : "anonymous", Math.Round(watch.Elapsed.TotalMilliseconds, 1));
        return outcome;
    }

    private async Task<IssueOutcome> IssueCoreAsync(LaunchTicketRequest request, ClaimsPrincipal? administrator, CancellationToken ct)
    {
        DesktopIntegrationOptions o = Options;
        if (!o.Enabled) return IssueOutcome.Fail(StatusCodes.Status404NotFound, RedeemErrorCodes.Disabled);
        if (administrator == null && !o.AllowAnonymousLaunchTickets) return IssueOutcome.Fail(StatusCodes.Status403Forbidden, "forbidden");
        if (!Enum.TryParse(request.Operation, ignoreCase: false, out DesktopLaunchOperation operation) || !Enum.IsDefined(operation)
            || request.Operation != operation.ToString())
            return IssueOutcome.Fail(StatusCodes.Status400BadRequest, "unsupported_operation");
        if (!IsOperationAllowed(operation)) return IssueOutcome.Fail(StatusCodes.Status403Forbidden, "operation_disabled");
        if (string.IsNullOrEmpty(request.DocumentId)) return IssueOutcome.Fail(StatusCodes.Status400BadRequest, RedeemErrorCodes.InvalidRequest);

        (DesktopSource? source, DesktopSourceError error) = await resolver.ResolveAsync(request.DocumentId, ct);
        if (source == null) return SourceFailure(error);

        LaunchLocation? location = null;
        if (!string.IsNullOrEmpty(request.ChunkId))
        {
            if (request.ChunkId.Length > 200) return IssueOutcome.Fail(StatusCodes.Status400BadRequest, RedeemErrorCodes.InvalidRequest);
            if (contentStore.IsAvailable)
            {
                SearchChunk? chunk = await contentStore.GetChunkAsync(request.ChunkId, ct);
                // A passage from another document can never supply this document's location.
                if (chunk == null || chunk.DocumentId != request.DocumentId)
                    return IssueOutcome.Fail(StatusCodes.Status400BadRequest, "passage_mismatch");
                location = LocationFor(operation, chunk.SourceLocation);
            }
        }

        LaunchDescriptor probe = Descriptor(request.DocumentId, operation, source, location);
        if (LaunchDescriptorRules.Validate(probe) != null) return IssueOutcome.Fail(StatusCodes.Status422UnprocessableEntity, "unsupported_source");

        (string? ticket, LaunchTicketGrant? grant) = store.Issue((now, expires) =>
            new LaunchTicketGrant(request.DocumentId, operation, source.CrawlerId, request.ChunkId, location, administrator, now, expires));
        if (ticket == null || grant == null) return IssueOutcome.Fail(StatusCodes.Status429TooManyRequests, "too_many_outstanding_tickets");

        string uri = $"lantern://open?version={DesktopProtocolVersion.Activation}&server={o.ServerId}&ticket={ticket}";
        return new IssueOutcome(StatusCodes.Status200OK, null, new LaunchTicketIssued(uri, grant.ExpiresAt));
    }

    public async Task<RedeemOutcome> RedeemAsync(RedeemRequest? request, CancellationToken ct)
    {
        Stopwatch watch = Stopwatch.StartNew();
        string reference = request?.Ticket is { } t && LaunchTicketFormat.IsWellFormed(t) ? LaunchTicketStore.Reference(t) : "-";
        (RedeemOutcome outcome, LaunchTicketGrant? grant) = await RedeemCoreAsync(request, ct);
        logger.LogInformation(
            "Desktop launch ticket redemption {Outcome} for ticket ref {TicketRef} document {DocumentId} operation {Operation} in {ElapsedMs} ms",
            outcome.Descriptor != null ? "succeeded" : "rejected: " + outcome.Error, reference,
            grant?.DocumentId ?? "-", grant?.Operation.ToString() ?? "-", Math.Round(watch.Elapsed.TotalMilliseconds, 1));
        return outcome;
    }

    private async Task<(RedeemOutcome, LaunchTicketGrant?)> RedeemCoreAsync(RedeemRequest? request, CancellationToken ct)
    {
        DesktopIntegrationOptions o = Options;
        if (!o.Enabled) return (Error(StatusCodes.Status404NotFound, RedeemErrorCodes.Disabled), null);
        if (request == null) return (Error(StatusCodes.Status400BadRequest, RedeemErrorCodes.InvalidRequest), null);
        if (request.ProtocolVersion != DesktopProtocolVersion.Descriptor) return (Error(StatusCodes.Status400BadRequest, RedeemErrorCodes.UnsupportedVersion), null);

        // Consumed first: whatever happens next, the ticket can never be used again.
        (LaunchTicketGrant? grant, TicketRedemptionFailure failure) = store.Redeem(request.Ticket);
        switch (failure)
        {
            case TicketRedemptionFailure.Malformed or TicketRedemptionFailure.Unknown:
                return (Error(StatusCodes.Status400BadRequest, RedeemErrorCodes.InvalidTicket), null);
            case TicketRedemptionFailure.Expired:
                return (Error(StatusCodes.Status410Gone, RedeemErrorCodes.Expired), null);
        }

        // Authorization is evaluated again against current state, not trusted from issuance.
        if (!IsOperationAllowed(grant!.Operation)) return (Error(StatusCodes.Status403Forbidden, RedeemErrorCodes.Revoked), grant);
        if (grant.Administrator != null)
        {
            if (!await administrators.IsSessionValidAsync(grant.Administrator, ct) && !o.AllowAnonymousLaunchTickets)
                return (Error(StatusCodes.Status403Forbidden, RedeemErrorCodes.Revoked), grant);
        }
        else if (!o.AllowAnonymousLaunchTickets)
        {
            return (Error(StatusCodes.Status403Forbidden, RedeemErrorCodes.Revoked), grant);
        }

        (DesktopSource? source, DesktopSourceError error) = await resolver.ResolveAsync(grant.DocumentId, ct);
        if (source == null)
            return (Error(error == DesktopSourceError.NotFound ? StatusCodes.Status404NotFound : StatusCodes.Status403Forbidden,
                error == DesktopSourceError.NotFound ? RedeemErrorCodes.NotFound : RedeemErrorCodes.Revoked), grant);
        if (source.CrawlerId != grant.CrawlerId) return (Error(StatusCodes.Status403Forbidden, RedeemErrorCodes.Revoked), grant);

        LaunchDescriptor descriptor = Descriptor(grant.DocumentId, grant.Operation, source, grant.Location);
        if (LaunchDescriptorRules.Validate(descriptor) != null) return (Error(StatusCodes.Status403Forbidden, RedeemErrorCodes.Revoked), grant);
        return (new RedeemOutcome(StatusCodes.Status200OK, null, descriptor), grant);
    }

    internal static LaunchDescriptor Descriptor(string documentId, DesktopLaunchOperation operation, DesktopSource source, LaunchLocation? location) => new()
    {
        ProtocolVersion = DesktopProtocolVersion.Descriptor,
        DocumentId = documentId,
        Operation = operation,
        Source = new LaunchSource
        {
            Kind = "Filesystem",
            Platform = source.Platform,
            RootId = source.CrawlerId.ToString("D"),
            RelativePath = source.RelativePath,
            Revision = new LaunchRevision { LastWriteTimeUtc = source.LastWriteTimeUtc, Size = source.Size },
        },
        Location = location,
        DisplayName = source.DisplayName.Length > LaunchDescriptorRules.MaxDisplayNameLength ? source.DisplayName[..LaunchDescriptorRules.MaxDisplayNameLength] : source.DisplayName,
    };

    /// <summary>Only structured, validated positions are passed on; localized labels are never parsed.</summary>
    internal static LaunchLocation? LocationFor(DesktopLaunchOperation operation, DocumentSourceLocation? location)
    {
        if (location == null) return null;
        static bool Valid(int? v) => v is >= 1 and <= LaunchDescriptorRules.MaxPosition;
        return operation switch
        {
            DesktopLaunchOperation.OpenInEditor when Valid(location.StartLine) && Valid(location.EndLine ?? location.StartLine)
                => new LaunchLocation { StartLine = location.StartLine, EndLine = Math.Max(location.StartLine!.Value, location.EndLine ?? location.StartLine!.Value) },
            DesktopLaunchOperation.OpenOriginal when Valid(location.StartPage) => new LaunchLocation { Page = location.StartPage },
            DesktopLaunchOperation.OpenOriginal when Valid(location.StartSlide) => new LaunchLocation { Slide = location.StartSlide },
            _ => null,
        };
    }

    private static IssueOutcome SourceFailure(DesktopSourceError error) => error switch
    {
        DesktopSourceError.NotFound => IssueOutcome.Fail(StatusCodes.Status404NotFound, RedeemErrorCodes.NotFound),
        DesktopSourceError.Unsupported => IssueOutcome.Fail(StatusCodes.Status422UnprocessableEntity, "unsupported_source"),
        _ => IssueOutcome.Fail(StatusCodes.Status403Forbidden, "forbidden"),
    };

    private static RedeemOutcome Error(int status, string code) => new(status, code, null);

    private static string Truncate(string? value) => value == null ? "-" : value.Length > 80 ? value[..80] : value;
}
