using Microsoft.Data.Sqlite;
using Nimbi.Api.Models;

namespace Nimbi.Api.Libraries.Sqlite;

internal static class SqliteGameWriter
{
    public static void UpsertGame(SqliteConnection connection, SqliteTransaction? tx, Game game)
    {
        using (var command = connection.CreateCommand())
        {
            command.Transaction = tx;
            command.CommandText = """
                INSERT INTO games(
                  id, title, release_date, cover_url, hero_url, status_id, notes, rating, category, metadata_json, sort_title)
                VALUES (
                  $id, $title, $releaseDate, $cover, $hero, $statusId, $notes, $rating, $category, $metadata, $sortTitle)
                ON CONFLICT(id) DO UPDATE SET
                  title = excluded.title,
                  release_date = excluded.release_date,
                  cover_url = excluded.cover_url,
                  hero_url = excluded.hero_url,
                  status_id = excluded.status_id,
                  notes = excluded.notes,
                  rating = excluded.rating,
                  category = excluded.category,
                  metadata_json = excluded.metadata_json;
                """;
            command.Parameters.AddWithValue("$id", game.Id.ToString());
            command.Parameters.AddWithValue("$title", game.Title);
            command.Parameters.AddWithValue("$sortTitle", (object?)game.SortTitle ?? DBNull.Value);
            command.Parameters.AddWithValue("$releaseDate", SqliteJson.FormatDate(game.ReleaseDate));
            command.Parameters.AddWithValue("$cover", (object?)game.Artwork.CoverUrl ?? DBNull.Value);
            command.Parameters.AddWithValue("$hero", (object?)game.Artwork.HeroUrl ?? DBNull.Value);
            command.Parameters.AddWithValue("$statusId", game.User.StatusId);
            command.Parameters.AddWithValue("$notes", (object?)game.User.Notes ?? DBNull.Value);
            command.Parameters.AddWithValue("$rating", (object?)game.User.Rating ?? DBNull.Value);
            command.Parameters.AddWithValue("$category", game.User.Category);
            command.Parameters.AddWithValue("$metadata", game.Metadata is null ? DBNull.Value :
                System.Text.Json.JsonSerializer.Serialize(game.Metadata, SqliteJson.Options));
            command.ExecuteNonQuery();
        }

        SqliteNamedEntities.ReplaceGameDevelopers(connection, tx, game.Id, game.Developers);
        SqliteNamedEntities.ReplaceGamePublishers(connection, tx, game.Id, game.Publishers);
        SqliteNamedEntities.ReplaceGameGenres(connection, tx, game.Id, game.Genres);
        SqliteNamedEntities.ReplaceGameTags(connection, tx, game.Id, game.User.Tags);

        foreach (var copy in game.Copies)
        {
            UpsertCopy(connection, tx, game.Id, copy);
        }
    }

    public static void UpsertCopy(SqliteConnection connection, SqliteTransaction? tx, Guid gameId, GameCopy copy)
    {
        using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = """
            INSERT INTO copies(
              id, game_id, source_id, external_id, platform_id, storefront_id, format,
              playtime_seconds, last_played, added_at, completion_percent,
              achievements_unlocked, achievements_total, provider_data_json)
            VALUES (
              $id, $gameId, $sourceId, $externalId, $platformId, $storefrontId, $format,
              $playtime, $lastPlayed, $addedAt, $completion, $unlocked, $total, $providerData)
            ON CONFLICT(id) DO UPDATE SET
              game_id = excluded.game_id,
              source_id = excluded.source_id,
              external_id = excluded.external_id,
              platform_id = excluded.platform_id,
              storefront_id = excluded.storefront_id,
              format = excluded.format,
              playtime_seconds = excluded.playtime_seconds,
              last_played = excluded.last_played,
              added_at = excluded.added_at,
              completion_percent = excluded.completion_percent,
              achievements_unlocked = excluded.achievements_unlocked,
              achievements_total = excluded.achievements_total,
              provider_data_json = excluded.provider_data_json;
            """;
        command.Parameters.AddWithValue("$id", copy.Id.ToString());
        command.Parameters.AddWithValue("$gameId", gameId.ToString());
        command.Parameters.AddWithValue("$sourceId", copy.SourceId);
        command.Parameters.AddWithValue("$externalId", (object?)copy.ExternalId ?? DBNull.Value);
        command.Parameters.AddWithValue("$platformId", copy.PlatformId);
        command.Parameters.AddWithValue("$storefrontId", copy.StorefrontId);
        command.Parameters.AddWithValue("$format", copy.Format is null ? DBNull.Value : copy.Format);
        command.Parameters.AddWithValue("$playtime", copy.PlaytimeSeconds);
        command.Parameters.AddWithValue("$lastPlayed", SqliteJson.FormatDateTime(copy.LastPlayed));
        command.Parameters.AddWithValue("$addedAt", copy.AddedAt.UtcDateTime.ToString("O"));
        command.Parameters.AddWithValue("$completion", (object?)copy.CompletionPercent ?? DBNull.Value);
        command.Parameters.AddWithValue("$unlocked", (object?)copy.AchievementsUnlocked ?? DBNull.Value);
        command.Parameters.AddWithValue("$total", (object?)copy.AchievementsTotal ?? DBNull.Value);
        command.Parameters.AddWithValue("$providerData", SqliteJson.SerializeProviderData(copy.ProviderData));
        command.ExecuteNonQuery();
    }

    public static void PatchImportedCopy(
        SqliteConnection connection,
        SqliteTransaction tx,
        Guid copyId,
        Sources.ImportedCopy imported,
        Artwork artwork,
        Guid gameId,
        bool updateArtworkGapsOnly)
    {
        using (var command = connection.CreateCommand())
        {
            command.Transaction = tx;
            command.CommandText = """
                UPDATE copies SET
                  playtime_seconds = COALESCE($playtime, playtime_seconds),
                  last_played = COALESCE($lastPlayed, last_played),
                  format = CASE WHEN format_is_user_set = 1 THEN format ELSE COALESCE(format, $format) END,
                  completion_percent = COALESCE($completion, completion_percent),
                  achievements_unlocked = COALESCE($unlocked, achievements_unlocked),
                  achievements_total = COALESCE($total, achievements_total),
                  provider_data_json = json_patch(provider_data_json, $providerData)
                WHERE id = $id;
                """;
            command.Parameters.AddWithValue("$id", copyId.ToString());
            command.Parameters.AddWithValue("$playtime", imported.HasPlaytime ? imported.PlaytimeSeconds : DBNull.Value);
            command.Parameters.AddWithValue("$lastPlayed", SqliteJson.FormatDateTime(imported.LastPlayed));
            command.Parameters.AddWithValue("$format", imported.Format is null ? DBNull.Value : imported.Format);
            command.Parameters.AddWithValue("$completion", (object?)imported.CompletionPercent ?? DBNull.Value);
            command.Parameters.AddWithValue("$unlocked", (object?)imported.AchievementsUnlocked ?? DBNull.Value);
            command.Parameters.AddWithValue("$total", (object?)imported.AchievementsTotal ?? DBNull.Value);
            command.Parameters.AddWithValue("$providerData", SqliteJson.SerializeProviderData(imported.ProviderData));
            command.ExecuteNonQuery();
        }

        if (!updateArtworkGapsOnly) return;

        using var art = connection.CreateCommand();
        art.Transaction = tx;
        art.CommandText = """
            UPDATE games SET
              cover_url = COALESCE(cover_url, $cover),
              hero_url = COALESCE(hero_url, $hero)
            WHERE id = $id;
            """;
        art.Parameters.AddWithValue("$id", gameId.ToString());
        art.Parameters.AddWithValue("$cover", (object?)artwork.CoverUrl ?? DBNull.Value);
        art.Parameters.AddWithValue("$hero", (object?)artwork.HeroUrl ?? DBNull.Value);
        art.ExecuteNonQuery();
    }
}
