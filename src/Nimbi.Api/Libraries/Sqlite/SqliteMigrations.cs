using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Nimbi.Api.Libraries.Sqlite;

internal static class SqliteMigrations
{
    internal const int CurrentVersion = 17;

    internal static void Apply(SqliteConnection connection)
    {
        using var tx = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "CREATE TABLE IF NOT EXISTS schema_info (version INTEGER NOT NULL);";
        command.ExecuteNonQuery();

        command.CommandText = "SELECT version FROM schema_info;";
        int version;
        using (var rows = command.ExecuteReader())
        {
            version = rows.Read() ? rows.GetInt32(0) : 0;
            if (rows.Read()) throw new InvalidOperationException("Nimbi database has multiple schema versions.");
        }

        if (version == 0)
        {
            CreateBaselineSchema(connection, tx);
            version = HasColumn(connection, tx, "games", "developers_json") ? 1
                : HasColumn(connection, tx, "copies", "playtime_minutes") ? 2 : 3;
        }

        if (version is < 1 or > CurrentVersion)
        {
            throw new InvalidOperationException($"Unsupported Nimbi database schema version {version}.");
        }

        if (version == 1)
        {
            CreateBaselineSchema(connection, tx);
            MigrateJsonMetadata(connection, tx);
            version = 2;
        }

        if (version == 2)
        {
            if (HasColumn(connection, tx, "copies", "playtime_minutes"))
            {
                command.CommandText = """
                    ALTER TABLE copies RENAME COLUMN playtime_minutes TO playtime_seconds;
                    UPDATE copies SET playtime_seconds = playtime_seconds * 60;
                    """;
                command.ExecuteNonQuery();
            }
            version = 3;
        }

        if (version == 3)
        {
            AddCatalogWriteValidation(command);
            version = 4;
        }

        if (version == 4)
        {
            command.CommandText = """
                ALTER TABLE achievements ADD COLUMN hidden INTEGER NOT NULL DEFAULT 0 CHECK (hidden IN (0, 1));
                """;
            command.ExecuteNonQuery();
            version = 5;
        }

        if (version == 5)
        {
            command.CommandText = """
                ALTER TABLE games ADD COLUMN category TEXT NOT NULL DEFAULT 'Uncategorized';
                ALTER TABLE games ADD COLUMN metadata_json TEXT;
                CREATE TABLE library_migrations (id TEXT PRIMARY KEY);
                """;
            command.ExecuteNonQuery();
            version = 6;
        }

        if (version == 6)
        {
            command.CommandText = """
                UPDATE games
                SET metadata_json = json_remove(
                    CASE
                        WHEN json_type(metadata_json, '$.playtimeTwoWeeksSeconds') IS NOT NULL THEN metadata_json
                        ELSE json_set(metadata_json, '$.playtimeTwoWeeksSeconds',
                            CASE json_type(metadata_json, '$.playtimeTwoWeeks')
                                WHEN 'integer' THEN MIN(MAX(json_extract(metadata_json, '$.playtimeTwoWeeks'), 0), $maxMinutes) * 60
                                ELSE NULL
                            END)
                    END,
                    '$.playtimeTwoWeeks')
                WHERE json_type(metadata_json, '$.playtimeTwoWeeks') IS NOT NULL;
                """;
            command.Parameters.AddWithValue("$maxMinutes", long.MaxValue / 60);
            command.ExecuteNonQuery();
            command.Parameters.Clear();
            version = 7;
        }

        if (version == 7)
        {
            command.CommandText = """
                CREATE TABLE game_artwork (
                    game_id TEXT COLLATE NOCASE NOT NULL REFERENCES games(id) ON DELETE CASCADE,
                    slot TEXT NOT NULL CHECK (slot IN ('cover', 'background')),
                    url TEXT,
                    image BLOB,
                    content_type TEXT,
                    revision TEXT NOT NULL,
                    PRIMARY KEY (game_id, slot),
                    CHECK ((url IS NOT NULL AND image IS NULL AND content_type IS NULL) OR
                        (url IS NULL AND image IS NOT NULL AND content_type IS NOT NULL))
                );
                CREATE TABLE artwork_preferences (
                    id INTEGER PRIMARY KEY CHECK (id = 1),
                    cover TEXT NOT NULL CHECK (cover IN ('igdb', 'steamgriddb')),
                    background TEXT NOT NULL CHECK (background IN ('igdb', 'steamgriddb'))
                );
                """;
            command.ExecuteNonQuery();
            version = 8;
        }

        if (version == 8)
        {
            command.CommandText = """
                CREATE TABLE epic_connection (
                    id INTEGER PRIMARY KEY CHECK (id = 1),
                    display_name TEXT,
                    last_synced_at TEXT,
                    imported_count INTEGER
                );
                """;
            command.ExecuteNonQuery();
            version = 9;
        }

        if (version == 9)
        {
            command.CommandText = """
                CREATE TABLE store_connections (
                    provider TEXT PRIMARY KEY,
                    display_name TEXT,
                    last_synced_at TEXT,
                    imported_count INTEGER
                );
                INSERT INTO store_connections
                SELECT 'epic', display_name, last_synced_at, imported_count FROM epic_connection WHERE id = 1;
                DROP TABLE epic_connection;
                """;
            command.ExecuteNonQuery();
            version = 10;
        }

        if (version == 10)
        {
            command.CommandText = """
                ALTER TABLE copies ADD COLUMN nintendo_dlc INTEGER NOT NULL DEFAULT 0 CHECK (nintendo_dlc IN (0, 1));
                ALTER TABLE copies ADD COLUMN nintendo_upgrade INTEGER NOT NULL DEFAULT 0 CHECK (nintendo_upgrade IN (0, 1));
                """;
            command.ExecuteNonQuery();
            version = 11;
        }

        if (version == 11)
        {
            command.CommandText = """
                CREATE TABLE nintendo_switch_2_editions (
                    application_id TEXT PRIMARY KEY NOT NULL COLLATE NOCASE,
                    copy_id TEXT NOT NULL UNIQUE COLLATE NOCASE REFERENCES copies(id) ON DELETE CASCADE
                );
                """;
            command.ExecuteNonQuery();
            version = 12;
        }

        if (version == 12)
        {
            command.CommandText = """
                ALTER TABLE copies ADD COLUMN format_is_user_set INTEGER NOT NULL DEFAULT 0 CHECK (format_is_user_set IN (0, 1));
                """;
            command.ExecuteNonQuery();
            version = 13;
        }

        if (version == 13)
        {
            command.CommandText = """
                CREATE TABLE humble_acquisitions (
                    copy_id TEXT PRIMARY KEY NOT NULL COLLATE NOCASE REFERENCES copies(id) ON DELETE CASCADE
                );
                """;
            command.ExecuteNonQuery();
            version = 14;
        }

        if (version == 14)
        {
            command.CommandText = "UPDATE catalog_items SET sort_order = 0 WHERE kind = 'platform';";
            command.ExecuteNonQuery();
            version = 15;
        }

        if (version == 15)
        {
            command.CommandText = """
                ALTER TABLE copies ADD COLUMN provider_data_json TEXT NOT NULL DEFAULT '{}';
                UPDATE copies
                SET provider_data_json = json_object(
                    'nintendo', json_object(
                        'dlc', json(CASE WHEN nintendo_dlc = 1 THEN 'true' ELSE 'false' END),
                        'upgrade', json(CASE WHEN nintendo_upgrade = 1 THEN 'true' ELSE 'false' END)
                    )
                )
                WHERE nintendo_dlc = 1 OR nintendo_upgrade = 1;
                """;
            command.ExecuteNonQuery();
            version = 16;
        }

        if (version == 16)
        {
            command.CommandText = "ALTER TABLE games ADD COLUMN sort_title TEXT;";
            command.ExecuteNonQuery();
            version = 17;
        }

        command.CommandText = """
            INSERT INTO schema_info(version)
            SELECT $version WHERE NOT EXISTS (SELECT 1 FROM schema_info);
            UPDATE schema_info SET version = $version WHERE version <> $version;
            """;
        command.Parameters.AddWithValue("$version", version);
        command.ExecuteNonQuery();
        tx.Commit();
    }

    private static void CreateBaselineSchema(SqliteConnection connection, SqliteTransaction tx)
    {
        using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = """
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
    }

    private static bool HasColumn(SqliteConnection connection, SqliteTransaction tx, string table, string column)
    {
        using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "SELECT 1 FROM pragma_table_info($table) WHERE name = $column COLLATE NOCASE;";
        command.Parameters.AddWithValue("$table", table);
        command.Parameters.AddWithValue("$column", column);
        return command.ExecuteScalar() is not null;
    }

    private static void MigrateJsonMetadata(SqliteConnection connection, SqliteTransaction tx)
    {
        // An older build could finish the migration before recording version 2.
        if (!HasColumn(connection, tx, "games", "developers_json")) return;

        using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = """
            SELECT id, developers_json, publishers_json, genres_json, tags_json FROM games;
            """;
        var rows = new List<(Guid Id, string[] Developers, string[] Publishers, string[] Genres, string[] Tags)>();
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                rows.Add((Guid.Parse(reader.GetString(0)), ReadArray(reader, 1),
                    ReadArray(reader, 2), ReadArray(reader, 3), ReadArray(reader, 4)));
            }
        }

        foreach (var row in rows)
        {
            SqliteNamedEntities.ReplaceGameDevelopers(connection, tx, row.Id, row.Developers);
            SqliteNamedEntities.ReplaceGamePublishers(connection, tx, row.Id, row.Publishers);
            SqliteNamedEntities.ReplaceGameGenres(connection, tx, row.Id, row.Genres);
            SqliteNamedEntities.ReplaceGameTags(connection, tx, row.Id, row.Tags);
        }

        command.CommandText = """
            ALTER TABLE games DROP COLUMN developers_json;
            ALTER TABLE games DROP COLUMN publishers_json;
            ALTER TABLE games DROP COLUMN genres_json;
            ALTER TABLE games DROP COLUMN tags_json;
            """;
        command.ExecuteNonQuery();

        static string[] ReadArray(SqliteDataReader reader, int ordinal)
        {
            var json = reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
            return string.IsNullOrWhiteSpace(json) ? [] : JsonSerializer.Deserialize<string[]>(json) ?? [];
        }
    }

    private static void AddCatalogWriteValidation(SqliteCommand command)
    {
        // Validate new references while letting existing records with stale IDs remain editable.
        AddValidation("games", "status_id", "completion_statuses", "", "Unknown status ID");
        AddValidation("copies", "source_id", "catalog_items", "AND kind = 'source'", "Unknown source ID");
        AddValidation("copies", "platform_id", "catalog_items", "AND kind = 'platform'", "Unknown platform ID");
        AddValidation("copies", "storefront_id", "catalog_items", "AND kind = 'storefront'", "Unknown storefront ID");

        void AddValidation(string table, string column, string catalog, string kindFilter, string message)
        {
            var missing = $"NOT EXISTS (SELECT 1 FROM {catalog} WHERE id = NEW.{column} {kindFilter})";
            command.CommandText = $"""
                CREATE TRIGGER validate_{table}_{column}_insert
                BEFORE INSERT ON {table}
                WHEN {missing}
                    AND NOT EXISTS (SELECT 1 FROM {table} WHERE id = NEW.id AND {column} IS NEW.{column})
                BEGIN
                    SELECT RAISE(ABORT, '{message}');
                END;

                CREATE TRIGGER validate_{table}_{column}_update
                BEFORE UPDATE OF {column} ON {table}
                WHEN NEW.{column} IS NOT OLD.{column} AND {missing}
                BEGIN
                    SELECT RAISE(ABORT, '{message}');
                END;
                """;
            command.ExecuteNonQuery();
        }
    }
}
