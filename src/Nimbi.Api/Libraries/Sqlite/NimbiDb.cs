using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Nimbi.Api.Libraries.Sqlite;

public sealed class NimbiDb(NimbiDataPaths paths, ILogger<NimbiDb> log)
{
    public const int SchemaVersion = SqliteMigrations.CurrentVersion;

    private readonly object _initGate = new();
    private volatile bool _initialized;

    public string DatabasePath =>
        Path.Combine(paths.DataDirectory, "nimbi.db");

    public SqliteConnection OpenConnection()
    {
        EnsureInitialized();
        return Connect();
    }

    private SqliteConnection Connect()
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            DefaultTimeout = 5
        }.ToString());
        try
        {
            connection.Open();
            using var pragma = connection.CreateCommand();
            pragma.CommandText = """
                PRAGMA foreign_keys = ON;
                PRAGMA busy_timeout = 5000;
                """;
            pragma.ExecuteNonQuery();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    public void EnsureInitialized()
    {
        if (_initialized) return;
        lock (_initGate)
        {
            if (_initialized) return;
            Directory.CreateDirectory(Path.GetDirectoryName(DatabasePath)!);
            using var connection = Connect();
            SqliteMigrations.Apply(connection);
            using (var journal = connection.CreateCommand())
            {
                journal.CommandText = "PRAGMA journal_mode = WAL;";
                journal.ExecuteNonQuery();
            }

            SeedBuiltInCatalogs(connection);
            _initialized = true;
            log.LogInformation("SQLite library ready at {Path}", DatabasePath);
        }
    }

    private void SeedBuiltInCatalogs(SqliteConnection connection)
    {
        var defaultsPath = paths.CatalogDefaultsPath;
        if (!File.Exists(defaultsPath)) return;

        var snapshot = JsonSerializer.Deserialize<CatalogSnapshot>(
            File.ReadAllText(defaultsPath),
            SqliteJson.Options) ?? CatalogSnapshot.Empty;

        // Reconcile defaults by ID. A user-owned row wins if a later release introduces its ID.
        using var tx = connection.BeginTransaction();
        InsertCatalogPlatforms(connection, tx, snapshot.Platforms ?? []);
        InsertCatalogItems(connection, tx, "source", snapshot.Sources ?? []);
        InsertCatalogItems(connection, tx, "storefront", snapshot.Storefronts ?? []);
        foreach (var status in snapshot.Statuses ?? [])
        {
            using var command = connection.CreateCommand();
            command.Transaction = tx;
            command.CommandText = """
                INSERT INTO completion_statuses(id, label, accent, sort_order, built_in)
                VALUES ($id, $label, $accent, $sort, 1)
                ON CONFLICT(id) DO UPDATE SET
                    label = excluded.label, accent = excluded.accent, sort_order = excluded.sort_order
                WHERE completion_statuses.built_in = 1;
                """;
            command.Parameters.AddWithValue("$id", status.Id);
            command.Parameters.AddWithValue("$label", status.Label);
            command.Parameters.AddWithValue("$accent", status.Accent);
            command.Parameters.AddWithValue("$sort", status.SortOrder);
            command.ExecuteNonQuery();
        }

        tx.Commit();
    }

    private static void InsertCatalogItems(
        SqliteConnection connection,
        SqliteTransaction tx,
        string kind,
        IReadOnlyList<Models.CatalogItem> items)
    {
        foreach (var item in items)
        {
            using var command = connection.CreateCommand();
            command.Transaction = tx;
            command.CommandText = """
                INSERT INTO catalog_items(kind, id, label, short_label, icon_url, sort_order, built_in)
                VALUES ($kind, $id, $label, $short, $icon, $sort, 1)
                ON CONFLICT(kind, id) DO UPDATE SET
                    label = excluded.label, short_label = excluded.short_label,
                    icon_url = excluded.icon_url, sort_order = excluded.sort_order
                WHERE catalog_items.built_in = 1;
                """;
            command.Parameters.AddWithValue("$kind", kind);
            command.Parameters.AddWithValue("$id", item.Id);
            command.Parameters.AddWithValue("$label", item.Label);
            command.Parameters.AddWithValue("$short", item.ShortLabel);
            command.Parameters.AddWithValue("$icon", (object?)item.IconUrl ?? DBNull.Value);
            command.Parameters.AddWithValue("$sort", item.SortOrder);
            command.ExecuteNonQuery();
        }
    }

    private static void InsertCatalogPlatforms(
        SqliteConnection connection,
        SqliteTransaction tx,
        IReadOnlyList<Models.PlatformCatalogItem> items)
    {
        foreach (var item in items)
        {
            using var command = connection.CreateCommand();
            command.Transaction = tx;
            command.CommandText = """
                INSERT INTO catalog_items(kind, id, label, short_label, icon_url, sort_order, built_in)
                VALUES ('platform', $id, $label, $short, $icon, 0, 1)
                ON CONFLICT(kind, id) DO UPDATE SET
                    label = excluded.label, short_label = excluded.short_label,
                    icon_url = excluded.icon_url, sort_order = 0
                WHERE catalog_items.built_in = 1;
                """;
            command.Parameters.AddWithValue("$id", item.Id);
            command.Parameters.AddWithValue("$label", item.Label);
            command.Parameters.AddWithValue("$short", item.ShortLabel);
            command.Parameters.AddWithValue("$icon", (object?)item.IconUrl ?? DBNull.Value);
            command.ExecuteNonQuery();
        }
    }
}
