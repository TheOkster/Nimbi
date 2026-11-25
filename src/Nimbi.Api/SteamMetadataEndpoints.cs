using Nimbi.Api.Sources.Steam;

namespace Nimbi.Api;

internal static class SteamMetadataEndpoints
{
    private sealed record EnrichRequest(IReadOnlyList<Guid>? GameIds);
    private sealed record StoreReferenceRequest(string? StoreReference);

    public static void MapSteamMetadata(this WebApplication app)
    {
        app.MapPost("/api/providers/steam/enrich", async (
            EnrichRequest request, SteamStoreMetadata steam, CancellationToken cancellationToken) =>
        {
            if (request.GameIds is not { Count: > 0 and <= SteamStoreMetadata.MaxBatchSize } || request.GameIds.Contains(Guid.Empty))
                return Results.BadRequest(new { error = $"Supply one to {SteamStoreMetadata.MaxBatchSize} valid game IDs." });
            return await Enrich(steam, request.GameIds, null, cancellationToken);
        });

        app.MapPost("/api/games/{id:guid}/metadata/steam", async (
            Guid id, StoreReferenceRequest request, SteamStoreMetadata steam, CancellationToken cancellationToken) =>
        {
            uint? appId = null;
            if (!string.IsNullOrWhiteSpace(request.StoreReference))
            {
                appId = SteamStoreMetadata.ParseStoreReference(request.StoreReference);
                if (appId is null)
                    return Results.BadRequest(new { error = "Enter a Steam App ID or a link to a Steam store game page." });
            }
            return await Enrich(steam, [id], appId, cancellationToken);
        });
    }

    private static async Task<IResult> Enrich(SteamStoreMetadata steam, IReadOnlyList<Guid> ids, uint? appId, CancellationToken cancellationToken)
    {
        try { return Results.Ok(await steam.EnrichAsync(ids, appId, cancellationToken)); }
        catch (SteamStoreException error) { return Results.Json(new { error = error.Message }, statusCode: error.Status); }
    }
}
