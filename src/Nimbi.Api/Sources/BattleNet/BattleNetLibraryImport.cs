using System.Text.Json;
using Nimbi.Api.Libraries;
using Nimbi.Api.Libraries.Sqlite;
using Nimbi.Api.Models;
using Nimbi.Api.Sources.Igdb;

namespace Nimbi.Api.Sources.BattleNet;

public static class BattleNetSignIn
{
    public const string LibraryUrl = "https://account.battle.net/oauth2/authorization/account-settings";
}

public sealed class BattleNetLibraryImport
{
    private readonly SqliteGameRepository _library;
    private readonly SqliteStoreConnections _connections;
    private readonly IgdbAutoEnrichment _metadata;
    private readonly LibraryUpdates _updates;

    internal BattleNetLibraryImport(SqliteGameRepository library, SqliteStoreConnections connections,
        IgdbAutoEnrichment metadata, LibraryUpdates updates)
    {
        _library = library;
        _connections = connections;
        _metadata = metadata;
        _updates = updates;
    }

    public StoreConnectionStatus Status() => _connections.Read("battlenet");

    public async Task<LibraryImportResult> ImportAsync(string payload, CancellationToken ct, IntegrationDiagnostics.Attempt? attempt = null)
    {
        attempt?.Record("parsing-started");
        var titles = BattleNetBrowserPayload.Read(payload);
        attempt?.Record("parsing-completed", total: titles.Count);
        attempt?.Record("import-started", total: titles.Count);

        ct.ThrowIfCancellationRequested();
        var result = await _library.MergeImportedAsync("battlenet", titles, ct);
        _connections.Save("battlenet", new(true, "Battle.net account", DateTimeOffset.UtcNow, result.Imported));
        if (result.Added > 0 || result.Updated > 0) _updates.NotifyUpdated();
        if (result.Added > 0) _metadata.Request();
        return result;
    }

    public void Disconnect() => _connections.Delete("battlenet");

    public void ReportLaunchSync(string state, string? message = null) =>
        _updates.SetProviderSync("battlenet", state, message);
}

internal static class BattleNetBrowserPayload
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static IReadOnlyList<ImportedTitle> Read(string payload)
    {
        if (string.IsNullOrWhiteSpace(payload) || payload.Length > 32 * 1024 * 1024)
            throw new BattleNetImportException("Battle.net returned an empty or oversized library response.");

        try
        {
            var response = JsonSerializer.Deserialize<Response>(payload, Json)
                ?? throw new BattleNetImportException("Battle.net returned an empty library response.");
            if (response.Items is null || response.Items.Count > 10000)
                throw new BattleNetImportException("Battle.net returned an incomplete or oversized library.");

            var titles = new List<ImportedTitle>(response.Items.Count);
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in response.Items)
            {
                var id = item.Id?.Trim();
                var title = item.Title?.Trim();
                if (string.IsNullOrWhiteSpace(id) || id.Length > 256 ||
                    string.IsNullOrWhiteSpace(title) || title.Length > 200 || !ids.Add(id))
                    throw new BattleNetImportException("Battle.net returned a malformed or duplicate library item.");

                titles.Add(new ImportedTitle(title, [], [], [], null, Artwork.None,
                    new("pc", "battle-net", CopyFormat.Digital, 0, null, DateTimeOffset.UtcNow,
                        "library:" + id, null, null, null, HasPlaytime: false)));
            }

            return titles;
        }
        catch (JsonException)
        {
            throw new BattleNetImportException("Battle.net returned unreadable library data.");
        }
    }

    private sealed record Response(IReadOnlyList<Item>? Items);
    private sealed record Item(string? Id, string? Title);
}

public sealed class BattleNetImportException(string message) : Exception(message);
