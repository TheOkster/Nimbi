using Microsoft.Data.Sqlite;
using Nimbi.Api.Models;

namespace Nimbi.Api.Libraries.Sqlite;

public sealed class SqliteCatalogStore(NimbiDb db) : ICatalogStore
{
    public Task<CatalogSnapshot> LoadAsync(CancellationToken cancellationToken)
    {
        using var connection = db.OpenConnection();
        var platforms = LoadPlatforms(connection);
        var sources = LoadItems(connection, "source");
        var storefronts = LoadItems(connection, "storefront");
        var statuses = LoadStatuses(connection);
        return Task.FromResult(new CatalogSnapshot
        {
            Platforms = platforms,
            Sources = sources,
            Storefronts = storefronts,
            Statuses = statuses,
            Formats = LoadItems(connection, "format"),
            Tags = LoadItems(connection, "tag"),
            Categories = LoadItems(connection, "category")
        });
    }

    public Task SaveUserCatalogAsync(CatalogSnapshot userEntries, CancellationToken cancellationToken)
    {
        using var connection = db.OpenConnection();
        using var tx = connection.BeginTransaction();

        using (var clearItems = connection.CreateCommand())
        {
            clearItems.Transaction = tx;
            clearItems.CommandText = "DELETE FROM catalog_items WHERE built_in = 0;";
            clearItems.ExecuteNonQuery();
        }

        using (var clearStatuses = connection.CreateCommand())
        {
            clearStatuses.Transaction = tx;
            clearStatuses.CommandText = "DELETE FROM completion_statuses WHERE built_in = 0;";
            clearStatuses.ExecuteNonQuery();
        }

        InsertPlatforms(connection, tx, userEntries.Platforms);
        InsertItems(connection, tx, "source", userEntries.Sources);
        InsertItems(connection, tx, "storefront", userEntries.Storefronts);
        InsertItems(connection, tx, "format", userEntries.Formats);
        InsertItems(connection, tx, "tag", userEntries.Tags);
        InsertItems(connection, tx, "category", userEntries.Categories);

        foreach (var status in userEntries.Statuses)
        {
            using var command = connection.CreateCommand();
            command.Transaction = tx;
            command.CommandText = """
                INSERT INTO completion_statuses(id, label, accent, sort_order, built_in)
                VALUES ($id, $label, $accent, $sort, 0);
                """;
            command.Parameters.AddWithValue("$id", status.Id);
            command.Parameters.AddWithValue("$label", status.Label);
            command.Parameters.AddWithValue("$accent", status.Accent);
            command.Parameters.AddWithValue("$sort", status.SortOrder);
            command.ExecuteNonQuery();
        }

        tx.Commit();
        return Task.CompletedTask;
    }

    private static IReadOnlyList<CatalogItem> LoadItems(SqliteConnection connection, string kind)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, label, short_label, icon_url, sort_order, built_in
            FROM catalog_items
            WHERE kind = $kind
            ORDER BY sort_order, label COLLATE NOCASE;
            """;
        command.Parameters.AddWithValue("$kind", kind);
        var items = new List<CatalogItem>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            items.Add(new CatalogItem(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.GetInt32(4),
                reader.GetInt32(5) != 0));
        }

        return items;
    }

    private static IReadOnlyList<PlatformCatalogItem> LoadPlatforms(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, label, short_label, icon_url, built_in
            FROM catalog_items
            WHERE kind = 'platform'
            ORDER BY label COLLATE NOCASE;
            """;
        var items = new List<PlatformCatalogItem>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            items.Add(new PlatformCatalogItem(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.GetInt32(4) != 0));
        }

        return items;
    }

    private static IReadOnlyList<CompletionStatus> LoadStatuses(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, label, accent, sort_order, built_in
            FROM completion_statuses
            ORDER BY sort_order, label COLLATE NOCASE;
            """;
        var items = new List<CompletionStatus>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            items.Add(new CompletionStatus(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetInt32(3),
                reader.GetInt32(4) != 0));
        }

        return items;
    }

    private static void InsertItems(
        SqliteConnection connection,
        SqliteTransaction tx,
        string kind,
        IReadOnlyList<CatalogItem> items)
    {
        foreach (var item in items)
        {
            using var command = connection.CreateCommand();
            command.Transaction = tx;
            command.CommandText = """
                INSERT INTO catalog_items(kind, id, label, short_label, icon_url, sort_order, built_in)
                VALUES ($kind, $id, $label, $short, $icon, $sort, 0);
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

    private static void InsertPlatforms(
        SqliteConnection connection,
        SqliteTransaction tx,
        IReadOnlyList<PlatformCatalogItem> items)
    {
        foreach (var item in items)
        {
            using var command = connection.CreateCommand();
            command.Transaction = tx;
            command.CommandText = """
                INSERT INTO catalog_items(kind, id, label, short_label, icon_url, sort_order, built_in)
                VALUES ('platform', $id, $label, $short, $icon, 0, 0);
                """;
            command.Parameters.AddWithValue("$id", item.Id);
            command.Parameters.AddWithValue("$label", item.Label);
            command.Parameters.AddWithValue("$short", item.ShortLabel);
            command.Parameters.AddWithValue("$icon", (object?)item.IconUrl ?? DBNull.Value);
            command.ExecuteNonQuery();
        }
    }
}
