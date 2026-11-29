using Microsoft.Data.Sqlite;
using Nimbi.Api.Models;
using Nimbi.Api.Sources;

namespace Nimbi.Api.Libraries.Sqlite;

public sealed partial class SqliteGameRepository(NimbiDb db) : IGameRepository
{
    public Task<IReadOnlyList<Game>> ListAsync(CancellationToken cancellationToken)
    {
        using var connection = db.OpenConnection();
        return Task.FromResult<IReadOnlyList<Game>>(LoadGames(connection, gameId: null));
    }

    public Task<Game?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        using var connection = db.OpenConnection();
        var games = LoadGames(connection, id);
        return Task.FromResult(games.FirstOrDefault());
    }

    public Task<LibraryImportResult> MergeImportedAsync(
        string sourceId,
        IReadOnlyList<ImportedTitle> titles,
        CancellationToken cancellationToken)
    {
        using var connection = db.OpenConnection();
        using var tx = connection.BeginTransaction();
        var result = MergeImported(connection, tx, sourceId, titles, cancellationToken);
        tx.Commit();
        return Task.FromResult(result);
    }

    private static LibraryImportResult MergeImported(SqliteConnection connection, SqliteTransaction tx,
        string sourceId, IEnumerable<ImportedTitle> titles, CancellationToken cancellationToken)
    {
        var added = 0;
        var updated = 0;

        foreach (var title in titles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var existing = FindBySourceExternal(connection, tx, sourceId, title.Copy.ExternalId);
            if (existing is null)
            {
                var created = ToGame(sourceId, title);
                SqliteGameWriter.UpsertGame(connection, tx, created);
                added += 1;
                continue;
            }

            SqliteGameWriter.PatchImportedCopy(
                connection,
                tx,
                existing.Value.CopyId,
                title.Copy,
                title.Artwork,
                existing.Value.GameId,
                updateArtworkGapsOnly: true);
            updated += 1;
        }

        return new LibraryImportResult(added, updated, added + updated);
    }

    private static (Guid GameId, Guid CopyId)? FindBySourceExternal(
        SqliteConnection connection,
        SqliteTransaction tx,
        string sourceId,
        string externalId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = """
            SELECT game_id, id
            FROM copies
            WHERE source_id = $sourceId AND external_id = $externalId
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("$sourceId", sourceId);
        command.Parameters.AddWithValue("$externalId", externalId);
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;
        return (Guid.Parse(reader.GetString(0)), Guid.Parse(reader.GetString(1)));
    }

    private static List<Game> LoadGames(SqliteConnection connection, Guid? gameId, SqliteTransaction? tx = null)
    {
        var games = new Dictionary<Guid, GameBuilder>();

        using (var command = connection.CreateCommand())
        {
            command.Transaction = tx;
            const string select = """
                SELECT g.id, g.title, g.release_date, g.cover_url, g.hero_url, g.status_id, g.notes, g.rating,
                       g.category, g.metadata_json,
                       COALESCE(cover.url, '/api/games/' || g.id || '/artwork/cover/image?v=' || cover.revision),
                       COALESCE(background.url, '/api/games/' || g.id || '/artwork/background/image?v=' || background.revision), g.sort_title
                FROM games g
                LEFT JOIN game_artwork cover ON cover.game_id = g.id AND cover.slot = 'cover'
                LEFT JOIN game_artwork background ON background.game_id = g.id AND background.slot = 'background'
                """;
            command.CommandText = gameId is null ? select : select + " WHERE g.id = $id;";
            if (gameId is not null)
            {
                command.Parameters.AddWithValue("$id", gameId.Value.ToString());
            }

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var id = Guid.Parse(reader.GetString(0));
                games[id] = new GameBuilder
                {
                    Id = id,
                    Title = reader.GetString(1),
                    SortTitle = reader.IsDBNull(12) ? null : reader.GetString(12),
                    ReleaseDate = SqliteJson.ParseDate(reader.IsDBNull(2) ? null : reader.GetString(2)),
                    Artwork = new Artwork(
                        reader.IsDBNull(3) ? null : reader.GetString(3),
                        reader.IsDBNull(4) ? null : reader.GetString(4)),
                    SelectedArtwork = new Artwork(
                        reader.IsDBNull(10) ? null : reader.GetString(10),
                        reader.IsDBNull(11) ? null : reader.GetString(11)),
                    StatusId = reader.GetString(5),
                    Notes = reader.IsDBNull(6) ? null : reader.GetString(6),
                    Rating = reader.IsDBNull(7) ? null : reader.GetInt32(7),
                    Category = reader.GetString(8),
                    Metadata = reader.IsDBNull(9) ? null : System.Text.Json.JsonSerializer.Deserialize<GameMetadata>(reader.GetString(9), SqliteJson.Options)
                };
            }
        }

        if (games.Count == 0) return [];

        LoadCompanyNames(connection, gameId, "game_developers", (builder, names) => builder.Developers = names, games, tx);
        LoadCompanyNames(connection, gameId, "game_publishers", (builder, names) => builder.Publishers = names, games, tx);
        LoadNamedLinks(connection, gameId, """
            SELECT gg.game_id, g.name
            FROM game_genres gg
            INNER JOIN genres g ON g.id = gg.genre_id
            """, "WHERE gg.game_id = $gameId", "ORDER BY gg.sort_order, g.name COLLATE NOCASE",
            (builder, names) => builder.Genres = names, games, tx);
        LoadNamedLinks(connection, gameId, """
            SELECT gt.game_id, t.name
            FROM game_tags gt
            INNER JOIN tags t ON t.id = gt.tag_id
            """, "WHERE gt.game_id = $gameId", "ORDER BY gt.sort_order, t.name COLLATE NOCASE",
            (builder, names) => builder.Tags = names, games, tx);

        using (var command = connection.CreateCommand())
        {
            command.Transaction = tx;
            if (gameId is null)
            {
                command.CommandText = """
                    SELECT id, game_id, source_id, external_id, platform_id, storefront_id, format,
                           playtime_seconds, last_played, added_at, completion_percent,
                           achievements_unlocked, achievements_total, provider_data_json
                    FROM copies;
                    """;
            }
            else
            {
                command.CommandText = """
                    SELECT id, game_id, source_id, external_id, platform_id, storefront_id, format,
                           playtime_seconds, last_played, added_at, completion_percent,
                           achievements_unlocked, achievements_total, provider_data_json
                    FROM copies
                    WHERE game_id = $gameId;
                    """;
                command.Parameters.AddWithValue("$gameId", gameId.Value.ToString());
            }

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var parentId = Guid.Parse(reader.GetString(1));
                if (!games.TryGetValue(parentId, out var builder)) continue;

                builder.Copies.Add(new GameCopy
                {
                    Id = Guid.Parse(reader.GetString(0)),
                    SourceId = reader.GetString(2),
                    ExternalId = reader.IsDBNull(3) ? null : reader.GetString(3),
                    PlatformId = reader.GetString(4),
                    StorefrontId = reader.GetString(5),
                    Format = ParseFormat(reader.IsDBNull(6) ? null : reader.GetString(6)),
                    PlaytimeSeconds = reader.GetInt64(7),
                    LastPlayed = SqliteJson.ParseDateTime(reader.IsDBNull(8) ? null : reader.GetString(8)),
                    AddedAt = DateTimeOffset.Parse(reader.GetString(9)),
                    CompletionPercent = reader.IsDBNull(10) ? null : reader.GetInt32(10),
                    AchievementsUnlocked = reader.IsDBNull(11) ? null : reader.GetInt32(11),
                    AchievementsTotal = reader.IsDBNull(12) ? null : reader.GetInt32(12),
                    ProviderData = SqliteJson.ParseProviderData(reader.IsDBNull(13) ? null : reader.GetString(13))
                });
            }
        }

        return games.Values.Select(builder => builder.ToGame()).ToList();
    }

    private static void LoadCompanyNames(
        SqliteConnection connection,
        Guid? gameId,
        string linkTable,
        Action<GameBuilder, List<string>> assign,
        Dictionary<Guid, GameBuilder> games,
        SqliteTransaction? tx)
    {
        LoadNamedLinks(
            connection,
            gameId,
            $"""
            SELECT link.game_id, c.name
            FROM {linkTable} link
            INNER JOIN companies c ON c.id = link.company_id
            """,
            "WHERE link.game_id = $gameId",
            "ORDER BY link.sort_order, c.name COLLATE NOCASE",
            assign,
            games,
            tx);
    }

    private static void LoadNamedLinks(
        SqliteConnection connection,
        Guid? gameId,
        string selectJoin,
        string whereSingle,
        string orderBy,
        Action<GameBuilder, List<string>> assign,
        Dictionary<Guid, GameBuilder> games,
        SqliteTransaction? tx)
    {
        var grouped = games.Keys.ToDictionary(id => id, _ => new List<string>());

        using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = gameId is null
            ? $"{selectJoin} {orderBy};"
            : $"{selectJoin} {whereSingle} {orderBy};";
        if (gameId is not null)
        {
            command.Parameters.AddWithValue("$gameId", gameId.Value.ToString());
        }

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var id = Guid.Parse(reader.GetString(0));
            if (!grouped.TryGetValue(id, out var list)) continue;
            list.Add(reader.GetString(1));
        }

        foreach (var (id, names) in grouped)
        {
            assign(games[id], names);
        }
    }

    private static string? ParseFormat(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static Game ToGame(string sourceId, ImportedTitle title)
    {
        return new Game
        {
            Id = Guid.NewGuid(),
            Title = title.Title,
            Developers = title.Developers,
            Publishers = title.Publishers,
            Genres = title.Genres,
            ReleaseDate = title.ReleaseDate,
            Artwork = title.Artwork,
            User = new UserLibraryState("backlog", null, null, []),
            Copies =
            [
                new GameCopy
                {
                    Id = Guid.NewGuid(),
                    SourceId = sourceId,
                    ExternalId = title.Copy.ExternalId,
                    PlatformId = title.Copy.PlatformId,
                    StorefrontId = title.Copy.StorefrontId,
                    Format = title.Copy.Format,
                    PlaytimeSeconds = title.Copy.PlaytimeSeconds,
                    LastPlayed = title.Copy.LastPlayed,
                    AddedAt = title.Copy.AddedAt,
                    CompletionPercent = title.Copy.CompletionPercent,
                    AchievementsUnlocked = title.Copy.AchievementsUnlocked,
                    AchievementsTotal = title.Copy.AchievementsTotal,
                    ProviderData = title.Copy.ProviderData ?? new Dictionary<string, System.Text.Json.JsonElement>(StringComparer.Ordinal)
                }
            ]
        };
    }

    private sealed class GameBuilder
    {
        public required Guid Id { get; init; }
        public required string Title { get; init; }
        public string? SortTitle { get; init; }
        public List<string> Developers { get; set; } = [];
        public List<string> Publishers { get; set; } = [];
        public List<string> Genres { get; set; } = [];
        public List<string> Tags { get; set; } = [];
        public DateOnly? ReleaseDate { get; init; }
        public required Artwork Artwork { get; init; }
        public required Artwork SelectedArtwork { get; init; }
        public required string StatusId { get; init; }
        public string? Notes { get; init; }
        public int? Rating { get; init; }
        public required string Category { get; init; }
        public GameMetadata? Metadata { get; init; }
        public List<GameCopy> Copies { get; } = [];

        public Game ToGame() => new()
        {
            Id = Id,
            Title = Title,
            SortTitle = SortTitle,
            Developers = Developers,
            Publishers = Publishers,
            Genres = Genres,
            ReleaseDate = ReleaseDate,
            Artwork = Artwork,
            SelectedArtwork = SelectedArtwork,
            User = new UserLibraryState(StatusId, Notes, Rating, Tags, Category),
            Metadata = Metadata,
            Copies = Copies
        };
    }
}
