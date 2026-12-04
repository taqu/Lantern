using Lantern.Core.DocumentAccess;

namespace Lantern.Web.DocumentAccess;

public static class DocumentAccessEndpoints
{
    public static IEndpointRouteBuilder MapDocumentAccessEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/documents/{encodedId}/open", HandleOpenAsync);
        endpoints.MapGet("/documents/{encodedId}/download", HandleDownloadAsync);
        return endpoints;
    }

    private static Task<IResult> HandleOpenAsync(
        string encodedId,
        IDocumentAccessService service,
        HttpContext ctx,
        CancellationToken ct) =>
        ServeAsync(encodedId, preferAttachment: false, service, ctx, ct);

    private static Task<IResult> HandleDownloadAsync(
        string encodedId,
        IDocumentAccessService service,
        HttpContext ctx,
        CancellationToken ct) =>
        ServeAsync(encodedId, preferAttachment: true, service, ctx, ct);

    private static async Task<IResult> ServeAsync(
        string encodedId,
        bool preferAttachment,
        IDocumentAccessService service,
        HttpContext ctx,
        CancellationToken ct)
    {
        // Authorization runs on every request, including range and conditional requests.
        DocumentAccessOutcome outcome = await service.ResolveAsync(encodedId, preferAttachment, ct);

        if (!outcome.IsSuccess)
        {
            return outcome.Error switch
            {
                DocumentAccessError.Disabled => Results.Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Document access is disabled."),
                DocumentAccessError.NotFound => Results.NotFound(),
                DocumentAccessError.Forbidden => Results.Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Access to this document is not permitted."),
                DocumentAccessError.Unavailable => Results.Problem(
                    statusCode: StatusCodes.Status503ServiceUnavailable,
                    title: "The document is temporarily unavailable."),
                _ => Results.Problem(
                    statusCode: StatusCodes.Status500InternalServerError,
                    title: "An error occurred while retrieving the document.")
            };
        }

        string filePath = outcome.FilePath!;
        string contentType = outcome.ContentType!;
        string fileName = outcome.FileName!;
        bool isAttachment = !outcome.IsInline;

        ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
        ctx.Response.Headers["Cache-Control"] = "no-store, private";

        // The preview panel embeds inline PDFs from the Lantern origin. Permit same-origin
        // framing for that single response type only; everything else stays X-Frame-Options: DENY.
        if (outcome.IsInline && string.Equals(contentType, "application/pdf", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Response.Headers["X-Frame-Options"] = "SAMEORIGIN";
            ctx.Response.Headers["Content-Security-Policy"] = "frame-ancestors 'self'";
        }

        string encodedFileName = Uri.EscapeDataString(fileName);
        string disposition = isAttachment
            ? $"attachment; filename=\"{encodedFileName}\"; filename*=UTF-8''{encodedFileName}"
            : $"inline; filename=\"{encodedFileName}\"; filename*=UTF-8''{encodedFileName}";

        ctx.Response.Headers["Content-Disposition"] = disposition;

        return Results.File(filePath, contentType, enableRangeProcessing: true);
    }
}
