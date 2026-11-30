using Microsoft.Data.Sqlite;

namespace Nimbi.Api.Libraries.Sqlite;

internal static class SqliteSchema
{
    // This is the schema baseline for the first public version of Nimbi.
    internal const int CurrentVersion = 18;

    internal static void EnsureCurrent(SqliteConnection connection)
    {
        using var tx = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "CREATE TABLE IF NOT EXISTS schema_info (version INTEGER NOT NULL);";
        command.ExecuteNonQuery();

        command.CommandText = "SELECT version FROM schema_info;";
        int? version = null;
        using (var rows = command.ExecuteReader())
        {
            if (rows.Read()) version = rows.GetInt32(0);
            if (rows.Read()) throw new InvalidOperationException("Nimbi database has multiple schema versions.");
        }

        if (version == CurrentVersion)
        {
            tx.Commit();
            return;
        }

        if (version is not null)
            throw new InvalidOperationException($"Unsupported Nimbi database schema version {version}.");

        command.CommandText = """
            SELECT COUNT(*) FROM sqlite_master
            WHERE type = 'table' AND name NOT LIKE 'sqlite_%' AND name <> 'schema_info';
            """;
        if (Convert.ToInt32(command.ExecuteScalar()) != 0)
            throw new InvalidOperationException("Nimbi database has an unversioned schema and cannot be initialized safely.");

        CreateCurrentSchema(command);
        command.CommandText = "INSERT INTO schema_info(version) VALUES ($version);";
        command.Parameters.AddWithValue("$version", CurrentVersion);
        command.ExecuteNonQuery();
        tx.Commit();
    }

    private static void CreateCurrentSchema(SqliteCommand command)
    {
        command.Parameters.Clear();
        command.CommandText = """
            CREATE TABLE companies (
              id TEXT PRIMARY KEY COLLATE NOCASE,
              name TEXT NOT NULL COLLATE NOCASE
            );
            CREATE UNIQUE INDEX idx_companies_name ON companies(name COLLATE NOCASE);

            CREATE TABLE genres (
              id TEXT PRIMARY KEY COLLATE NOCASE,
              name TEXT NOT NULL COLLATE NOCASE
            );
            CREATE UNIQUE INDEX idx_genres_name ON genres(name COLLATE NOCASE);

            CREATE TABLE tags (
              id TEXT PRIMARY KEY COLLATE NOCASE,
              name TEXT NOT NULL COLLATE NOCASE
            );
            CREATE UNIQUE INDEX idx_tags_name ON tags(name COLLATE NOCASE);

            CREATE TABLE completion_statuses (
              id TEXT PRIMARY KEY COLLATE NOCASE,
              label TEXT NOT NULL,
              accent TEXT NOT NULL,
              sort_order INTEGER NOT NULL,
              built_in INTEGER NOT NULL DEFAULT 0
            );

            CREATE TABLE catalog_items (
              kind TEXT NOT NULL COLLATE NOCASE,
              id TEXT NOT NULL COLLATE NOCASE,
              label TEXT NOT NULL,
              short_label TEXT NOT NULL,
              icon_url TEXT NULL,
              sort_order INTEGER NOT NULL,
              built_in INTEGER NOT NULL DEFAULT 0,
              PRIMARY KEY (kind, id)
            );

            CREATE TABLE games (
              id TEXT PRIMARY KEY COLLATE NOCASE,
              title TEXT NOT NULL,
              release_date TEXT NULL,
              cover_url TEXT NULL,
              hero_url TEXT NULL,
              status_id TEXT NOT NULL,
              notes TEXT NULL,
              rating INTEGER NULL,
              category TEXT NOT NULL DEFAULT 'Uncategorized',
              metadata_json TEXT,
              sort_title TEXT
            );

            CREATE TABLE copies (
              id TEXT PRIMARY KEY COLLATE NOCASE,
              game_id TEXT NOT NULL COLLATE NOCASE REFERENCES games(id) ON DELETE CASCADE,
              source_id TEXT NOT NULL COLLATE NOCASE,
              external_id TEXT NULL COLLATE NOCASE,
              platform_id TEXT NOT NULL COLLATE NOCASE,
              storefront_id TEXT NOT NULL COLLATE NOCASE,
              format TEXT NULL,
              last_played TEXT NULL,
              added_at TEXT NOT NULL,
              completion_percent INTEGER NULL,
              achievements_unlocked INTEGER NULL,
              achievements_total INTEGER NULL,
              playtime_seconds INTEGER NOT NULL DEFAULT 0,
              nintendo_dlc INTEGER NOT NULL DEFAULT 0 CHECK (nintendo_dlc IN (0, 1)),
              nintendo_upgrade INTEGER NOT NULL DEFAULT 0 CHECK (nintendo_upgrade IN (0, 1)),
              format_is_user_set INTEGER NOT NULL DEFAULT 0 CHECK (format_is_user_set IN (0, 1)),
              provider_data_json TEXT NOT NULL DEFAULT '{}'
            );
            CREATE INDEX idx_copies_game_id ON copies(game_id);
            CREATE UNIQUE INDEX idx_copies_source_external
              ON copies(source_id, external_id)
              WHERE external_id IS NOT NULL;

            CREATE TABLE game_developers (
              game_id TEXT NOT NULL COLLATE NOCASE REFERENCES games(id) ON DELETE CASCADE,
              company_id TEXT NOT NULL COLLATE NOCASE REFERENCES companies(id) ON DELETE CASCADE,
              sort_order INTEGER NOT NULL DEFAULT 0,
              PRIMARY KEY (game_id, company_id)
            );

            CREATE TABLE game_publishers (
              game_id TEXT NOT NULL COLLATE NOCASE REFERENCES games(id) ON DELETE CASCADE,
              company_id TEXT NOT NULL COLLATE NOCASE REFERENCES companies(id) ON DELETE CASCADE,
              sort_order INTEGER NOT NULL DEFAULT 0,
              PRIMARY KEY (game_id, company_id)
            );

            CREATE TABLE game_genres (
              game_id TEXT NOT NULL COLLATE NOCASE REFERENCES games(id) ON DELETE CASCADE,
              genre_id TEXT NOT NULL COLLATE NOCASE REFERENCES genres(id) ON DELETE CASCADE,
              sort_order INTEGER NOT NULL DEFAULT 0,
              PRIMARY KEY (game_id, genre_id)
            );

            CREATE TABLE game_tags (
              game_id TEXT NOT NULL COLLATE NOCASE REFERENCES games(id) ON DELETE CASCADE,
              tag_id TEXT NOT NULL COLLATE NOCASE REFERENCES tags(id) ON DELETE CASCADE,
              sort_order INTEGER NOT NULL DEFAULT 0,
              PRIMARY KEY (game_id, tag_id)
            );

            CREATE TABLE achievements (
              copy_id TEXT NOT NULL COLLATE NOCASE REFERENCES copies(id) ON DELETE CASCADE,
              id TEXT NOT NULL COLLATE NOCASE,
              name TEXT NOT NULL,
              description TEXT NOT NULL,
              unlocked INTEGER NOT NULL DEFAULT 0,
              percent_complete INTEGER NOT NULL DEFAULT 0,
              unlocked_at TEXT NULL,
              hidden INTEGER NOT NULL DEFAULT 0 CHECK (hidden IN (0, 1)),
              PRIMARY KEY (copy_id, id)
            );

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

            CREATE TABLE steam_connection (
              owner_id TEXT PRIMARY KEY COLLATE NOCASE,
              steam_id64 TEXT NULL,
              persona_name TEXT NULL,
              avatar_url TEXT NULL,
              connected_at TEXT NULL,
              last_synced_at TEXT NULL,
              imported_game_count INTEGER NOT NULL DEFAULT 0,
              library_private INTEGER NOT NULL DEFAULT 0
            );

            CREATE TABLE store_connections (
              provider TEXT PRIMARY KEY,
              display_name TEXT,
              last_synced_at TEXT,
              imported_count INTEGER
            );

            CREATE TABLE nintendo_switch_2_editions (
              application_id TEXT PRIMARY KEY NOT NULL COLLATE NOCASE,
              copy_id TEXT NOT NULL UNIQUE COLLATE NOCASE REFERENCES copies(id) ON DELETE CASCADE
            );

            CREATE TABLE humble_acquisitions (
              copy_id TEXT PRIMARY KEY NOT NULL COLLATE NOCASE REFERENCES copies(id) ON DELETE CASCADE
            );

            CREATE TRIGGER validate_games_status_id_insert
            BEFORE INSERT ON games
            WHEN NOT EXISTS (SELECT 1 FROM completion_statuses WHERE id = NEW.status_id)
              AND NOT EXISTS (SELECT 1 FROM games WHERE id = NEW.id AND status_id IS NEW.status_id)
            BEGIN SELECT RAISE(ABORT, 'Unknown status ID'); END;

            CREATE TRIGGER validate_games_status_id_update
            BEFORE UPDATE OF status_id ON games
            WHEN NEW.status_id IS NOT OLD.status_id
              AND NOT EXISTS (SELECT 1 FROM completion_statuses WHERE id = NEW.status_id)
            BEGIN SELECT RAISE(ABORT, 'Unknown status ID'); END;

            CREATE TRIGGER validate_copies_source_id_insert
            BEFORE INSERT ON copies
            WHEN NOT EXISTS (SELECT 1 FROM catalog_items WHERE id = NEW.source_id AND kind = 'source')
              AND NOT EXISTS (SELECT 1 FROM copies WHERE id = NEW.id AND source_id IS NEW.source_id)
            BEGIN SELECT RAISE(ABORT, 'Unknown source ID'); END;

            CREATE TRIGGER validate_copies_source_id_update
            BEFORE UPDATE OF source_id ON copies
            WHEN NEW.source_id IS NOT OLD.source_id
              AND NOT EXISTS (SELECT 1 FROM catalog_items WHERE id = NEW.source_id AND kind = 'source')
            BEGIN SELECT RAISE(ABORT, 'Unknown source ID'); END;

            CREATE TRIGGER validate_copies_platform_id_insert
            BEFORE INSERT ON copies
            WHEN NOT EXISTS (SELECT 1 FROM catalog_items WHERE id = NEW.platform_id AND kind = 'platform')
              AND NOT EXISTS (SELECT 1 FROM copies WHERE id = NEW.id AND platform_id IS NEW.platform_id)
            BEGIN SELECT RAISE(ABORT, 'Unknown platform ID'); END;

            CREATE TRIGGER validate_copies_platform_id_update
            BEFORE UPDATE OF platform_id ON copies
            WHEN NEW.platform_id IS NOT OLD.platform_id
              AND NOT EXISTS (SELECT 1 FROM catalog_items WHERE id = NEW.platform_id AND kind = 'platform')
            BEGIN SELECT RAISE(ABORT, 'Unknown platform ID'); END;

            CREATE TRIGGER validate_copies_storefront_id_insert
            BEFORE INSERT ON copies
            WHEN NOT EXISTS (SELECT 1 FROM catalog_items WHERE id = NEW.storefront_id AND kind = 'storefront')
              AND NOT EXISTS (SELECT 1 FROM copies WHERE id = NEW.id AND storefront_id IS NEW.storefront_id)
            BEGIN SELECT RAISE(ABORT, 'Unknown storefront ID'); END;

            CREATE TRIGGER validate_copies_storefront_id_update
            BEFORE UPDATE OF storefront_id ON copies
            WHEN NEW.storefront_id IS NOT OLD.storefront_id
              AND NOT EXISTS (SELECT 1 FROM catalog_items WHERE id = NEW.storefront_id AND kind = 'storefront')
            BEGIN SELECT RAISE(ABORT, 'Unknown storefront ID'); END;
            """;
        command.ExecuteNonQuery();
    }
}
