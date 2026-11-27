using Nimbi.Api.Sources.Humble;

namespace Nimbi.Api;

internal static class HumbleAccountEndpoints
{
    public static void MapHumbleAccount(this WebApplication app)
    {
        var routes = app.MapGroup("/api/sources/humble");
        routes.AddEndpointFilter(async (context, next) =>
        {
            if (!ArtworkEndpoints.IsLocal(context.HttpContext))
                return Results.Json(new { error = "Humble account actions are available on this device." }, statusCode: 403);
            try { return await next(context); }
            catch (HumbleImportException error) { return Results.Json(new { error = error.Message }, statusCode: 502); }
        });
        routes.MapGet("", (HumbleLibraryImport humble) => Results.Ok(humble.Status()));
        routes.MapPost("/import", async (ImportRequest request, HumbleLibraryImport humble, CancellationToken ct) =>
            Results.Ok(await humble.ImportAsync(request.Payload ?? "", ct)));
        routes.MapPost("/sync", () => Results.Ok(new { deferred = true }));
        routes.MapDelete("", (HumbleLibraryImport humble) =>
        {
            humble.Disconnect();
            return Results.NoContent();
        });
    }

    private sealed record ImportRequest(string? Payload);
}
