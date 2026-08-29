using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Nimbi.Api.Libraries.Sqlite;

public sealed class NimbiDb(IWebHostEnvironment environment, ILogger<NimbiDb> log)
{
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
            MigrateLegacyJson(connection);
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
              playtime_minutes INTEGER NOT NULL DEFAULT 0,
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

        var version = GetSchemaVersion(connection);
        if (version == 0)
        {
            SetSchemaVersion(connection, HasColumn(connection, "games", "developers_json") ? 1 : 2);
            version = GetSchemaVersion(connection);
        }

        if (version < 2)
        {
            MigrateJsonArraysToRelations(connection);
            SetSchemaVersion(connection, 2);
        }
    }

    private static int GetSchemaVersion(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT version FROM schema_info LIMIT 1;";
        var value = command.ExecuteScalar();
        return value is null or DBNull ? 0 : Convert.ToInt32(value);
    }

    private static void SetSchemaVersion(SqliteConnection connection, int version)
    {
        using var clear = connection.CreateCommand();
        clear.CommandText = "DELETE FROM schema_info;";
        clear.ExecuteNonQuery();

        using var insert = connection.CreateCommand();
        insert.CommandText = "INSERT INTO schema_info(version) VALUES ($version);";
        insert.Parameters.AddWithValue("$version", version);
        insert.ExecuteNonQuery();
    }

    private static bool HasColumn(SqliteConnection connection, string table, string column)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info({table});";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            if (reader.GetString(1).Equals(column, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static void MigrateJsonArraysToRelations(SqliteConnection connection)
    {
        if (!HasColumn(connection, "games", "developers_json"))
        {
            return;
        }

        using var tx = connection.BeginTransaction();
        using (var select = connection.CreateCommand())
        {
            select.Transaction = tx;
            select.CommandText = """
                SELECT id, developers_json, publishers_json, genres_json, tags_json
                FROM games;
                """;
            using var reader = select.ExecuteReader();
            var rows = new List<(Guid Id, string Developers, string Publishers, string Genres, string Tags)>();
            while (reader.Read())
            {
                rows.Add((
                    Guid.Parse(reader.GetString(0)),
                    reader.IsDBNull(1) ? "[]" : reader.GetString(1),
                    reader.IsDBNull(2) ? "[]" : reader.GetString(2),
                    reader.IsDBNull(3) ? "[]" : reader.GetString(3),
                    reader.IsDBNull(4) ? "[]" : reader.GetString(4)));
            }

            reader.Close();

            foreach (var row in rows)
            {
                SqliteNamedEntities.ReplaceGameDevelopers(
                    connection, tx, row.Id, SqliteJson.DeserializeStrings(row.Developers));
                SqliteNamedEntities.ReplaceGamePublishers(
                    connection, tx, row.Id, SqliteJson.DeserializeStrings(row.Publishers));
                SqliteNamedEntities.ReplaceGameGenres(
                    connection, tx, row.Id, SqliteJson.DeserializeStrings(row.Genres));
                SqliteNamedEntities.ReplaceGameTags(
                    connection, tx, row.Id, SqliteJson.DeserializeStrings(row.Tags));
            }
        }

        foreach (var column in new[] { "developers_json", "publishers_json", "genres_json", "tags_json" })
        {
            if (!HasColumn(connection, "games", column)) continue;
            using var drop = connection.CreateCommand();
            drop.Transaction = tx;
            drop.CommandText = $"ALTER TABLE games DROP COLUMN {column};";
            drop.ExecuteNonQuery();
        }

        tx.Commit();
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

    private void MigrateLegacyJson(SqliteConnection connection)
    {
        var dataDir = Path.Combine(environment.ContentRootPath, "Data");
        MigrateOverlay(connection, Path.Combine(dataDir, "library.overlay.json"));
        MigrateUserCatalog(connection, Path.Combine(dataDir, "catalogs.user.json"));
        MigrateSteam(connection, Path.Combine(dataDir, "connections.user.json"));
        MigrateAchievements(connection, Path.Combine(dataDir, "achievements.user.json"));
    }

    private void MigrateOverlay(SqliteConnection connection, string path)
    {
        if (!File.Exists(path)) return;
        using (var check = connection.CreateCommand())
        {
            check.CommandText = "SELECT COUNT(*) FROM games;";
            if (Convert.ToInt64(check.ExecuteScalar()) > 0) return;
        }

        try
        {
            var document = JsonSerializer.Deserialize<LegacyOverlayDocument>(
                File.ReadAllText(path),
                SqliteJson.Options);
            var games = document?.Games ?? [];
            if (games.Count == 0)
            {
                MarkMigrated(path);
                return;
            }

            using var tx = connection.BeginTransaction();
            foreach (var game in games)
            {
                SqliteGameWriter.UpsertGame(connection, tx, game);
            }

            tx.Commit();
            MarkMigrated(path);
            log.LogInformation("Migrated {Count} games from library.overlay.json", games.Count);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Failed to migrate library.overlay.json");
        }
    }

    private void MigrateUserCatalog(SqliteConnection connection, string path)
    {
        if (!File.Exists(path)) return;

        try
        {
            var user = JsonSerializer.Deserialize<CatalogSnapshot>(
                File.ReadAllText(path),
                SqliteJson.Options) ?? CatalogSnapshot.Empty;

            using var tx = connection.BeginTransaction();
            UpsertUserCatalogItems(connection, tx, "platform", user.Platforms ?? []);
            UpsertUserCatalogItems(connection, tx, "source", user.Sources ?? []);
            UpsertUserCatalogItems(connection, tx, "storefront", user.Storefronts ?? []);
            foreach (var status in user.Statuses ?? [])
            {
                using var command = connection.CreateCommand();
                command.Transaction = tx;
                command.CommandText = """
                    INSERT INTO completion_statuses(id, label, accent, sort_order, built_in)
                    VALUES ($id, $label, $accent, $sort, 0)
                    ON CONFLICT(id) DO UPDATE SET
                      label = excluded.label,
                      accent = excluded.accent,
                      sort_order = excluded.sort_order
                    WHERE completion_statuses.built_in = 0;
                    """;
                command.Parameters.AddWithValue("$id", status.Id);
                command.Parameters.AddWithValue("$label", status.Label);
                command.Parameters.AddWithValue("$accent", status.Accent);
                command.Parameters.AddWithValue("$sort", status.SortOrder);
                command.ExecuteNonQuery();
            }

            tx.Commit();
            MarkMigrated(path);
            log.LogInformation("Migrated catalogs.user.json into SQLite");
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Failed to migrate catalogs.user.json");
        }
    }

    private static void UpsertUserCatalogItems(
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
                VALUES ($kind, $id, $label, $short, $icon, $sort, 0)
                ON CONFLICT(kind, id) DO UPDATE SET
                  label = excluded.label,
                  short_label = excluded.short_label,
                  icon_url = excluded.icon_url,
                  sort_order = excluded.sort_order
                WHERE catalog_items.built_in = 0;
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

    private void MigrateSteam(SqliteConnection connection, string path)
    {
        if (!File.Exists(path)) return;
        using (var check = connection.CreateCommand())
        {
            check.CommandText = "SELECT COUNT(*) FROM steam_connection WHERE steam_id64 IS NOT NULL;";
            if (Convert.ToInt64(check.ExecuteScalar()) > 0) return;
        }

        try
        {
            var document = JsonSerializer.Deserialize<Sources.Steam.SteamConnectionDocument>(
                File.ReadAllText(path),
                SqliteJson.Options);
            if (document?.Steam is null)
            {
                MarkMigrated(path);
                return;
            }

            SqliteSteamWriter.Save(connection, null, document);
            MarkMigrated(path);
            log.LogInformation("Migrated connections.user.json into SQLite");
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Failed to migrate connections.user.json");
        }
    }

    private void MigrateAchievements(SqliteConnection connection, string path)
    {
        if (!File.Exists(path)) return;
        using (var check = connection.CreateCommand())
        {
            check.CommandText = "SELECT COUNT(*) FROM achievements;";
            if (Convert.ToInt64(check.ExecuteScalar()) > 0) return;
        }

        try
        {
            var document = JsonSerializer.Deserialize<LegacyAchievementDocument>(
                File.ReadAllText(path),
                SqliteJson.Options);
            var rows = document?.Achievements ?? [];
            if (rows.Count == 0)
            {
                MarkMigrated(path);
                return;
            }

            using var tx = connection.BeginTransaction();
            foreach (var row in rows)
            {
                using var command = connection.CreateCommand();
                command.Transaction = tx;
                command.CommandText = """
                    INSERT OR REPLACE INTO achievements(
                      copy_id, id, name, description, unlocked, percent_complete, unlocked_at)
                    VALUES ($copyId, $id, $name, $description, $unlocked, $percent, $unlockedAt);
                    """;
                command.Parameters.AddWithValue("$copyId", row.CopyId.ToString());
                command.Parameters.AddWithValue("$id", row.Id);
                command.Parameters.AddWithValue("$name", row.Name);
                command.Parameters.AddWithValue("$description", row.Description);
                command.Parameters.AddWithValue("$unlocked", row.Unlocked ? 1 : 0);
                command.Parameters.AddWithValue("$percent", row.PercentComplete);
                command.Parameters.AddWithValue("$unlockedAt", SqliteJson.FormatDateTime(row.UnlockedAt));
                command.ExecuteNonQuery();
            }

            tx.Commit();
            MarkMigrated(path);
            log.LogInformation("Migrated {Count} achievements from achievements.user.json", rows.Count);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Failed to migrate achievements.user.json");
        }
    }

    private static void MarkMigrated(string path)
    {
        var target = path + ".migrated";
        try
        {
            if (File.Exists(target)) File.Delete(target);
            File.Move(path, target);
        }
        catch (IOException)
        {
            // Leave the original in place if rename fails; migrate guards prevent re-import.
        }
    }

    private sealed record LegacyOverlayDocument(IReadOnlyList<Models.Game>? Games);
    private sealed record LegacyAchievementDocument(IReadOnlyList<Models.CopyAchievement>? Achievements);
}
