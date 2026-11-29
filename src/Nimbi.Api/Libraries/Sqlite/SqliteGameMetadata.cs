using System.Text.Json;
using Nimbi.Api.Models;

namespace Nimbi.Api.Libraries.Sqlite;

public sealed partial class SqliteGameRepository
{
    public bool SetIgdbMatch(Guid id, int? igdbId) => Write((connection, tx) => Execute(connection, tx, """
        UPDATE games SET metadata_json = json_set(COALESCE(metadata_json, '{}'),
            '$.igdbId', $igdbId, '$.igdbMetadataComplete', json('false'), '$.igdbRating', NULL,
            '$.igdbStoreLinks', NULL, '$.igdbXboxReleasePlatforms', NULL, '$.igdbAutoLookupAt', NULL)
        WHERE id=$id;
        """, ("$id", id), ("$igdbId", igdbId)) > 0);

    public bool ApplyIgdbStoreLinks(Guid id, int igdbId, IReadOnlyList<StoreLink> links) =>
        Write((connection, tx) => Execute(connection, tx, """
            UPDATE games SET metadata_json = json_set(metadata_json, '$.igdbStoreLinks', json($links))
            WHERE id=$id AND json_extract(metadata_json, '$.igdbId')=$igdbId
                AND json_extract(metadata_json, '$.igdbStoreLinks') IS NULL;
            """, ("$id", id), ("$igdbId", igdbId), ("$links", JsonSerializer.Serialize(links, SqliteJson.Options))) > 0);

    public bool ApplyIgdbMetadata(Guid id, int igdbId, double? rating, GameMetadataPatch patch,
        IReadOnlyList<string>? xboxReleasePlatforms = null) =>
        ApplyMetadata(id, patch, game =>
            game.Metadata?.IgdbMetadataComplete != true
                && (game.Metadata?.IgdbId is null or <= 0 || game.Metadata.IgdbId == igdbId),
            metadata => metadata with
            {
                IgdbId = igdbId,
                IgdbRating = metadata.IgdbRating ?? rating,
                IgdbMetadataComplete = true,
                IgdbXboxReleasePlatforms = xboxReleasePlatforms ?? metadata.IgdbXboxReleasePlatforms
            });

    public bool ApplyIgdbXboxReleasePlatforms(Guid id, int igdbId, IReadOnlyList<string> platformIds) =>
        Write((connection, tx) => Execute(connection, tx, """
            UPDATE games
            SET metadata_json = json_set(metadata_json, '$.igdbXboxReleasePlatforms', json($platforms))
            WHERE id=$id AND json_extract(metadata_json, '$.igdbId')=$igdbId
                AND json_extract(metadata_json, '$.igdbXboxReleasePlatforms') IS NULL;
            """, ("$id", id), ("$igdbId", igdbId), ("$platforms", JsonSerializer.Serialize(platformIds))) > 0);

    public bool ApplySteamMetadata(Guid id, uint appId, GameMetadataPatch patch, uint? storeAppId = null) =>
        ApplyMetadata(id, patch, game => game.Metadata?.SteamAppId is null,
            metadata => metadata with { SteamAppId = appId, SteamMetadataAppId = storeAppId });

    public void RecordUnmatchedIgdbLookups(IReadOnlyList<Guid> ids, DateTimeOffset attemptedAt) => Write((connection, tx) =>
    {
        foreach (var id in ids)
            Execute(connection, tx, """
                UPDATE games
                SET metadata_json = json_set(COALESCE(metadata_json, '{}'), '$.igdbAutoLookupAt', $attemptedAt)
                WHERE id = $id AND COALESCE(json_extract(metadata_json, '$.igdbMetadataComplete'), 0) = 0;
                """, ("$id", id), ("$attemptedAt", SqliteJson.FormatDateTime(attemptedAt)));
        return true;
    });

    private bool ApplyMetadata(Guid id, GameMetadataPatch patch, Func<Game, bool> canApply,
        Func<GameMetadata, GameMetadata> applyProviderDetails) => Write((connection, tx) =>
    {
        var game = LoadGames(connection, id, tx).SingleOrDefault();
        if (game is null || !canApply(game)) return false;

        var existing = game.Metadata ?? new GameMetadata(null, null, null, null, null, null, null);
        var metadata = applyProviderDetails(existing with
        {
            Description = Clean(existing.Description) ?? Clean(patch.Description),
            Artworks = existing.Artworks is { Count: > 0 } ? existing.Artworks : patch.Artworks,
            Screenshots = existing.Screenshots is { Count: > 0 } ? existing.Screenshots : patch.Screenshots
        });
        Execute(connection, tx, """
            UPDATE games SET metadata_json=$metadata, release_date=COALESCE(release_date,$releaseDate),
              cover_url=COALESCE(NULLIF(TRIM(cover_url),''),$cover),
              hero_url=COALESCE(NULLIF(TRIM(hero_url),''),$hero)
            WHERE id=$id;
            """, ("$metadata", JsonSerializer.Serialize(metadata, SqliteJson.Options)),
            ("$releaseDate", SqliteJson.FormatDate(patch.ReleaseDate)), ("$cover", patch.Artwork.CoverUrl),
            ("$hero", patch.Artwork.HeroUrl), ("$id", id));
        if (game.Genres.Count == 0 && patch.Genres.Count > 0)
            SqliteNamedEntities.ReplaceGameGenres(connection, tx, id, patch.Genres);
        if (game.Developers.Count == 0 && patch.Developers.Count > 0)
            SqliteNamedEntities.ReplaceGameDevelopers(connection, tx, id, patch.Developers);
        if (game.Publishers.Count == 0 && patch.Publishers.Count > 0)
            SqliteNamedEntities.ReplaceGamePublishers(connection, tx, id, patch.Publishers);
        return true;
    });
}
