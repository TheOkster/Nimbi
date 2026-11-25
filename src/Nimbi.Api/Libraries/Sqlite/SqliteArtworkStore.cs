namespace Nimbi.Api.Libraries.Sqlite;

internal sealed record ArtworkPreferences(string Cover, string Background);
internal sealed record UploadedArtwork(byte[] Bytes, string ContentType);

internal sealed class SqliteArtworkStore(NimbiDb db)
{
    public ArtworkPreferences GetPreferences()
    {
        using var connection = db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT cover, background FROM artwork_preferences WHERE id = 1;";
        using var reader = command.ExecuteReader();
        return reader.Read() ? new(reader.GetString(0), reader.GetString(1)) : new("steamgriddb", "steamgriddb");
    }

    public void SavePreferences(ArtworkPreferences preferences)
    {
        using var connection = db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO artwork_preferences (id, cover, background) VALUES (1, $cover, $background)
            ON CONFLICT(id) DO UPDATE SET cover = excluded.cover, background = excluded.background;
            """;
        command.Parameters.AddWithValue("$cover", preferences.Cover);
        command.Parameters.AddWithValue("$background", preferences.Background);
        command.ExecuteNonQuery();
    }

    public bool Save(Guid id, string slot, string? url, UploadedArtwork? image)
    {
        using var connection = db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO game_artwork (game_id, slot, url, image, content_type, revision)
            SELECT id, $slot, $url, $image, $type, $revision FROM games WHERE id = $id
            ON CONFLICT(game_id, slot) DO UPDATE SET
                url = excluded.url, image = excluded.image, content_type = excluded.content_type, revision = excluded.revision;
            """;
        command.Parameters.AddWithValue("$id", id.ToString());
        command.Parameters.AddWithValue("$slot", slot);
        command.Parameters.AddWithValue("$url", (object?)url ?? DBNull.Value);
        command.Parameters.AddWithValue("$image", (object?)image?.Bytes ?? DBNull.Value);
        command.Parameters.AddWithValue("$type", (object?)image?.ContentType ?? DBNull.Value);
        command.Parameters.AddWithValue("$revision", Guid.NewGuid().ToString("N"));
        return command.ExecuteNonQuery() > 0;
    }

    public void Delete(Guid id, string slot)
    {
        using var connection = db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM game_artwork WHERE game_id = $id AND slot = $slot;";
        command.Parameters.AddWithValue("$id", id.ToString());
        command.Parameters.AddWithValue("$slot", slot);
        command.ExecuteNonQuery();
    }

    public UploadedArtwork? GetImage(Guid id, string slot, string? revision)
    {
        using var connection = db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT image, content_type FROM game_artwork
            WHERE game_id = $id AND slot = $slot AND revision = $revision AND image IS NOT NULL;
            """;
        command.Parameters.AddWithValue("$id", id.ToString());
        command.Parameters.AddWithValue("$slot", slot);
        command.Parameters.AddWithValue("$revision", revision ?? "");
        using var reader = command.ExecuteReader();
        return reader.Read() ? new(reader.GetFieldValue<byte[]>(0), reader.GetString(1)) : null;
    }
}
