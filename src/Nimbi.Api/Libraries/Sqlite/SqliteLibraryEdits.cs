using Microsoft.Data.Sqlite;
using Nimbi.Api.Models;

namespace Nimbi.Api.Libraries.Sqlite;

public sealed partial class SqliteGameRepository
{
    public bool EditPlaytime(Guid id, EditGamePlaytime request)
    {
        if (request.PlaytimeSeconds is < 0) throw new ArgumentException("Playtime cannot be negative.");
        if (request.PlaytimeSeconds is not null && request.AdjustmentSeconds is not null)
            throw new ArgumentException("Choose a fixed playtime or an adjustment.");
        return Write((connection, tx) => Execute(connection, tx, """
            UPDATE games SET metadata_json = json_set(COALESCE(metadata_json, '{}'),
                '$.manualPlaytimeSeconds', $playtime, '$.playtimeAdjustmentSeconds', $adjustment)
            WHERE id=$id;
            """, ("$id", id), ("$playtime", request.PlaytimeSeconds), ("$adjustment", request.AdjustmentSeconds)) > 0);
    }

    public Guid CreateManual(CreateManualGame request)
    {
        if (string.IsNullOrWhiteSpace(request.Title)) throw new ArgumentException("A title is required.");
        var id = Guid.NewGuid();
        return Write((connection, tx) =>
        {
            SqliteGameWriter.UpsertGame(connection, tx, new Game
            {
                Id = id,
                Title = request.Title.Trim(),
                Artwork = new Artwork(Clean(request.CoverUrl), Clean(request.CoverUrl)),
                User = new UserLibraryState("backlog", null, null, []),
                Copies = [new GameCopy
                {
                    Id = Guid.NewGuid(),
                    SourceId = "manual",
                    PlatformId = RequireId(request.PlatformId),
                    StorefrontId = RequireId(request.StorefrontId),
                    Format = request.Format,
                    AddedAt = DateTimeOffset.UtcNow
                }]
            });
            return id;
        });
    }

    public bool EditDetails(Guid id, EditGameDetails request)
    {
        var platforms = request.PlatformIds?.Select(RequireId).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (platforms is { Length: 0 }) throw new ArgumentException("Select at least one platform.");
        var platformData = platforms is null ? null : System.Text.Json.JsonSerializer.Serialize(platforms);
        return Write((connection, tx) =>
        {
            if (request.CopyId is not null && Execute(connection, tx, """
                UPDATE copies SET platform_id=COALESCE($platform, platform_id),
                    provider_data_json=CASE WHEN $platformData IS NULL THEN provider_data_json
                        ELSE json_set(provider_data_json, $platformKey, json($platformData)) END,
                    storefront_id=$storefront, format=$format, format_is_user_set=1
                WHERE id=$copy AND game_id=$game;
                """, ("$platform", platforms?.FirstOrDefault() ?? Clean(request.PlatformId)),
                ("$platformData", platformData), ("$platformKey", "$." + GameCopy.UserPlatformIdsKey),
                ("$storefront", RequireId(request.StorefrontId)),
                ("$format", request.Format?.ToString()), ("$copy", request.CopyId), ("$game", id)) == 0)
                return false;

            if (Execute(connection, tx, "UPDATE games SET status_id=$status, category=$category, sort_title=$sortTitle WHERE id=$id;",
                ("$status", RequireId(request.StatusId)), ("$category", Category(request.Category)), ("$sortTitle", Clean(request.SortTitle)), ("$id", id)) == 0)
                return false;
            SqliteNamedEntities.ReplaceGameTags(connection, tx, id, request.Tags ?? []);
            return true;
        });
    }

    public bool EditPersonal(Guid id, EditGamePersonal request)
    {
        if (request.Rating is < 0 or > 5) throw new ArgumentException("Rating must be between 0 and 5.");
        return Write((connection, tx) => Execute(connection, tx,
            "UPDATE games SET notes=$notes, rating=$rating WHERE id=$id;",
            ("$notes", Clean(request.Notes)), ("$rating", request.Rating), ("$id", id)) > 0);
    }

    public bool Categorize(CategorizeGames request)
    {
        if (request.GameIds is not { Count: > 0 }) throw new ArgumentException("Select at least one game.");
        return Write((connection, tx) =>
        {
            foreach (var id in request.GameIds.Distinct())
            {
                if (Execute(connection, tx, "UPDATE games SET category=$category WHERE id=$id;",
                    ("$category", Category(request.Category)), ("$id", id)) == 0)
                    return false;
            }
            return true;
        });
    }

    private T Write<T>(Func<SqliteConnection, SqliteTransaction, T> action)
    {
        using var connection = db.OpenConnection();
        using var tx = connection.BeginTransaction();
        var result = action(connection, tx);
        if (result is not false) tx.Commit();
        return result;
    }

    private static int Execute(SqliteConnection connection, SqliteTransaction tx, string sql,
        params (string Name, object? Value)[] parameters)
    {
        using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value is Guid id ? id.ToString() : value ?? DBNull.Value);
        return command.ExecuteNonQuery();
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static string Category(string? value) => Clean(value) ?? "Uncategorized";
    private static string RequireId(string? value) => Clean(value) ?? throw new ArgumentException("A catalog ID is required.");
}
