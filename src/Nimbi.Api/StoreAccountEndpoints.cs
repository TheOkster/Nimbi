using Nimbi.Api.Sources;

namespace Nimbi.Api;

internal static class StoreAccountEndpoints
{
    private sealed record ConnectRequest(string? Code);

    public static void MapStoreAccount<TClient>(this WebApplication app, string provider)
        where TClient : IStoreAccountClient
    {
        var routes = app.MapGroup($"/api/sources/{provider}");
        routes.AddEndpointFilter(async (context, next) =>
        {
            if (!ArtworkEndpoints.IsLocal(context.HttpContext))
                return Results.Json(new { error = "Store account actions are available on this device." }, statusCode: 403);
            try { return await next(context); }
            catch (StoreAccountException error) { return Results.Json(new { error = error.Message }, statusCode: error.Status); }
            catch (ArtworkException error) { return Results.Json(new { error = error.Message }, statusCode: error.Status); }
        });
        routes.MapGet("", (StoreConnectionService<TClient> store) => Results.Ok(store.Status()));
        routes.MapPost("/connect", async (ConnectRequest request, StoreConnectionService<TClient> store, CancellationToken ct) =>
            Results.Ok(await store.ConnectAsync(request.Code ?? "", ct)));
        routes.MapPost("/sync", async (StoreConnectionService<TClient> store, CancellationToken ct) =>
            Results.Ok(await store.SyncAsync(ct)));
        routes.MapPost("/achievements/{gameId:guid}/{copyId:guid}", async
            (Guid gameId, Guid copyId, StoreConnectionService<TClient> store, CancellationToken ct) =>
            await store.SyncActivityAsync(gameId, copyId, ct) ? Results.NoContent() : Results.NotFound());
        routes.MapDelete("", async (StoreConnectionService<TClient> store, CancellationToken ct) =>
        {
            await store.DisconnectAsync(ct);
            return Results.NoContent();
        });
    }
}
