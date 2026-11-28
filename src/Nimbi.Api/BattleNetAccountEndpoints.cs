using Nimbi.Api.Sources.BattleNet;

namespace Nimbi.Api;

internal static class BattleNetAccountEndpoints
{
    public static void MapBattleNetAccount(this WebApplication app)
    {
        var routes = app.MapGroup("/api/sources/battlenet");
        routes.AddEndpointFilter(async (context, next) =>
        {
            if (!ArtworkEndpoints.IsLocal(context.HttpContext))
                return Results.Json(new { error = "Battle.net account actions are available on this device." }, statusCode: 403);
            try { return await next(context); }
            catch (BattleNetImportException error) { return Results.Json(new { error = error.Message }, statusCode: 502); }
        });
        routes.MapGet("", (BattleNetLibraryImport battlenet) => Results.Ok(battlenet.Status()));
        routes.MapPost("/import", async (ImportRequest request, BattleNetLibraryImport battlenet, CancellationToken ct) =>
            Results.Ok(await battlenet.ImportAsync(request.Payload ?? "", ct)));
        routes.MapPost("/sync", () => Results.Ok(new { deferred = true }));
        routes.MapDelete("", (BattleNetLibraryImport battlenet) =>
        {
            battlenet.Disconnect();
            return Results.NoContent();
        });
    }

    private sealed record ImportRequest(string? Payload);
}
