using Microsoft.Data.Sqlite;
using Nimbi.Api.Sources.Steam;

namespace Nimbi.Api.Libraries.Sqlite;

internal static class SqliteSteamWriter
{
    public static void Save(SqliteConnection connection, SqliteTransaction? tx, SteamConnectionDocument document)
    {
        using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = """
            INSERT INTO steam_connection(
              owner_id, steam_id64, persona_name, avatar_url, connected_at,
              last_synced_at, imported_game_count, library_private)
            VALUES (
              $ownerId, $steamId, $persona, $avatar, $connectedAt,
              $lastSynced, $imported, $private)
            ON CONFLICT(owner_id) DO UPDATE SET
              steam_id64 = excluded.steam_id64,
              persona_name = excluded.persona_name,
              avatar_url = excluded.avatar_url,
              connected_at = excluded.connected_at,
              last_synced_at = excluded.last_synced_at,
              imported_game_count = excluded.imported_game_count,
              library_private = excluded.library_private;
            """;

        var steam = document.Steam;
        command.Parameters.AddWithValue("$ownerId", document.OwnerId);
        command.Parameters.AddWithValue("$steamId", (object?)steam?.SteamId64 ?? DBNull.Value);
        command.Parameters.AddWithValue("$persona", (object?)steam?.PersonaName ?? DBNull.Value);
        command.Parameters.AddWithValue("$avatar", (object?)steam?.AvatarUrl ?? DBNull.Value);
        command.Parameters.AddWithValue("$connectedAt", SqliteJson.FormatDateTime(steam?.ConnectedAt));
        command.Parameters.AddWithValue("$lastSynced", SqliteJson.FormatDateTime(steam?.LastSyncedAt));
        command.Parameters.AddWithValue("$imported", steam?.ImportedGameCount ?? 0);
        command.Parameters.AddWithValue("$private", steam?.LibraryPrivate == true ? 1 : 0);
        command.ExecuteNonQuery();
    }
}

public sealed class SqliteSteamConnectionStore(NimbiDb db) : ISteamConnectionStore
{
    public Task<SteamConnectionDocument> LoadAsync(CancellationToken cancellationToken)
    {
        using var connection = db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT owner_id, steam_id64, persona_name, avatar_url, connected_at,
                   last_synced_at, imported_game_count, library_private
            FROM steam_connection
            LIMIT 1;
            """;

        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return Task.FromResult(new SteamConnectionDocument());
        }

        var ownerId = reader.GetString(0);
        if (reader.IsDBNull(1))
        {
            return Task.FromResult(new SteamConnectionDocument { OwnerId = ownerId });
        }

        var steam = new SteamConnection(
            reader.GetString(1),
            reader.IsDBNull(2) ? reader.GetString(1) : reader.GetString(2),
            reader.IsDBNull(3) ? null : reader.GetString(3),
            SqliteJson.ParseDateTime(reader.IsDBNull(4) ? null : reader.GetString(4)) ?? DateTimeOffset.UtcNow,
            SqliteJson.ParseDateTime(reader.IsDBNull(5) ? null : reader.GetString(5)),
            reader.GetInt32(6),
            reader.GetInt32(7) != 0);

        return Task.FromResult(new SteamConnectionDocument
        {
            OwnerId = ownerId,
            Steam = steam
        });
    }

    public Task SaveAsync(SteamConnectionDocument document, CancellationToken cancellationToken)
    {
        using var connection = db.OpenConnection();
        SqliteSteamWriter.Save(connection, null, document);
        return Task.CompletedTask;
    }
}
