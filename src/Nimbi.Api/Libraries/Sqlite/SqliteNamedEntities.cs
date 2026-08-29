using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace Nimbi.Api.Libraries.Sqlite;

internal static class SqliteNamedEntities
{
    public static string GetOrCreateCompany(SqliteConnection connection, SqliteTransaction? tx, string name)
        => GetOrCreate(connection, tx, "companies", "company", name);

    public static string GetOrCreateGenre(SqliteConnection connection, SqliteTransaction? tx, string name)
        => GetOrCreate(connection, tx, "genres", "genre", name);

    public static string GetOrCreateTag(SqliteConnection connection, SqliteTransaction? tx, string name)
        => GetOrCreate(connection, tx, "tags", "tag", name);

    public static void ReplaceGameDevelopers(
        SqliteConnection connection,
        SqliteTransaction? tx,
        Guid gameId,
        IReadOnlyList<string> names)
        => ReplaceGameCompanies(connection, tx, "game_developers", gameId, names);

    public static void ReplaceGamePublishers(
        SqliteConnection connection,
        SqliteTransaction? tx,
        Guid gameId,
        IReadOnlyList<string> names)
        => ReplaceGameCompanies(connection, tx, "game_publishers", gameId, names);

    public static void ReplaceGameGenres(
        SqliteConnection connection,
        SqliteTransaction? tx,
        Guid gameId,
        IReadOnlyList<string> names)
    {
        ClearLinks(connection, tx, "game_genres", gameId);
        var sort = 0;
        foreach (var name in NormalizeNames(names))
        {
            var genreId = GetOrCreateGenre(connection, tx, name);
            using var command = connection.CreateCommand();
            command.Transaction = tx;
            command.CommandText = """
                INSERT OR IGNORE INTO game_genres(game_id, genre_id, sort_order)
                VALUES ($gameId, $genreId, $sort);
                """;
            command.Parameters.AddWithValue("$gameId", gameId.ToString());
            command.Parameters.AddWithValue("$genreId", genreId);
            command.Parameters.AddWithValue("$sort", sort++);
            command.ExecuteNonQuery();
        }
    }

    public static void ReplaceGameTags(
        SqliteConnection connection,
        SqliteTransaction? tx,
        Guid gameId,
        IReadOnlyList<string> names)
    {
        ClearLinks(connection, tx, "game_tags", gameId);
        var sort = 0;
        foreach (var name in NormalizeNames(names))
        {
            var tagId = GetOrCreateTag(connection, tx, name);
            using var command = connection.CreateCommand();
            command.Transaction = tx;
            command.CommandText = """
                INSERT OR IGNORE INTO game_tags(game_id, tag_id, sort_order)
                VALUES ($gameId, $tagId, $sort);
                """;
            command.Parameters.AddWithValue("$gameId", gameId.ToString());
            command.Parameters.AddWithValue("$tagId", tagId);
            command.Parameters.AddWithValue("$sort", sort++);
            command.ExecuteNonQuery();
        }
    }

    private static void ReplaceGameCompanies(
        SqliteConnection connection,
        SqliteTransaction? tx,
        string table,
        Guid gameId,
        IReadOnlyList<string> names)
    {
        ClearLinks(connection, tx, table, gameId);
        var sort = 0;
        foreach (var name in NormalizeNames(names))
        {
            var companyId = GetOrCreateCompany(connection, tx, name);
            using var command = connection.CreateCommand();
            command.Transaction = tx;
            command.CommandText = $"""
                INSERT OR IGNORE INTO {table}(game_id, company_id, sort_order)
                VALUES ($gameId, $companyId, $sort);
                """;
            command.Parameters.AddWithValue("$gameId", gameId.ToString());
            command.Parameters.AddWithValue("$companyId", companyId);
            command.Parameters.AddWithValue("$sort", sort++);
            command.ExecuteNonQuery();
        }
    }

    private static void ClearLinks(
        SqliteConnection connection,
        SqliteTransaction? tx,
        string table,
        Guid gameId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = $"DELETE FROM {table} WHERE game_id = $gameId;";
        command.Parameters.AddWithValue("$gameId", gameId.ToString());
        command.ExecuteNonQuery();
    }

    private static string GetOrCreate(
        SqliteConnection connection,
        SqliteTransaction? tx,
        string table,
        string idPrefix,
        string name)
    {
        var trimmed = name.Trim();
        using (var find = connection.CreateCommand())
        {
            find.Transaction = tx;
            find.CommandText = $"SELECT id FROM {table} WHERE name = $name COLLATE NOCASE LIMIT 1;";
            find.Parameters.AddWithValue("$name", trimmed);
            var existing = find.ExecuteScalar() as string;
            if (!string.IsNullOrEmpty(existing)) return existing;
        }

        var id = UniqueId(connection, tx, table, idPrefix, trimmed);
        using var insert = connection.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = $"INSERT INTO {table}(id, name) VALUES ($id, $name);";
        insert.Parameters.AddWithValue("$id", id);
        insert.Parameters.AddWithValue("$name", trimmed);
        insert.ExecuteNonQuery();
        return id;
    }

    private static string UniqueId(
        SqliteConnection connection,
        SqliteTransaction? tx,
        string table,
        string prefix,
        string name)
    {
        var slug = Slug(name);
        if (string.IsNullOrEmpty(slug)) slug = prefix;

        var candidate = slug;
        var suffix = 2;
        while (IdExists(connection, tx, table, candidate))
        {
            candidate = $"{slug}-{suffix}";
            suffix += 1;
        }

        return candidate;
    }

    private static bool IdExists(
        SqliteConnection connection,
        SqliteTransaction? tx,
        string table,
        string id)
    {
        using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = $"SELECT 1 FROM {table} WHERE id = $id LIMIT 1;";
        command.Parameters.AddWithValue("$id", id);
        return command.ExecuteScalar() is not null;
    }

    private static IEnumerable<string> NormalizeNames(IReadOnlyList<string> names)
        => names
            .Select(name => name.Trim())
            .Where(name => name.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase);

    private static string Slug(string label)
    {
        var slug = Regex.Replace(label.Trim().ToLowerInvariant(), @"[^a-z0-9]+", "-");
        return slug.Trim('-');
    }
}
