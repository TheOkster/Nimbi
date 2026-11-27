using System.Text.Json;
using Microsoft.Data.Sqlite;
using Nimbi.Api.Models;

namespace Nimbi.Api.Libraries.Sqlite;

public sealed partial class SqliteGameRepository
{
    public void ImportLegacyLibrary(string dataDirectory)
    {
        var path = Path.Combine(dataDirectory, "local-library.json");
        if (!File.Exists(path)) return;

        Write((connection, tx) =>
        {
            if (Execute(connection, tx, "INSERT OR IGNORE INTO library_migrations(id) VALUES ('local-library-json');") == 0)
                return true;

            // Keep the source file as a backup. The marker and records commit together.
            using var stream = File.OpenRead(path);
            LegacyGame[] records;
            try
            {
                records = JsonSerializer.Deserialize<LegacyGame[]>(stream, SqliteJson.Options)
                    ?? throw new JsonException("Expected a JSON array.");
            }
            catch (JsonException error)
            {
                throw new InvalidDataException($"Cannot migrate the legacy library at {path}. The original file is intact.", error);
            }
            var games = LoadGames(connection, null, tx).ToDictionary(game => game.Id);
            foreach (var record in records)
            {
                if (record is null) continue;
                ImportLegacyGame(connection, tx, games, record);
            }
            return true;
        });
    }

    private static void ImportLegacyGame(SqliteConnection connection, SqliteTransaction tx,
        Dictionary<Guid, Game> games, LegacyGame record)
    {
        var source = Clean(record.Source) ?? "manual";
        var externalId = source.Equals("manual", StringComparison.OrdinalIgnoreCase) ? null
            : record.ProviderIds?.FirstOrDefault(item => string.Equals(item.ProviderId, source, StringComparison.OrdinalIgnoreCase))?.ExternalId
                ?? Clean(record.ExternalId) ?? (record.Appid > 0 ? record.Appid.ToString() : null);
        var parsedId = Guid.TryParse(record.Id, out var id) ? id : Guid.Empty;
        var match = externalId is null ? null : FindBySourceExternal(connection, tx, source, externalId);
        if (parsedId == Guid.Empty && Guid.TryParse(record.ExternalId, out var legacyId))
        {
            if (source == "manual" || (games.TryGetValue(legacyId, out var oldGame)
                && oldGame.Copies.Any(copy => copy.SourceId == source && copy.ExternalId is null)))
            {
                parsedId = legacyId;
                externalId = null;
            }
        }
        var gameId = games.ContainsKey(parsedId) ? parsedId : match?.GameId
            ?? (parsedId == Guid.Empty ? Guid.NewGuid() : parsedId);
        games.TryGetValue(gameId, out var existing);
        var copy = existing?.Copies.FirstOrDefault(item => item.Id == match?.CopyId)
            ?? existing?.Copies.FirstOrDefault(item => item.SourceId.Equals(source, StringComparison.OrdinalIgnoreCase))
            ?? existing?.PrimaryCopy;

        var statusId = Clean(record.StatusId) ?? Clean(record.Status)?.ToLowerInvariant() ?? existing?.User.StatusId ?? "backlog";
        if (record.StatusId is null && statusId == "backlog" && existing is not null
            && existing.User.StatusId is not ("backlog" or "playing" or "completed"))
            statusId = existing.User.StatusId;
        EnsureLegacyStatus(connection, tx, statusId);
        var user = new UserLibraryState(statusId, Clean(record.Notes) ?? existing?.User.Notes,
            record.Rating is > 0 and <= 5 ? record.Rating : existing?.User.Rating,
            record.Tags is { Length: > 0 } ? record.Tags : existing?.User.Tags ?? [],
            Category(record.Category ?? existing?.User.Category));
        var metadata = existing?.Metadata ?? new GameMetadata(record.Description, record.IgdbId, record.IgdbRating,
            record.IgdbMetadataComplete, record.Artworks, record.Screenshots,
            record.PlaytimeTwoWeeks is { } recentMinutes ? MinutesToSeconds(recentMinutes) : null);
        var platformId = EnsureLegacyItem(connection, tx, "platform",
            Clean(record.PlatformId) ?? (Clean(record.Platform) is null ? copy?.PlatformId : null), record.Platform);
        var storefrontId = EnsureLegacyItem(connection, tx, "storefront",
            Clean(record.StorefrontId) ?? copy?.StorefrontId ?? "unknown-storefront", null);
        var format = ParseFormat(record.Format) ?? copy?.Format;
        var artwork = new Artwork(Clean(record.Cover) ?? existing?.Artwork.CoverUrl, Clean(record.Hero) ?? existing?.Artwork.HeroUrl);
        if (existing is null)
        {
            var sourceId = EnsureLegacyItem(connection, tx, "source", source, null);
            copy = new GameCopy
            {
                Id = Guid.NewGuid(), SourceId = sourceId, ExternalId = externalId, PlatformId = platformId,
                StorefrontId = storefrontId, Format = format, AddedAt = record.AddedAt ?? DateTimeOffset.UtcNow,
                PlaytimeSeconds = MinutesToSeconds(record.PlaytimeForever ?? 0)
            };
            var created = new Game
            {
                Id = gameId, Title = Clean(record.Name) ?? "Untitled game", Artwork = artwork, User = user,
                Metadata = metadata, Copies = [copy], Developers = SingleLabel(record.Developer),
                Publishers = SingleLabel(record.Publisher), Genres = SingleLabel(record.Genre),
                ReleaseDate = DateOnly.TryParse(record.ReleaseDate, out var releaseDate) ? releaseDate : null
            };
            SqliteGameWriter.UpsertGame(connection, tx, created);
            games.Add(gameId, created);
        }
        else
        {
            Execute(connection, tx, """
                UPDATE games SET status_id=$status, notes=$notes, rating=$rating, category=$category,
                    metadata_json=$metadata, cover_url=$cover, hero_url=$hero,
                    release_date=COALESCE(release_date,$release)
                WHERE id=$id;
                """, ("$status", user.StatusId), ("$notes", user.Notes), ("$rating", user.Rating),
                ("$category", user.Category), ("$metadata", JsonSerializer.Serialize(metadata, SqliteJson.Options)),
                ("$cover", artwork.CoverUrl), ("$hero", artwork.HeroUrl), ("$id", gameId),
                ("$release", DateOnly.TryParse(record.ReleaseDate, out var releaseDate) ? releaseDate.ToString("yyyy-MM-dd") : null));
            SqliteNamedEntities.ReplaceGameTags(connection, tx, gameId, user.Tags);
            if (existing.Developers.Count == 0) SqliteNamedEntities.ReplaceGameDevelopers(connection, tx, gameId, SingleLabel(record.Developer));
            if (existing.Publishers.Count == 0) SqliteNamedEntities.ReplaceGamePublishers(connection, tx, gameId, SingleLabel(record.Publisher));
            if (existing.Genres.Count == 0) SqliteNamedEntities.ReplaceGameGenres(connection, tx, gameId, SingleLabel(record.Genre));
            if (copy is not null)
                Execute(connection, tx, "UPDATE copies SET platform_id=$platform, storefront_id=$storefront, format=$format WHERE id=$id;",
                    ("$platform", platformId), ("$storefront", storefrontId), ("$format", format?.ToString()), ("$id", copy.Id));
        }

        foreach (var reference in record.ProviderIds ?? [])
        {
            var provider = Clean(reference.ProviderId);
            var providerExternalId = Clean(reference.ExternalId);
            if (provider is null || providerExternalId is null || provider.Equals("manual", StringComparison.OrdinalIgnoreCase)
                || FindBySourceExternal(connection, tx, provider, providerExternalId) is not null) continue;
            SqliteGameWriter.UpsertCopy(connection, tx, gameId, new GameCopy
            {
                Id = Guid.NewGuid(), SourceId = EnsureLegacyItem(connection, tx, "source", provider, null),
                ExternalId = providerExternalId, PlatformId = platformId, StorefrontId = storefrontId,
                Format = format, AddedAt = record.AddedAt ?? DateTimeOffset.UtcNow
            });
        }

        if (copy is null || record.Achievements is not { Length: > 0 }) return;
        foreach (var achievement in record.Achievements)
        {
            if (Clean(achievement.Id) is not { } achievementId) continue;
            var unlockedAt = achievement.UnlockTime is > 0 and <= 253402300799
                ? DateTimeOffset.FromUnixTimeSeconds(achievement.UnlockTime).ToString("O") : null;
            Execute(connection, tx, """
                INSERT INTO achievements(copy_id,id,name,description,unlocked,percent_complete,unlocked_at,hidden)
                VALUES ($copy,$id,$name,$description,$unlocked,$percent,$at,$hidden)
                ON CONFLICT(copy_id,id) DO NOTHING;
                """, ("$copy", copy.Id), ("$id", achievementId), ("$name", achievement.Name ?? achievementId),
                ("$description", achievement.Description ?? ""), ("$unlocked", achievement.Unlocked),
                ("$percent", achievement.Unlocked ? 100 : 0), ("$at", unlockedAt), ("$hidden", achievement.Hidden));
        }
        Execute(connection, tx, """
            UPDATE copies SET
              achievements_total=COALESCE(achievements_total,(SELECT COUNT(*) FROM achievements WHERE copy_id=$id)),
              achievements_unlocked=COALESCE(achievements_unlocked,(SELECT COUNT(*) FROM achievements WHERE copy_id=$id AND unlocked=1))
            WHERE id=$id;
            """, ("$id", copy.Id));
    }

    private static long MinutesToSeconds(long minutes) => Math.Clamp(minutes, 0, long.MaxValue / 60) * 60;

    private static string[] SingleLabel(string? label) => Clean(label) is { } value ? [value] : [];

    private static void EnsureLegacyStatus(SqliteConnection connection, SqliteTransaction tx, string id) =>
        Execute(connection, tx, """
            INSERT OR IGNORE INTO completion_statuses(id,label,accent,sort_order,built_in)
            VALUES ($id,$id,$accent, (SELECT COALESCE(MAX(sort_order),-1)+1 FROM completion_statuses),0);
            """, ("$id", id), ("$accent", CompletionStatus.DefaultAccent));

    private static string EnsureLegacyItem(SqliteConnection connection, SqliteTransaction tx,
        string kind, string? id, string? label)
    {
        using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = """
            SELECT id FROM catalog_items WHERE kind=$kind AND (id=$id OR ($id IS NULL AND label=$label COLLATE NOCASE))
            ORDER BY sort_order LIMIT 1;
            """;
        command.Parameters.AddWithValue("$kind", kind);
        command.Parameters.AddWithValue("$id", (object?)id ?? DBNull.Value);
        command.Parameters.AddWithValue("$label", (object?)label ?? DBNull.Value);
        if (command.ExecuteScalar() is string existing) return existing;
        label = Clean(label) ?? id ?? "Unknown";
        id ??= $"legacy-{Guid.NewGuid():N}";
        Execute(connection, tx, """
            INSERT INTO catalog_items(kind,id,label,short_label,sort_order,built_in)
            VALUES ($kind,$id,$label,$label,
                CASE WHEN $kind = 'platform' THEN 0
                     ELSE (SELECT COALESCE(MAX(sort_order),-1)+1 FROM catalog_items WHERE kind=$kind)
                END,
                0);
            """, ("$kind", kind), ("$id", id), ("$label", label));
        return id;
    }

    private sealed record LegacyGame(
        string? Id, long Appid, string? ExternalId, LegacyProvider[]? ProviderIds, string? Source, string? Name,
        string? Platform, string? PlatformId, string? StorefrontId, string? Format, string? Status, string? StatusId,
        string? Category, string? Notes, int? Rating, string[]? Tags, string? Cover, string? Hero,
        DateTimeOffset? AddedAt, long? PlaytimeForever, long? PlaytimeTwoWeeks, string? ReleaseDate,
        string? Developer, string? Publisher, string? Genre, string? Description, int? IgdbId, double? IgdbRating,
        bool? IgdbMetadataComplete, string[]? Artworks, string[]? Screenshots, LegacyAchievement[]? Achievements);

    private sealed record LegacyProvider(string? ProviderId, string? ExternalId);
    private sealed record LegacyAchievement(string? Id, string? Name, string? Description, bool Unlocked, bool Hidden, long UnlockTime);
}
