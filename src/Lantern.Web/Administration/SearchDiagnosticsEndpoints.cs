using Lantern.Core.Search;
using Lantern.Infrastructure.Search;
using Microsoft.Extensions.Options;

namespace Lantern.Web.Administration;

public static class SearchDiagnosticsEndpoints
{
    public static void MapSearchDiagnosticsEndpoints(this WebApplication app)
    {
        app.MapGet("/api/admin/search/diagnostics", async (
            HttpContext context,
            IOptions<SearchDiagnosticsOptions> options,
            ISearchDiagnosticsService? diagnostics,
            string? q,
            string? mode,
            double? semanticRatio,
            double? threshold,
            int? limit,
            CancellationToken ct) =>
        {
            if (!options.Value.Enabled || diagnostics == null)
                return Results.NotFound(new { error = "Search diagnostics are not enabled. Set SearchDiagnostics:Enabled=true in configuration." });

            if (string.IsNullOrWhiteSpace(q))
                return Results.BadRequest(new { error = "Query parameter 'q' is required." });

            SearchMode searchMode = mode?.ToLowerInvariant() switch
            {
                "keyword" => SearchMode.Keyword,
                "hybrid" => SearchMode.Hybrid,
                _ => SearchMode.Hybrid,
            };

            int resultLimit = Math.Clamp(limit ?? 20, 1, 100);

            try
            {
                SearchDiagnosticsResult result = await diagnostics.DiagnoseAsync(
                    q, searchMode, semanticRatio, threshold, resultLimit, ct);
                return Results.Ok(result);
            }
            catch (SearchException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status502BadGateway);
            }
        }).RequireAuthorization(AdministratorAuthentication.Policy);
    }
}
