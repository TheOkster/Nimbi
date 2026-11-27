using Microsoft.Data.Sqlite;
using Nimbi.Api.Models;
using Nimbi.Api.Sources;
using Nimbi.Api.Sources.Nintendo;

namespace Nimbi.Api.Libraries.Sqlite;

public sealed partial class SqliteGameRepository
{
    internal (LibraryImportResult Games, int Linked, List<NintendoContent> Unlinked, int InferredBaseAdded) MergeNintendo(
        IEnumerable<ImportedTitle> titles, IReadOnlyDictionary<string, NintendoContent> content, CancellationToken ct)
    {
        using var connection = db.OpenConnection();
        using var transaction = connection.BeginTransaction();
        foreach (var (id, entitlement) in content)
        {
            ct.ThrowIfCancellationRequested();
            if (entitlement.Edition is not null)
                RelinkPreviousNintendoEdition(connection, transaction, id);
        }

        var games = MergeImported(connection, transaction, "nintendo", titles, ct);
        var unlinked = new List<NintendoContent>();
        var linked = 0;
        var inferredBaseAdded = 0;
        var editionsAdded = 0;

        foreach (var (id, entitlement) in content)
        {
            ct.ThrowIfCancellationRequested();
            var original = FindNintendoOriginal(connection, transaction, id);
            if (original is null && entitlement.InferredBase is { } inferredBase)
            {
                var created = ToGame("nintendo", inferredBase);
                SqliteGameWriter.UpsertGame(connection, transaction, created);
                SetNintendoContent(connection, transaction, created.Copies[0].Id, entitlement);
                inferredBaseAdded++;
            }
            else if (original is not null)
            {
                if (original.Platform == "nintendo-switch" &&
                    NintendoCardMapper.SplitTitle(original.Title) is { Original: { } name, Edition: not null })
                    Execute(connection, transaction, "UPDATE games SET title = $title WHERE id = $id;",
                        ("$title", name), ("$id", original.GameId));

                SetNintendoContent(connection, transaction, original.CopyId, entitlement);
            }
            else
            {
                unlinked.Add(entitlement);
            }

            if ((original is not null || entitlement.InferredBase is not null) && (entitlement.HasDlc || entitlement.HasUpgrade))
                linked++;

            if (entitlement.Edition is not { } edition) continue;
            var editionCopyId = FindNintendoEditionCopyId(connection, transaction, id);
            if (editionCopyId is null)
            {
                var created = ToGame("nintendo", edition);
                // Both records refer to the same Nintendo application. The edition gets its own Nimbi ID.
                var hasNonDigitalSwitchOriginal = original is { Platform: "nintendo-switch", Format: not CopyFormat.Digital } ||
                    (original is null && entitlement.InferredBase?.Copy is { PlatformId: "nintendo-switch" });
                var copy = created.Copies[0] with
                {
                    ExternalId = null,
                    Format = hasNonDigitalSwitchOriginal ? null : edition.Copy.Format
                };
                SqliteGameWriter.UpsertGame(connection, transaction, created with { Copies = [copy] });
                LinkNintendoEdition(connection, transaction, id, copy.Id);
                editionCopyId = copy.Id;
                editionsAdded++;
            }
            SetNintendoContent(connection, transaction, editionCopyId.Value, entitlement);
            if (entitlement.HasDlc || entitlement.HasUpgrade) linked++;
        }

        ct.ThrowIfCancellationRequested();
        transaction.Commit();
        var added = inferredBaseAdded + editionsAdded;
        games = games with { Added = games.Added + added, Imported = games.Imported + added };
        return (games, linked, unlinked, inferredBaseAdded);
    }

    private static void RelinkPreviousNintendoEdition(SqliteConnection connection, SqliteTransaction tx, string applicationId)
    {
        var copy = FindNintendoOriginal(connection, tx, applicationId);
        if (copy is not { Platform: "nintendo-switch-2" } ||
            NintendoCardMapper.SplitTitle(copy.Title).Edition is null ||
            FindNintendoEditionCopyId(connection, tx, applicationId) is not null)
            return;

        Execute(connection, tx, "UPDATE copies SET external_id = NULL WHERE id = $id;", ("$id", copy.CopyId));
        LinkNintendoEdition(connection, tx, applicationId, copy.CopyId);
    }

    private static NintendoOriginalCopy? FindNintendoOriginal(SqliteConnection connection, SqliteTransaction tx, string applicationId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = """
            SELECT c.id, g.id, g.title, c.platform_id, c.format
            FROM copies c
            JOIN games g ON g.id = c.game_id
            WHERE c.source_id = 'nintendo' AND c.external_id = $id;
            """;
        command.Parameters.AddWithValue("$id", applicationId);
        using var reader = command.ExecuteReader();
        return reader.Read()
            ? new(Guid.Parse(reader.GetString(0)), Guid.Parse(reader.GetString(1)), reader.GetString(2), reader.GetString(3),
                ParseFormat(reader.IsDBNull(4) ? null : reader.GetString(4)))
            : null;
    }

    private static Guid? FindNintendoEditionCopyId(SqliteConnection connection, SqliteTransaction tx, string applicationId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "SELECT copy_id FROM nintendo_switch_2_editions WHERE application_id = $id;";
        command.Parameters.AddWithValue("$id", applicationId);
        return command.ExecuteScalar() is string copyId ? Guid.Parse(copyId) : null;
    }

    private static void LinkNintendoEdition(SqliteConnection connection, SqliteTransaction tx, string applicationId, Guid copyId) =>
        Execute(connection, tx, "INSERT INTO nintendo_switch_2_editions (application_id, copy_id) VALUES ($id, $copy);",
            ("$id", applicationId), ("$copy", copyId));

    private static void SetNintendoContent(SqliteConnection connection, SqliteTransaction tx, Guid copyId, NintendoContent entitlement)
    {
        if (!entitlement.HasDlc && !entitlement.HasUpgrade) return;
        Execute(connection, tx, """
            UPDATE copies SET provider_data_json = json_patch(
                provider_data_json,
                json_object('nintendo', json_object(
                    'dlc', json(CASE WHEN json_extract(provider_data_json, '$.nintendo.dlc') = 1 OR $dlc = 1 THEN 'true' ELSE 'false' END),
                    'upgrade', json(CASE WHEN json_extract(provider_data_json, '$.nintendo.upgrade') = 1 OR $upgrade = 1 THEN 'true' ELSE 'false' END)
                )))
            WHERE id = $id;
            """, ("$dlc", entitlement.HasDlc ? 1 : 0), ("$upgrade", entitlement.HasUpgrade ? 1 : 0), ("$id", copyId));
    }

    private sealed record NintendoOriginalCopy(Guid CopyId, Guid GameId, string Title, string Platform, CopyFormat? Format);
}
