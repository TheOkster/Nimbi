using Nimbi.Api.Sources;
using Nimbi.Api.Sources.Igdb;

namespace Nimbi.Api;

internal static class IgdbEndpoints
{
    private sealed record EnrichRequest(IReadOnlyList<Guid>? GameIds);

    public static void MapIgdb(this WebApplication app)
    {
        app.MapPost("/api/providers/igdb/enrich", async (
            EnrichRequest request, IgdbEnricher igdb, ProviderCredentials credentials, CancellationToken cancellationToken) =>
        {
            if (request.GameIds is not { Count: > 0 and <= IgdbEnricher.MaxBatchSize }
                || request.GameIds.Contains(Guid.Empty))
                return Results.BadRequest(new { error = $"Supply one to {IgdbEnricher.MaxBatchSize} valid game IDs." });
            try
            {
                if (credentials.Get("igdb") is null)
                    return Results.Json(new { error = "Set up IGDB in Settings to use it." }, statusCode: 503);
                return Results.Ok(await igdb.EnrichAsync(request.GameIds, cancellationToken));
            }
            catch (IgdbException error)
            {
                return Results.Json(new { error = error.Message }, statusCode: error.Status);
            }
            catch (ArtworkException error)
            {
                return Results.Json(new { error = error.Message }, statusCode: error.Status);
            }
        });
    }
}
