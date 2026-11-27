using System.Text.Json;
using Nimbi.Api.Libraries;
using Nimbi.Api.Libraries.Sqlite;
using Nimbi.Api.Models;
using Nimbi.Api.Sources.Igdb;

namespace Nimbi.Api.Sources.Humble;

public static class HumbleSignIn
{
    public const string LibraryUrl = "https://www.humblebundle.com/home/library";
}

public sealed class HumbleLibraryImport
{
    private readonly SqliteGameRepository _library;
    private readonly SqliteStoreConnections _connections;
    private readonly IgdbAutoEnrichment _metadata;
    private readonly LibraryUpdates _updates;

    internal HumbleLibraryImport(SqliteGameRepository library, SqliteStoreConnections connections,
        IgdbAutoEnrichment metadata, LibraryUpdates updates)
    {
        _library = library;
        _connections = connections;
        _metadata = metadata;
        _updates = updates;
    }

    public StoreConnectionStatus Status() => _connections.Read("humble");

    public async Task<LibraryImportResult> ImportAsync(string payload, CancellationToken ct)
    {
        var titles = HumbleBrowserPayload.Read(payload);
        if (titles.Count == 0)
            throw new HumbleImportException("Humble returned no DRM-free releases. Your existing library was kept.");

        ct.ThrowIfCancellationRequested();
        var result = await _library.MergeImportedAsync("humble", titles, ct);
        _connections.Save("humble", new(true, "Humble account", DateTimeOffset.UtcNow, result.Imported));
        if (result.Added > 0 || result.Updated > 0) _updates.NotifyUpdated();
        if (result.Added > 0) _metadata.Request();
        return result;
    }

    public void Disconnect() => _connections.Delete("humble");

    public void ReportLaunchSync(string state, string? message = null) =>
        _updates.SetProviderSync("humble", state, message);
}

internal static class HumbleBrowserPayload
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static IReadOnlyList<ImportedTitle> Read(string payload)
    {
        if (string.IsNullOrWhiteSpace(payload) || payload.Length > 32 * 1024 * 1024)
            throw new HumbleImportException("Humble returned an empty or oversized library response.");

        try
        {
            var response = JsonSerializer.Deserialize<Response>(payload, Json)
                ?? throw new HumbleImportException("Humble returned an empty library response.");
            if (response.Items is null || response.Items.Count > 10000)
                throw new HumbleImportException("Humble returned an incomplete or oversized library.");

            var titles = new List<ImportedTitle>(response.Items.Count);
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in response.Items)
            {
                var id = item.Id?.Trim();
                var title = item.Title?.Trim();
                if (string.IsNullOrWhiteSpace(id) || id.Length > 256 ||
                    string.IsNullOrWhiteSpace(title) || title.Length > 200 || !ids.Add(id))
                    throw new HumbleImportException("Humble returned a malformed or duplicate library item.");

                titles.Add(new ImportedTitle(title, [], [], [], null, Artwork.None,
                    new("pc", "humble", CopyFormat.Digital, 0, null, DateTimeOffset.UtcNow,
                        "library:" + id, null, null, null, HasPlaytime: false)));
            }

            return titles;
        }
        catch (JsonException)
        {
            throw new HumbleImportException("Humble returned unreadable library data.");
        }
    }

    private sealed record Response(IReadOnlyList<Item>? Items);
    private sealed record Item(string? Id, string? Title);
}

public sealed class HumbleImportException(string message) : Exception(message);
