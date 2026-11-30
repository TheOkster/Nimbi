using Microsoft.Data.Sqlite;
using Nimbi.Api.Libraries;
using Nimbi.Api.Models;
using Nimbi.Api.Sources.Igdb;
using Nimbi.Api.Sources;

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
        games.MapPost("/manual-import", (CreateManualGame[] requests, IGameRepository repository, IgdbAutoEnrichment automatic, IntegrationDiagnostics diagnostics) =>
        {
            var attempt = diagnostics.Start("csv", "manual_import");
            attempt.Record("validation", total: requests.Length);
            try
            {
                var count = repository.ImportManual(requests);
                attempt.Record("import_completed", added: count, total: requests.Length);
                automatic.Request();
                return Results.Ok(new { added = count });
            }
            catch (ArgumentException)
            {
                attempt.Record("failed", "invalid_input", total: requests.Length);
                return Results.BadRequest(new { error = "Check the imported game details." });
            }
            catch (SqliteException)
            {
                attempt.Record("failed", "database_error", total: requests.Length);
                return Results.BadRequest(new { error = "Could not save the import. Check the selected platforms." });
            }
        });
        games.MapPut("/{id:guid}/edit", (Guid id, EditGameFull request, IGameRepository repository) =>
            Write(() => Result(repository.EditFull(id, request))));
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
