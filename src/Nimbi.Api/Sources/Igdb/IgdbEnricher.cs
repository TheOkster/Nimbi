using System.Text;
using Nimbi.Api.Libraries;
using Nimbi.Api.Models;

namespace Nimbi.Api.Sources.Igdb;

internal sealed record IgdbEnrichmentResult(int Enriched, int Skipped, IReadOnlyList<string> Unmatched);

internal sealed partial class IgdbEnricher(IgdbClient client, IGameRepository library, IntegrationDiagnostics diagnostics)
{
    public const int MaxBatchSize = 10;

    internal static bool NeedsXboxReleasePlatforms(Game game) =>
        game.Metadata is { IgdbMetadataComplete: true, IgdbId: > 0, IgdbXboxReleasePlatforms: null } &&
        game.Copies.Any(copy => Sources.Xbox.XboxPlatforms.HasMultipleGenerations(copy));

    public async Task<IgdbEnrichmentResult> EnrichAsync(IReadOnlyList<Guid> gameIds, CancellationToken cancellationToken,
        DateTimeOffset? automaticRetryBefore = null)
    {
        var pending = new List<Game>();
        var skipped = 0;
        foreach (var id in gameIds.Distinct())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var game = await library.GetAsync(id, cancellationToken);
            if (game is null || (game.Metadata?.IgdbMetadataComplete == true && !NeedsXboxReleasePlatforms(game) && game.Metadata.IgdbStoreLinks is not null) ||
                (automaticRetryBefore is { } cutoff && !IgdbAutoEnrichment.ShouldEnrich(game, cutoff))) skipped++;
            else pending.Add(game);
        }
        if (pending.Count == 0) return new(0, skipped, []);

        var attempt = diagnostics.Start("igdb", automaticRetryBefore is null ? "metadata_manual" : "metadata_automatic");
        try
        {
            return await EnrichPendingAsync(pending, skipped, automaticRetryBefore, attempt, cancellationToken);
        }
        catch (IgdbException error)
        {
            attempt?.Record("failed", "igdb_request_failed", error.ProviderStatus);
            throw;
        }
        catch (ArtworkException)
        {
            attempt?.Record("failed", "credential_unavailable");
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            attempt?.Record("cancelled");
            throw;
        }
        catch (Exception)
        {
            attempt?.Record("failed", "metadata_processing_failed");
            throw;
        }
    }

    private async Task<IgdbEnrichmentResult> EnrichPendingAsync(List<Game> pending, int skipped,
        DateTimeOffset? automaticRetryBefore, IntegrationDiagnostics.Attempt? attempt, CancellationToken cancellationToken)
    {
        attempt?.Record("requests_started", total: pending.Count);
        var matches = await MatchGamesAsync(pending, cancellationToken);
        attempt?.Record("responses_parsed", matches.Count == 0 ? "no_confident_matches" : null,
            read: matches.Count, total: pending.Count);
        var storeRecords = new List<IgdbStoreRecord>();
        var matchIds = matches.Where(pair => pair.Game.Metadata?.IgdbStoreLinks is null)
            .Select(pair => pair.Match.Id).Distinct().ToArray();
        if (matchIds.Length > 0)
        {
            attempt?.Record("store_links_request_started", total: matchIds.Length);
            for (var offset = 0; ; offset += 500)
            {
                var page = await client.QueryAsync<IgdbStoreRecord[]>("external_games",
                    $"fields game,uid,url; where game = ({string.Join(",", matchIds)}); limit 500; offset {offset};", cancellationToken);
                storeRecords.AddRange(page);
                if (page.Length < 500) break;
                if (offset >= 9500) throw new IgdbException("IGDB returned too many external records.", 502);
            }
            attempt?.Record("store_links_parsed", storeRecords.Count == 0 ? "empty" : null,
                read: storeRecords.Count, total: matchIds.Length);
        }
        // Do not hold a write transaction across network requests.
        var enriched = 0;
        var withConsoleReleases = 0;
        foreach (var (game, match) in matches)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var xboxPlatforms = HasXboxCopy(game) ? XboxReleasePlatformIds(match) : null;
            if (xboxPlatforms is { Length: > 0 }) withConsoleReleases++;
            var updated = game.Metadata?.IgdbMetadataComplete == true
                ? NeedsXboxReleasePlatforms(game) && library.ApplyIgdbXboxReleasePlatforms(game.Id, match.Id, xboxPlatforms ?? [])
                : library.ApplyIgdbMetadata(game.Id, match.Id, match.TotalRating, ToPatch(match), xboxPlatforms);
            if (game.Metadata?.IgdbStoreLinks is null)
                updated |= library.ApplyIgdbStoreLinks(game.Id, match.Id, storeRecords.Where(record => record.Game == match.Id)
                    .Select(ToStoreLink).OfType<StoreLink>().DistinctBy(link => link.Url).ToArray());
            if (updated) enriched++;
            else skipped++;
        }
        var unmatched = pending.Except(matches.Select(pair => pair.Game)).ToArray();
        if (automaticRetryBefore is not null && unmatched.Length > 0)
            library.RecordUnmatchedIgdbLookups(unmatched.Select(game => game.Id).ToArray(), DateTimeOffset.UtcNow);
        attempt?.Record("completed", read: withConsoleReleases, total: pending.Count, updated: enriched);
        return new(enriched, skipped, unmatched.Select(game => game.Title).ToArray());
    }

    public async Task<IReadOnlyList<ArtworkCandidate>> FindArtworkAsync(Game game, string slot, CancellationToken cancellationToken)
    {
        var matches = await MatchGamesAsync([game], cancellationToken);
        if (matches.Count == 0) return [];
        var match = matches[0].Match;
        var urls = slot == "cover"
            ? new[] { Image(match.Cover, "cover_big_2x") }.OfType<string>()
            : Images(match.Artworks, "1080p").Concat(Images(match.Screenshots, "screenshot_huge"));
        return urls.Distinct().Select(url => new ArtworkCandidate(url, url)).ToArray();
    }

    public sealed record MatchOption(int Id, string Name, int? Year, string[] Platforms, string? CoverUrl);

    public async Task<IReadOnlyList<MatchOption>> SearchMatchesAsync(Game game, CancellationToken cancellationToken, string? search = null)
    {
        var attempt = diagnostics.Start("igdb", "editor_match_search");
        try
        {
            attempt.Record("requests_started", total: 1);
            var results = await client.QueryAsync<IgdbGame[]>("games",
                $"search {Quote(XboxSearchTitle(string.IsNullOrWhiteSpace(search) ? game.Title : search.Trim()))}; fields {IgdbClient.MatchingGameFields}; limit 30;", cancellationToken);
            var matches = results.Where(item => item.Id > 0).DistinctBy(item => item.Id)
                .Select(item => new MatchOption(item.Id, item.Name, ReleaseDate(item.FirstReleaseDate)?.Year,
                    (item.Platforms ?? []).Select(platform => platform.Name).ToArray(), Image(item.Cover, "cover_big"))).ToArray();
            attempt.Record("responses_parsed", matches.Length == 0 ? "empty" : null, read: matches.Length);
            attempt.Record("completed", matches.Length == 0 ? "empty" : null, read: matches.Length);
            return matches;
        }
        catch (IgdbException error) { attempt.Record("failed", "igdb_request_failed", error.ProviderStatus); throw; }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { attempt.Record("cancelled"); throw; }
        catch (Exception) { attempt.Record("failed", "metadata_processing_failed"); throw; }
    }

    public async Task<GameMetadataPatch?> PreviewAsync(int id, CancellationToken cancellationToken)
    {
        var attempt = diagnostics.Start("igdb", "editor_preview");
        try
        {
            attempt.Record("requests_started", total: 1);
            var matches = await client.QueryAsync<IgdbGame[]>("games", $"fields {IgdbClient.GameFields}; where id = {id}; limit 1;", cancellationToken);
            attempt.Record("responses_parsed", matches.Length == 0 ? "empty" : null, read: matches.Length, total: 1);
            attempt.Record("completed", matches.Length == 0 ? "empty" : null, read: matches.Length, total: 1);
            return matches.Length == 0 ? null : ToPatch(matches[0]);
        }
        catch (IgdbException error) { attempt.Record("failed", "igdb_request_failed", error.ProviderStatus); throw; }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { attempt.Record("cancelled"); throw; }
        catch (Exception) { attempt.Record("failed", "metadata_processing_failed"); throw; }
    }

    private async Task<List<(Game Game, IgdbGame Match)>> MatchGamesAsync(
        IReadOnlyList<Game> games, CancellationToken cancellationToken)
    {
        var knownIds = games.Select(game => game.Metadata?.IgdbId ?? 0)
            .Where(id => id > 0).Distinct().ToArray();
        var fields = IgdbClient.MatchingGameFields;
        var known = knownIds.Length == 0 ? [] : await client.QueryAsync<IgdbGame[]>("games",
            $"fields {fields}; where id = ({string.Join(",", knownIds)}); limit {knownIds.Length};",
            cancellationToken);
        var steamIds = games.Where(game => game.Metadata?.IgdbId is not > 0)
            .SelectMany(game => SteamIds(game)).Distinct().ToArray();
        var externalFields = string.Join(",", fields.Split(',').Select(field => $"game.{field}"));
        var steam = steamIds.Length == 0 ? [] : await client.QueryAsync<IgdbExternalGame[]>("external_games",
            $"fields uid,{externalFields}; where external_game_source = 1 & uid = ({string.Join(",", steamIds.Select(Quote))}); limit 500;",
            cancellationToken);

        var matches = new List<(Game, IgdbGame)>();
        foreach (var game in games)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IgdbGame? match;
            if (game.Metadata?.IgdbId is > 0)
            {
                // An existing association is authoritative. A failed lookup must not remap it.
                match = known.FirstOrDefault(candidate => candidate.Id == game.Metadata.IgdbId);
            }
            else
            {
                var ids = SteamIds(game).ToHashSet(StringComparer.Ordinal);
                var candidates = steam.Where(candidate => ids.Contains(candidate.Uid) && candidate.Game?.Id > 0)
                    .Select(candidate => candidate.Game!).DistinctBy(candidate => candidate.Id).ToArray();
                match = candidates.Length == 1 ? candidates[0] : MatchTitle(game, candidates);
                if (match is null && candidates.Length == 0)
                {
                    var xbox = HasXboxCopy(game);
                    var title = XboxSearchTitle(game.Title);
                    var searchFields = IgdbClient.MatchingGameFields;
                    var results = await client.QueryAsync<IgdbGame[]>("games",
                        $"search {Quote(title)}; fields {searchFields}; limit 30;", cancellationToken);
                    match = xbox ? MatchXboxTitle(game, results) : MatchTitle(game, results) ?? MatchFuzzyTitle(game, results, false);
                }
            }

            if (match is not null) matches.Add((game, match));
        }

        return matches;
    }

    private static bool HasXboxCopy(Game game) => game.Copies.Any(copy => copy.SourceId == "xbox");

    internal static IEnumerable<string> SteamIds(Game game) => game.Copies
        .Where(copy => copy.SourceId.Equals("steam", StringComparison.OrdinalIgnoreCase)
            && copy.ExternalId is { Length: > 0 } id && id.All(char.IsAsciiDigit))
        .Select(copy => copy.ExternalId!);

    private static IgdbGame? MatchTitle(Game game, IEnumerable<IgdbGame> results)
    {
        var title = Normalize(game.Title);
        if (title.Length == 0) return null;
        var candidates = results.Where(result => result.Id > 0 && Normalize(result.Name) == title)
            .DistinctBy(result => result.Id).ToArray();
        var platforms = game.Copies.SelectMany(copy => copy.GetPlatformIds()).SelectMany(PlatformNames)
            .ToHashSet(StringComparer.Ordinal);
        if (platforms.Count > 0)
        {
            var platformMatches = candidates.Where(result =>
                result.Platforms?.Any(platform => platforms.Contains(Normalize(platform.Name))) == true).ToArray();
            candidates = platformMatches.Length > 0 ? platformMatches :
                candidates.Where(result => result.Platforms is not { Length: > 0 }).ToArray();
        }
        if (game.ReleaseDate is { } date && candidates.Length > 1)
        {
            var yearMatches = candidates.Where(result => ReleaseDate(result.FirstReleaseDate)?.Year == date.Year).ToArray();
            if (yearMatches.Length > 0) candidates = yearMatches;
        }
        return candidates.Length == 1 ? candidates[0] : null;
    }

    private static string[] PlatformNames(string id) => id.ToLowerInvariant() switch
    {
        "pc" => ["pcmicrosoftwindows", "pcwindows", "windows", "pc"],
        "nintendo-switch" => ["nintendoswitch"],
        "nintendo-switch-2" => ["nintendoswitch2"],
        "playstation-4" => ["playstation4"],
        "playstation-5" => ["playstation5"],
        "xbox-series" => ["xboxseriesxs", "xboxseriesx", "xboxseriess"],
        "xbox-one" => ["xboxone"],
        "xbox-360" => ["xbox360"],
        _ => []
    };

    internal static string Normalize(string? value) => string.Concat((value ?? "").Normalize(NormalizationForm.FormD)
        .Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant));

    private static string Quote(string value) => "\"" + string.Concat(value.Where(character => !char.IsControl(character)))
        .Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    private static DateOnly? ReleaseDate(long? value) => value is > 0 and <= 253402300799
        ? DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeSeconds(value.Value).UtcDateTime) : null;

    private static string? Image(IgdbImage? image, string size) =>
        image?.ImageId is { Length: > 0 } id && id.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_')
            ? $"https://images.igdb.com/igdb/image/upload/t_{size}/{id}.jpg" : null;

    private static string[] Images(IgdbImage[]? images, string size) => (images ?? [])
        .Select(image => Image(image, size)).OfType<string>().Distinct().Take(8).ToArray();

    private static string[] Names(IEnumerable<string?> names) => names
        .Where(name => !string.IsNullOrWhiteSpace(name)).Select(name => name!.Trim())
        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    private static GameMetadataPatch ToPatch(IgdbGame game)
    {
        var artworks = Images(game.Artworks, "1080p");
        var screenshots = Images(game.Screenshots, "screenshot_huge");
        var cover = Image(game.Cover, "cover_big_2x");
        return new(game.Summary, ReleaseDate(game.FirstReleaseDate),
            new Artwork(cover, artworks.FirstOrDefault() ?? screenshots.FirstOrDefault() ?? cover),
            artworks, screenshots, Names((game.Genres ?? []).Select(genre => genre.Name)),
            Names((game.InvolvedCompanies ?? []).Where(company => company.Developer).Select(company => company.Company?.Name)),
            Names((game.InvolvedCompanies ?? []).Where(company => company.Publisher).Select(company => company.Company?.Name)));
    }

    private sealed record IgdbExternalGame(string Uid, IgdbGame? Game);
    private sealed record IgdbStoreRecord(int Game, string? Uid, string? Url);

    private static StoreLink? ToStoreLink(IgdbStoreRecord record)
    {
        if (!Uri.TryCreate(record.Url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.UserInfo.Length != 0 || !uri.IsDefaultPort || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment)) return null;
        var store = uri.Host.ToLowerInvariant() switch
        {
            "store.steampowered.com" => "Steam",
            "www.gog.com" or "gog.com" => "GOG",
            "store.epicgames.com" => "Epic Games Store",
            "store.playstation.com" => "PlayStation Store",
            "www.xbox.com" or "xbox.com" or "www.microsoft.com" => "Xbox Store",
            "www.nintendo.com" or "ec.nintendo.com" => "Nintendo eShop",
            "store.ubisoft.com" => "Ubisoft Store",
            "www.ea.com" => "EA",
            "shop.battle.net" => "Battle.net",
            "www.humblebundle.com" => "Humble Store",
            _ => null
        };
        return store is null ? null : new StoreLink(store, uri.AbsoluteUri, record.Uid);
    }
    private sealed record IgdbGame(int Id, string Name, string? Summary, long? FirstReleaseDate, double? TotalRating,
        IgdbName[]? Genres, IgdbName[]? Platforms, IgdbImage? Cover, IgdbImage[]? Artworks,
        IgdbImage[]? Screenshots, IgdbCompany[]? InvolvedCompanies, IgdbName[]? AlternativeNames,
        IgdbRelease[]? ReleaseDates);
    private sealed record IgdbRelease(long? Date, IgdbName? Platform);
    private sealed record IgdbName(string Name);
    private sealed record IgdbImage(string ImageId);
    private sealed record IgdbCompany(IgdbName? Company, bool Developer, bool Publisher);
}
