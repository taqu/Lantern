using System.Text.Json.Serialization;
using Lantern.Core.DocumentAccess;
using Lantern.Core.DocumentPreview;

namespace Lantern.Web.DocumentAccess;

/// <summary>
/// <c>GET /documents/{encodedId}/preview</c> returns structured, bounded preview data.
/// It never returns file bytes (those stay on <c>/open</c> and <c>/download</c>) and never
/// accepts paths or URLs: only the canonical document identifier, an optional chunk identifier
/// and an ordinal to continue navigation from.
/// </summary>
public static class DocumentPreviewEndpoints
{
    private static readonly System.Text.Json.JsonSerializerOptions JsonOptions = new(System.Text.Json.JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public static IEndpointRouteBuilder MapDocumentPreviewEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/documents/{encodedId}/preview", HandlePreviewAsync);
        return endpoints;
    }

    private static async Task<IResult> HandlePreviewAsync(
        string encodedId,
        string? chunkId,
        int? after,
        int? before,
        string? q,
        IDocumentPreviewService service,
        HttpContext ctx,
        CancellationToken ct)
    {
        // Private document content: never store in shared or browser caches.
        ctx.Response.Headers["Cache-Control"] = "no-store, private";
        ctx.Response.Headers["Pragma"] = "no-cache";
        ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";

        string documentId;
        try
        {
            documentId = DocumentAccessId.Decode(encodedId);
        }
        catch
        {
            return Results.NotFound();
        }

        DocumentPreviewResult result = await service.GetPreviewAsync(
            new DocumentPreviewRequest(documentId, chunkId, after, before, q), ct);

        if (result.IsSuccess)
            return Results.Json(result.Preview, JsonOptions);

        return result.Error switch
        {
            DocumentPreviewError.Disabled => Results.Problem(
                statusCode: StatusCodes.Status403Forbidden, title: "Document preview is disabled."),
            DocumentPreviewError.NotFound => Results.NotFound(),
            DocumentPreviewError.Forbidden => Results.Problem(
                statusCode: StatusCodes.Status403Forbidden, title: "Preview of this document is not permitted."),
            DocumentPreviewError.InvalidRequest => Results.Problem(
                statusCode: StatusCodes.Status400BadRequest, title: "The preview request is not valid."),
            DocumentPreviewError.Timeout => Results.Problem(
                statusCode: StatusCodes.Status504GatewayTimeout, title: "The preview request timed out."),
            _ => Results.Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable, title: "Document preview is temporarily unavailable.")
        };
    }
}
