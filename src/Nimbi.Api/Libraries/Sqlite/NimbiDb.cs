using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Nimbi.Api.Libraries.Sqlite;

public sealed class NimbiDb(IWebHostEnvironment environment, ILogger<NimbiDb> log)
{
    public const int SchemaVersion = 3;

    private readonly object _initGate = new();
    private bool _initialized;

    public string DatabasePath =>
        Path.Combine(environment.ContentRootPath, "Data", "nimbi.db");

    public SqliteConnection OpenConnection()
    {
        EnsureInitialized();
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        }.ToString());
        connection.Open();
        using (var pragma = connection.CreateCommand())
        {
            pragma.CommandText = """
                PRAGMA foreign_keys = ON;
                PRAGMA journal_mode = WAL;
                PRAGMA busy_timeout = 5000;
                """;
            pragma.ExecuteNonQuery();
        }

        return connection;
    }

    public void EnsureInitialized()
    {
        if (_initialized) return;
        lock (_initGate)
        {
            if (_initialized) return;
            Directory.CreateDirectory(Path.GetDirectoryName(DatabasePath)!);
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = DatabasePath,
                Mode = SqliteOpenMode.ReadWriteCreate
            }.ToString());
            connection.Open();
            using (var pragma = connection.CreateCommand())
            {
                pragma.CommandText = "PRAGMA foreign_keys = ON;";
                pragma.ExecuteNonQuery();
            }

            ApplySchema(connection);
            SeedBuiltInCatalogs(connection);
            _initialized = true;
            log.LogInformation("SQLite library ready at {Path}", DatabasePath);
        }
    }

    private static void ApplySchema(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS schema_info (
              version INTEGER NOT NULL
            );

            CREATE TABLE IF NOT EXISTS games (
              id TEXT PRIMARY KEY COLLATE NOCASE,
              title TEXT NOT NULL,
              release_date TEXT NULL,
              cover_url TEXT NULL,
              hero_url TEXT NULL,
              status_id TEXT NOT NULL,
              notes TEXT NULL,
              rating INTEGER NULL
            );

            CREATE TABLE IF NOT EXISTS companies (
              id TEXT PRIMARY KEY COLLATE NOCASE,
              name TEXT NOT NULL COLLATE NOCASE
            );

            CREATE UNIQUE INDEX IF NOT EXISTS idx_companies_name
              ON companies(name COLLATE NOCASE);

            CREATE TABLE IF NOT EXISTS genres (
              id TEXT PRIMARY KEY COLLATE NOCASE,
              name TEXT NOT NULL COLLATE NOCASE
            );

            CREATE UNIQUE INDEX IF NOT EXISTS idx_genres_name
              ON genres(name COLLATE NOCASE);

            CREATE TABLE IF NOT EXISTS tags (
              id TEXT PRIMARY KEY COLLATE NOCASE,
              name TEXT NOT NULL COLLATE NOCASE
            );

            CREATE UNIQUE INDEX IF NOT EXISTS idx_tags_name
              ON tags(name COLLATE NOCASE);

            CREATE TABLE IF NOT EXISTS game_developers (
              game_id TEXT NOT NULL COLLATE NOCASE REFERENCES games(id) ON DELETE CASCADE,
              company_id TEXT NOT NULL COLLATE NOCASE REFERENCES companies(id) ON DELETE CASCADE,
              sort_order INTEGER NOT NULL DEFAULT 0,
              PRIMARY KEY (game_id, company_id)
            );

            CREATE TABLE IF NOT EXISTS game_publishers (
              game_id TEXT NOT NULL COLLATE NOCASE REFERENCES games(id) ON DELETE CASCADE,
              company_id TEXT NOT NULL COLLATE NOCASE REFERENCES companies(id) ON DELETE CASCADE,
              sort_order INTEGER NOT NULL DEFAULT 0,
              PRIMARY KEY (game_id, company_id)
            );

            CREATE TABLE IF NOT EXISTS game_genres (
              game_id TEXT NOT NULL COLLATE NOCASE REFERENCES games(id) ON DELETE CASCADE,
              genre_id TEXT NOT NULL COLLATE NOCASE REFERENCES genres(id) ON DELETE CASCADE,
              sort_order INTEGER NOT NULL DEFAULT 0,
              PRIMARY KEY (game_id, genre_id)
            );

            CREATE TABLE IF NOT EXISTS game_tags (
              game_id TEXT NOT NULL COLLATE NOCASE REFERENCES games(id) ON DELETE CASCADE,
              tag_id TEXT NOT NULL COLLATE NOCASE REFERENCES tags(id) ON DELETE CASCADE,
              sort_order INTEGER NOT NULL DEFAULT 0,
              PRIMARY KEY (game_id, tag_id)
            );

            CREATE TABLE IF NOT EXISTS copies (
              id TEXT PRIMARY KEY COLLATE NOCASE,
              game_id TEXT NOT NULL COLLATE NOCASE REFERENCES games(id) ON DELETE CASCADE,
              source_id TEXT NOT NULL COLLATE NOCASE,
              external_id TEXT NULL COLLATE NOCASE,
              platform_id TEXT NOT NULL COLLATE NOCASE,
              storefront_id TEXT NOT NULL COLLATE NOCASE,
              format TEXT NULL,
              playtime_seconds INTEGER NOT NULL DEFAULT 0,
              last_played TEXT NULL,
              added_at TEXT NOT NULL,
              completion_percent INTEGER NULL,
              achievements_unlocked INTEGER NULL,
              achievements_total INTEGER NULL
            );

            CREATE UNIQUE INDEX IF NOT EXISTS idx_copies_source_external
              ON copies(source_id, external_id)
              WHERE external_id IS NOT NULL;

            CREATE INDEX IF NOT EXISTS idx_copies_game_id ON copies(game_id);

            CREATE TABLE IF NOT EXISTS catalog_items (
              kind TEXT NOT NULL COLLATE NOCASE,
              id TEXT NOT NULL COLLATE NOCASE,
              label TEXT NOT NULL,
              short_label TEXT NOT NULL,
              icon_url TEXT NULL,
              sort_order INTEGER NOT NULL,
              built_in INTEGER NOT NULL DEFAULT 0,
              PRIMARY KEY (kind, id)
            );

            CREATE TABLE IF NOT EXISTS completion_statuses (
              id TEXT PRIMARY KEY COLLATE NOCASE,
              label TEXT NOT NULL,
              accent TEXT NOT NULL,
              sort_order INTEGER NOT NULL,
              built_in INTEGER NOT NULL DEFAULT 0
            );

            CREATE TABLE IF NOT EXISTS achievements (
              copy_id TEXT NOT NULL COLLATE NOCASE REFERENCES copies(id) ON DELETE CASCADE,
              id TEXT NOT NULL COLLATE NOCASE,
              name TEXT NOT NULL,
              description TEXT NOT NULL,
              unlocked INTEGER NOT NULL DEFAULT 0,
              percent_complete INTEGER NOT NULL DEFAULT 0,
              unlocked_at TEXT NULL,
              PRIMARY KEY (copy_id, id)
            );

            CREATE TABLE IF NOT EXISTS steam_connection (
              owner_id TEXT PRIMARY KEY COLLATE NOCASE,
              steam_id64 TEXT NULL,
              persona_name TEXT NULL,
              avatar_url TEXT NULL,
              connected_at TEXT NULL,
              last_synced_at TEXT NULL,
              imported_game_count INTEGER NOT NULL DEFAULT 0,
              library_private INTEGER NOT NULL DEFAULT 0
            );
            """;
        command.ExecuteNonQuery();

        using var count = connection.CreateCommand();
        count.CommandText = "SELECT COUNT(*) FROM schema_info;";
        if (Convert.ToInt64(count.ExecuteScalar()) == 0)
        {
            using var insert = connection.CreateCommand();
            insert.CommandText = "INSERT INTO schema_info(version) VALUES ($version);";
            insert.Parameters.AddWithValue("$version", SchemaVersion);
            insert.ExecuteNonQuery();
        }
    }

    private void SeedBuiltInCatalogs(SqliteConnection connection)
    {
        using (var check = connection.CreateCommand())
        {
            check.CommandText = "SELECT COUNT(*) FROM catalog_items WHERE built_in = 1;";
            if (Convert.ToInt64(check.ExecuteScalar()) > 0) return;
        }

        var defaultsPath = Path.Combine(environment.ContentRootPath, "Data", "catalogs.defaults.json");
        if (!File.Exists(defaultsPath)) return;

        var snapshot = JsonSerializer.Deserialize<CatalogSnapshot>(
            File.ReadAllText(defaultsPath),
            SqliteJson.Options) ?? CatalogSnapshot.Empty;

        using var tx = connection.BeginTransaction();
        InsertCatalogItems(connection, tx, "platform", snapshot.Platforms ?? []);
        InsertCatalogItems(connection, tx, "source", snapshot.Sources ?? []);
        InsertCatalogItems(connection, tx, "storefront", snapshot.Storefronts ?? []);
        foreach (var status in snapshot.Statuses ?? [])
        {
            using var command = connection.CreateCommand();
            command.Transaction = tx;
            command.CommandText = """
                INSERT OR IGNORE INTO completion_statuses(id, label, accent, sort_order, built_in)
                VALUES ($id, $label, $accent, $sort, $builtIn);
                """;
            command.Parameters.AddWithValue("$id", status.Id);
            command.Parameters.AddWithValue("$label", status.Label);
            command.Parameters.AddWithValue("$accent", status.Accent);
            command.Parameters.AddWithValue("$sort", status.SortOrder);
            command.Parameters.AddWithValue("$builtIn", 1);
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
                INSERT OR IGNORE INTO catalog_items(kind, id, label, short_label, icon_url, sort_order, built_in)
                VALUES ($kind, $id, $label, $short, $icon, $sort, 1);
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
}
