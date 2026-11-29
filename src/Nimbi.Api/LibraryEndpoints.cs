using Microsoft.Data.Sqlite;
using Nimbi.Api.Libraries;
using Nimbi.Api.Models;
using Nimbi.Api.Sources.Igdb;

namespace Nimbi.Api;

internal static class LibraryEndpoints
{
    public static void MapLibraryEdits(this WebApplication app)
    {
        var games = app.MapGroup("/api/games");
        games.MapPost("/", (CreateManualGame request, IGameRepository repository, IgdbAutoEnrichment automatic) => Write(() =>
        {
            var id = repository.CreateManual(request);
            automatic.Request();
            return Results.Created($"/api/games/{id}", new { id });
        }));
        games.MapPut("/{id:guid}/details", (Guid id, EditGameDetails request, IGameRepository repository) =>
            Write(() => Result(repository.EditDetails(id, request))));
        games.MapPut("/{id:guid}/personal", (Guid id, EditGamePersonal request, IGameRepository repository) =>
            Write(() => Result(repository.EditPersonal(id, request))));
        games.MapPut("/{id:guid}/playtime", (Guid id, EditGamePlaytime request, IGameRepository repository) =>
            Write(() => Result(repository.EditPlaytime(id, request))));
        games.MapPut("/category", (CategorizeGames request, IGameRepository repository) =>
            Write(() => Result(repository.Categorize(request))));
    }

    private static IResult Result(bool updated) => updated ? Results.NoContent() : Results.NotFound();

    private static IResult Write(Func<IResult> action)
    {
        try { return action(); }
        catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
        catch (SqliteException ex) when (ex.SqliteExtendedErrorCode == 1811)
        {
            return Results.BadRequest(new { error = "One or more catalog IDs are invalid." });
        }
    }
}
