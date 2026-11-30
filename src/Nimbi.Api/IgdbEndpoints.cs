using Nimbi.Api.Sources;
using Nimbi.Api.Libraries;
using Nimbi.Api.Sources.Igdb;

namespace Nimbi.Api;

internal static class IgdbEndpoints
{
    private sealed record MatchRequest(int? IgdbId);
    private sealed record EnrichRequest(IReadOnlyList<Guid>? GameIds);

    public static void MapIgdb(this WebApplication app)
    {
        app.MapGet("/api/games/{id:guid}/igdb/matches", async (Guid id, string? search, IGameRepository library, IgdbEnricher igdb, CancellationToken ct) =>
        {
            var game = await library.GetAsync(id, ct);
            if (game is null) return Results.NotFound();
            try { return Results.Ok(await igdb.SearchMatchesAsync(game, ct, search)); }
            catch (IgdbException error) { return Results.Json(new { error = error.Message }, statusCode: error.Status); }
            catch (ArtworkException error) { return Results.Json(new { error = error.Message }, statusCode: error.Status); }
        });
        app.MapGet("/api/games/{id:guid}/igdb/preview/{matchId:int}", async (Guid id, int matchId, IGameRepository library, IgdbEnricher igdb, CancellationToken ct) =>
        {
            if (matchId <= 0 || await library.GetAsync(id, ct) is null) return Results.NotFound();
            try { var preview = await igdb.PreviewAsync(matchId, ct); return preview is null ? Results.NotFound() : Results.Ok(preview); }
            catch (IgdbException error) { return Results.Json(new { error = error.Message }, statusCode: error.Status); }
        });
        app.MapPut("/api/games/{id:guid}/igdb/match", async (Guid id, MatchRequest request, IGameRepository library, IgdbEnricher igdb, CancellationToken ct) =>
        {
            var game = await library.GetAsync(id, ct);
            if (game is null) return Results.NotFound();
            if (request.IgdbId is <= 0) return Results.BadRequest();
            try
            {
                if (request.IgdbId is int chosen && !(await igdb.SearchMatchesAsync(game, ct)).Any(item => item.Id == chosen))
                    return Results.BadRequest(new { error = "Select a game from the current IGDB results." });
                return library.SetIgdbMatch(id, request.IgdbId) ? Results.NoContent() : Results.NotFound();
            }
            catch (IgdbException error) { return Results.Json(new { error = error.Message }, statusCode: error.Status); }
            catch (ArtworkException error) { return Results.Json(new { error = error.Message }, statusCode: error.Status); }
        });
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
