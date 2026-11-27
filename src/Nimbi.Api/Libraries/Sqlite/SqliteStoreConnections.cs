namespace Nimbi.Api.Libraries.Sqlite;

public sealed record StoreConnectionStatus(bool Connected, string? DisplayName, DateTimeOffset? LastSyncedAt,
    int? ImportedGameCount);

internal sealed class SqliteStoreConnections(NimbiDb db)
{
    public StoreConnectionStatus Read(string provider)
    {
        using var connection = db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT display_name, last_synced_at, imported_count FROM store_connections WHERE provider = $provider;";
        command.Parameters.AddWithValue("$provider", provider);
        using var rows = command.ExecuteReader();
        return rows.Read()
            ? new(true, rows.IsDBNull(0) ? null : rows.GetString(0),
                rows.IsDBNull(1) ? null : SqliteJson.ParseDateTime(rows.GetString(1)),
                rows.IsDBNull(2) ? null : rows.GetInt32(2))
            : new(false, null, null, null);
    }

    public void Save(string provider, StoreConnectionStatus status)
    {
        using var connection = db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO store_connections (provider, display_name, last_synced_at, imported_count)
            VALUES ($provider, $name, $synced, $count)
            ON CONFLICT(provider) DO UPDATE SET display_name = excluded.display_name,
                last_synced_at = excluded.last_synced_at, imported_count = excluded.imported_count;
            """;
        command.Parameters.AddWithValue("$provider", provider);
        command.Parameters.AddWithValue("$name", (object?)status.DisplayName ?? DBNull.Value);
        command.Parameters.AddWithValue("$synced", (object?)SqliteJson.FormatDateTime(status.LastSyncedAt) ?? DBNull.Value);
        command.Parameters.AddWithValue("$count", (object?)status.ImportedGameCount ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    public void Delete(string provider)
    {
        using var connection = db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM store_connections WHERE provider = $provider;";
        command.Parameters.AddWithValue("$provider", provider);
        command.ExecuteNonQuery();
    }
}
